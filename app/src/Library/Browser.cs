using System.ComponentModel;
using System.Windows.Input;
using Microsoft.Data.Sqlite;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Network;
using Syno.TinyTorrent.Shared.Storage;
using Syno.TinyTorrent.Shell;
using FileSelection = Syno.TinyTorrent.Controls.FileSelection;
using Selection = Syno.TableView.Selection;

namespace Syno.TinyTorrent.Library;

public sealed partial class Browser : INotifyPropertyChanged, IDisposable, IAsyncDisposable
{
    private readonly DispatcherQueue _dispatcher;
    private readonly object _gate = new();
    private readonly Dictionary<long, LibraryRow> _rows = [];
    private readonly Dictionary<LibraryConfiguration, Dictionary<string, string>> _filters = [];
    private readonly Dictionary<LibraryConfiguration, Selection> _selections = [];
    private Store? _store;
    private VideoLookup? _videos;
    private FileFacts? _facts;
    private Task? _starting;
    private Task? _closing;
    private CancellationTokenSource? _search;
    private CancellationTokenSource? _detail;
    private CancellationTokenSource? _rating;
    private Task? _searching;
    private Task? _ratings;

    // Each entry the data was asked about, the entry with its IMDb rating, and
    // the data version that rated it, or null when the data could not be read.
    // An older version keeps its rating on screen until the new one arrives.
    private readonly Dictionary<long, (Entry Source, Entry Rated, int? Version)> _imdb = new();
    private int _dataVersion;
    private int _revision;
    private int _rowsRevision;
    private bool _refresh;
    private bool _stored;
    private bool _pacing;
    private bool _available;
    private bool _canShowTorrent;
    private bool _canDiscover;
    private bool _hasCatalogue;
    private string _emptyText = string.Empty;
    private bool _visible;
    private IReadOnlySet<long> _displayed = new HashSet<long>();
    private bool _typing;
    private bool _showsFacets;
    private bool _erasing;
    private volatile LibraryReadiness _readiness;
    private bool _disposed;
    private string _query = string.Empty;
    private Exception? _failure;
    private LibraryConfiguration _configuration;

    // The search whose results Rows shows, or null before the first one.
    private Query? _rowsQuery;

    public Strings Text { get; }
    public IReadOnlyList<LibraryRow> Rows { get; private set; } = [];

    /// <summary>The rows of <see cref="Rows"/> that its search updated in place.</summary>
    internal IReadOnlyList<LibraryRow> UpdatedRows { get; private set; } = [];

    /// <summary>Whether <see cref="Rows"/> answer the person's search, filter or library choice.</summary>
    internal bool RowsSearched { get; private set; }
    internal event EventHandler? SelectionChanged;
    internal event EventHandler? DetailChanged;

    // Results keep their configuration while a search for another one is pending.
    internal LibraryConfiguration RowsConfiguration => _rowsQuery?.Configuration ?? Configuration;
    internal LibraryConfiguration? FacetsConfiguration =>
        _rowsQuery is { IncludesFacets: true } query ? query.Configuration : null;

    internal async Task<Coverage?> ReadCoverage()
    {
        if (!IsAvailable || _store is not { } store)
            return null;
        try
        {
            var coverage = await store.ReadCoverage();
            return IsAvailable && ReferenceEquals(store, _store) ? coverage : null;
        }
        catch (OperationCanceledException)
        {
            System.Diagnostics.Debug.WriteLine("Library coverage read cancelled.");
        }
        catch (Exception error)
        {
            if (ReferenceEquals(store, _store))
                Report(error);
        }
        return null;
    }

#if CAPTURE
    internal Task SearchCompletion => _searching ?? Task.CompletedTask;
    internal bool IsReady => IsAvailable;

    internal Task<int> PrepareTiming() =>
        (
            _store ?? throw new InvalidOperationException("The timing capture has no store.")
        ).PrepareTiming();
#endif

    public IReadOnlyList<Facet> Facets { get; private set; } = [];
    public IReadOnlyDictionary<LibraryConfiguration, int> Counts { get; private set; } =
        new Dictionary<LibraryConfiguration, int>();
    public Selection Selection { get; private set; } = Selection.Empty;
    public LibraryRow? Selected =>
        Selection.Items.Count == 1 ? Selection.Items[0] as LibraryRow : null;
    public bool IsAvailable =>
        !_disposed
        && _hasCatalogue
        && _failure is null
        && _starting is { IsCompletedSuccessfully: true };
    public string Failure => _failure is null ? string.Empty : Text.Error(_failure);

    /// <summary>Ends when Library has read its saved provider choice, or failed to.</summary>
    internal Task Started => _starting ?? Task.CompletedTask;
    internal bool HasFailure => _failure is not null;
    internal Exception? FailureCause => _failure;
    internal bool CanShowTorrent => IsAvailable && _readiness != LibraryReadiness.Offline;

    // Retry and RetryTip act on the failure that Message shows.
    public string Message =>
        Selected?.OpeningFailure is not null ? Selected.Failure
        : _outcome is FetchOutcome.Failed fetch ? Error(fetch.Error)
        : Selected?.Entry is { Kind: FileKind.Video, HasMetadata: false }
        && AutomaticWait is not null
        && _videos?.Failure is { } failure
            ? Error(failure)
        : string.Empty;
    internal string RetryTip =>
        Selected?.OpeningFailure is not null ? Text.Get("library", "retry_open_tip")
        : (
            _outcome is FetchOutcome.Failed fetch
                ? fetch.Error.Provider ?? InformationProvider
                : Option
        )
            is { } option
            ? Text.Format("library", "retry_provider_tip", option.Name)
        : string.Empty;

    /// <summary>
    /// A default-provider failure blocking automatic work, otherwise null.
    /// </summary>
    internal string? AutomaticWait =>
        IsAutomaticDownloadEnabled && _videos?.Failure is not null && Option is { } option
            ? Text.Format("library", "waiting", option.Name)
            : null;

    internal string Error(Exception error)
    {
        var message = Text.Error(error);
        return error is ProviderException { IsWaiting: true, RetryAt: { } retry }
            ? Text.Format("library", "provider_retry_at", message, Text.Time(retry))
            : message;
    }

    public string Status
    {
        get
        {
            if (HasFailure)
                return Text.Get("notifications", "library_unavailable");
            var label = Text.Get(RowsConfiguration);
            if (_rowsQuery is not { } query)
                return label;
            var count = Text.FormatCount("library", "files", Rows.Count);
            if (query.Configuration != LibraryConfiguration.Files)
                count = label + " · " + count;
            if (query.Text.Length > 0 || query.Filters.Count > 0)
                count += " · " + Text.Get("window", "filtered");
            if (Selection.Items.Count > 0)
                count = Text.Format("window", "torrents_selected", count, Selection.Items.Count);
            return _readiness == LibraryReadiness.Offline
                ? Text.Format("window", "last_known", count)
                : count;
        }
    }
    internal string StatusGlyph => Glyph(RowsConfiguration);

    internal static string Glyph(LibraryConfiguration configuration) =>
        configuration switch
        {
            LibraryConfiguration.Videos => Segoe.Film,
            LibraryConfiguration.Music => Segoe.Music,
            _ => Segoe.Files,
        };
    internal string InformationStatus =>
        _rowsQuery?.Configuration != LibraryConfiguration.Videos || !IsAvailable
            ? string.Empty
            : AutomaticWait ?? string.Empty;
    public bool IsEmpty =>
        Query.Length == 0 && Filters.Count == 0 && !Counts.Values.Any(count => count > 0);

    // Only a completed search of an available collection shows that nothing
    // matched; otherwise the table stays blank.
    public string EmptyText =>
        _rowsQuery is null || !IsAvailable
            ? string.Empty
            : Text.Get(
                "library",
                IsEmpty
                    ? "empty"
                    : Configuration switch
                    {
                        LibraryConfiguration.Videos => "no_videos",
                        LibraryConfiguration.Music => "no_music",
                        _ => "no_matches",
                    }
            );
    private Detail? _loadedDetail;
    private (long EntryId, IReadOnlyList<Origin> Rows)? _origins;
    public string Cast => _loadedDetail?.Cast ?? string.Empty;
    public string Synopsis => _loadedDetail?.Synopsis ?? string.Empty;
    internal VideoChoice? Series => _loadedDetail?.Series;
    internal IReadOnlyList<Episode> Episodes => _loadedDetail?.Episodes ?? [];
    internal string Directors => _loadedDetail?.Directors ?? string.Empty;
    internal string Certification => _loadedDetail?.Certification ?? string.Empty;
    internal string BoxOffice =>
        _loadedDetail?.BoxOffice is { } takings
            ? Text.Format("library", "dollars", Text.Compact(takings))
            : string.Empty;
    public bool IsAutomaticDownloadEnabled => _videos?.Choice.AutomaticDownload == true;
    // The catalogue whose misses show as not found: the IMDb data while it is
    // installed, because the sweep asks it last, else the online provider.
    private string? LookupCatalog =>
        (DataProvider is { Dataset.IsInstalled: true } local ? local : Option)?.ProviderId;
    public string DownloadLabel => Text.Get("library", "download_information");
    public string FetchMetadataLabel => Text.Get("library", "fetch_metadata");
    public string FetchMetadataGlyph => Segoe.Download;
    public IReadOnlyList<Origin> Origins =>
        _origins is { } origins && origins.EntryId == Selected?.Entry.EntryId ? origins.Rows : [];

    internal bool HasOrigins(long entryId) => _origins?.EntryId == entryId;

    internal Task<IReadOnlyList<Origin>> ReadOrigins(long entryId, CancellationToken cancellation) =>
        _store?.ReadOrigins(entryId, cancellation) ?? Task.FromResult<IReadOnlyList<Origin>>([]);

    internal void ApplyOrigins(long entryId, IReadOnlyList<Origin> origins)
    {
        if (!IsAvailable || Selected?.Entry.EntryId != entryId)
            return;
        var changed = _origins?.EntryId != entryId || !Origins.SequenceEqual(origins);
        _origins = (entryId, origins);
        if (changed)
            Changed(nameof(Origins));
    }
    public string FileType { get; private set; } = string.Empty;
    public string Application { get; private set; } = string.Empty;
    public ImageSource? ApplicationIcon { get; private set; }
    public string OpenTip =>
        Application.Length == 0
            ? Text.Get("commands", "open")
            : Text.Format("library", "open_with", Application);
    public IReadOnlyDictionary<string, string> Filters =>
        _filters.TryGetValue(Configuration, out var filters)
            ? filters
            : new Dictionary<string, string>();
    public LibraryConfiguration Configuration
    {
        get => _configuration;
        set
        {
            if (_configuration == value)
                return;
            _selections[_configuration] = Selection;
            _configuration = value;
            Select(Selection.Empty);
            SearchChanged();
            Changed(nameof(Configuration));
        }
    }
    public string Query
    {
        get => _query;
        set
        {
            if (_query == value)
                return;
            _query = value;
            SearchChanged(typing: value.Length > 0);
            Changed(nameof(Query));
        }
    }

    internal bool ShowsFacets
    {
        get => _showsFacets;
        set
        {
            if (_showsFacets == value)
                return;
            _showsFacets = value;
            SearchChanged();
        }
    }

    internal void SubmitSearch() => SearchChanged();

    public ICommand Open { get; }
    public ICommand OpenFolder { get; }
    public ICommand Properties { get; }
    public ICommand EraseMetadata { get; }
    public ICommand FetchMetadata { get; }
    public ICommand ShowSettings { get; }
    public ICommand Retry { get; }
    public ICommand RefreshMetadata { get; }
    public ICommand ClearFilters { get; }
    public ICommand ShowTorrents { get; }

    /// <summary>Switches disk discovery on, from the empty state.</summary>
    public ICommand DiscoverMedia { get; }

    /// <summary>
    /// Whether the empty state offers <see cref="DiscoverMedia"/>: discovery
    /// is off and the Library database is open. MainViewModel sets it from
    /// the disk source's state.
    /// </summary>
    internal bool CanDiscover
    {
        get => _canDiscover;
        set
        {
            if (_canDiscover == value)
                return;
            _canDiscover = value;
            ((RelayCommand)DiscoverMedia).Refresh();
            Changed(nameof(CanDiscover));
        }
    }
    internal event EventHandler<LibraryRow>? OpenRequested;
    internal event EventHandler<string>? FolderRequested;
    internal event EventHandler<Origin>? TorrentRequested;
    internal event EventHandler<ProviderOption>? FetchMetadataRequested;
    internal event EventHandler? SettingsRequested;
    internal event EventHandler? TorrentsRequested;
    internal event EventHandler? DiscoveryRequested;
    internal event EventHandler? RetryRequested;
    internal event EventHandler? FiltersRequested;
    internal event EventHandler? PropertiesRequested;
    internal event EventHandler? CoverageChanged;
    internal event EventHandler<Exception>? CommandFailed;

    // Raised with the number of files Fetch metadata left unidentified
    // because the search limit refused their search.
    internal event EventHandler<int>? BatchLimited;
    public event PropertyChangedEventHandler? PropertyChanged;

    private readonly BackgroundWork _work;

    internal Browser(Strings text, DispatcherQueue dispatcher, BackgroundWork work)
    {
        _work = work;
        Text = text;
        _dispatcher = dispatcher;
        ShowTorrents = new RelayCommand(
            () =>
            {
                TorrentsRequested?.Invoke(this, EventArgs.Empty);
                return Task.CompletedTask;
            },
            () => true
        );
        DiscoverMedia = new RelayCommand(
            () => DiscoveryRequested?.Invoke(this, EventArgs.Empty),
            () => CanDiscover
        );
        Open = new RelayCommand(
            () =>
            {
                foreach (var row in Selection.Items.Cast<LibraryRow>().ToArray())
                    OpenRequested?.Invoke(this, row);
                return Task.CompletedTask;
            },
            () => IsAvailable && Selection.Items.Count > 0
        );
        OpenFolder = new RelayCommand(
            () =>
            {
                foreach (
                    var folder in Selection
                        .Items.Cast<LibraryRow>()
                        .Select(row => row.Entry.Folder)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToArray()
                )
                    FolderRequested?.Invoke(this, folder);
                return Task.CompletedTask;
            },
            () => IsAvailable && Selection.Items.Count > 0
        );
        Properties = new RelayCommand(
            () =>
            {
                PropertiesRequested?.Invoke(this, EventArgs.Empty);
                return Task.CompletedTask;
            },
            () => Selected is not null
        );
        FetchMetadata = new RelayCommand(
            () =>
            {
                if (
                    (
                        Option is { IsOnline: true } current
                            ? current
                            : OnlineProviders.FirstOrDefault()
                    ) is
                    { } option
                )
                    Fetch(option);
                return Task.CompletedTask;
            },
            () => CanLookup && SupportsMetadata
        );
        ShowSettings = new RelayCommand(
            () =>
            {
                SettingsRequested?.Invoke(this, EventArgs.Empty);
                return Task.CompletedTask;
            },
            () => true
        );
        EraseMetadata = new RelayCommand(
            async () =>
            {
                if (_erasing || _store is not { } store)
                    return;
                var entries = Selection
                    .Items.Cast<LibraryRow>()
                    .Select(row => row.Entry)
                    .Where(entry => entry.HasMetadata)
                    .ToArray();
                _erasing = true;
                RefreshCommands();
                try
                {
                    if (await store.EraseMetadata(entries, CancellationToken.None) is { } failure)
                        throw new VideoException(failure);
                }
                catch (OperationCanceledException)
                {
                    System.Diagnostics.Debug.WriteLine("Library metadata removal cancelled.");
                }
                catch (Exception error)
                {
                    if (ReferenceEquals(store, _store))
                        ReportCommand(error);
                }
                finally
                {
                    _erasing = false;
                    Refresh();
                }
            },
            () =>
                CanLookup
                && !_erasing
                && Selection.Items.Cast<LibraryRow>().Any(row => row.Entry.HasMetadata)
        );
        RefreshMetadata = new RelayCommand(RequestInformation, () => CanRefresh);
        Retry = new RelayCommand(
            () =>
            {
                if (Selected?.OpeningFailure is not null)
                    Open.Execute(null);
                else
                {
                    _videos?.Retry();
                    if (Selected?.Entry.HasMetadata == true)
                        RefreshMetadata.Execute(null);
                    else
                        FetchMetadata.Execute(null);
                }
                return Task.CompletedTask;
            },
            () =>
                Selected?.OpeningFailure is not null ? Open.CanExecute(null)
                : _outcome is FetchOutcome.Failed fetch
                    ? !(fetch.Error is ProviderException { IsWaiting: true })
                        && RefreshMetadata.CanExecute(null)
                : AutomaticWait is not null
                    && _videos?.Failure is { } failure
                    && !failure.IsWaiting
                    && FetchMetadata.CanExecute(null)
        );
        ClearFilters = new RelayCommand(
            () =>
            {
                _filters.Remove(Configuration);
                Changed(nameof(Filters));
                SearchChanged();
                return Task.CompletedTask;
            },
            () => Filters.Count > 0
        );
    }

    internal void Attach(Store store, VideoLookup videos, FileFacts facts)
    {
        _store = store;
        _videos = videos;
        if (DataProvider is { Dataset: { } dataset } option)
        {
            Download = new DataDownload(
                dataset,
                _work,
                change => ReplaceData(videos, option, change)
            );
            Download.Failed += (_, error) =>
            {
                if (error is VideoException failure)
                    failure.Provider ??= option;
                ReportCommand(error);
            };
        }
        _facts = facts;
        videos.Changed += OnVideosChanged;
        videos.Stored += OnStored;
        videos.BatchFailed += OnBatchFailed;
        videos.BatchLimited += OnBatchLimited;
        videos.Failed += OnWorkerFailed;
        facts.Changed += OnStored;
        facts.Failed += OnWorkerFailed;
        _starting = videos.Initialize(Text.Language);
        _ = Observe();
    }

    private void OnVideosChanged(object? sender, EventArgs args) =>
        _dispatcher.TryEnqueue(() =>
        {
            if (ReferenceEquals(sender, _videos))
                RefreshInformation();
        });

    private void OnStored(object? sender, EventArgs args) =>
        _dispatcher.TryEnqueue(() =>
        {
            if (ReferenceEquals(sender, _videos) || ReferenceEquals(sender, _facts))
                StoredChanged();
        });

    private void OnBatchFailed(object? sender, Exception error) =>
        _dispatcher.TryEnqueue(() =>
        {
            if (ReferenceEquals(sender, _videos))
                ReportCommand(error);
        });

    private void OnBatchLimited(object? sender, int files) =>
        _dispatcher.TryEnqueue(() =>
        {
            if (!_disposed && ReferenceEquals(sender, _videos))
                BatchLimited?.Invoke(this, files);
        });

    private void OnWorkerFailed(object? sender, Exception error) =>
        _dispatcher.TryEnqueue(() =>
        {
            if (ReferenceEquals(sender, _videos) || ReferenceEquals(sender, _facts))
                Report(error);
        });

    // Lookups, file facts and subtitles can store many files a second. Each
    // refresh searches the Library again and replaces the table's rows. Changes
    // refresh the rows at once, then at most once a second while they arrive.
    internal void StoredChanged()
    {
        _stored = true;
        if (!_pacing)
            _ = PaceRefresh();
    }

    private async Task PaceRefresh()
    {
        _pacing = true;
        while (_stored && !_disposed)
        {
            _stored = false;
            Refresh();
            await Task.Delay(TimeSpan.FromSeconds(1));
        }
        _pacing = false;
    }

    internal Task<VideoSearch> FindVideo(
        string query,
        string fileName,
        ProviderOption source,
        CancellationToken cancellation,
        FetchScope scope = FetchScope.New,
        int? year = null,
        bool automatic = false
    ) =>
        _videos is null
            ? Task.FromResult(new VideoSearch([], true))
            : _videos.Search(query, fileName, source, cancellation, scope, year, automatic);

    internal Task<RequestBlock?> Protection(
        string query,
        string fileName,
        ProviderOption source,
        CancellationToken cancellation,
        int? year = null,
        bool automatic = false
    ) =>
        _videos is null
            ? Task.FromResult<RequestBlock?>(null)
            : _videos.Protection(query, fileName, source, cancellation, year, automatic);

    internal Task<IReadOnlyList<VideoFetch>> Plan(
        IReadOnlyCollection<Entry> entries,
        ProviderOption source,
        CancellationToken cancellation
    ) =>
        _videos is null
            ? Task.FromResult<IReadOnlyList<VideoFetch>>([])
            : _videos.Plan(entries, source, cancellation);

    /// <summary>
    /// Fetches the files whose answer is in <paramref name="answers"/>: files
    /// never asked keep local protection, asking again overrides it, and files
    /// already found are refreshed.
    /// </summary>
    internal void Fetch(
        IReadOnlyCollection<VideoFetch> entries,
        ProviderOption source,
        IReadOnlySet<ProviderAnswer> answers
    )
    {
        if (_videos is null)
            return;
        foreach (var answer in answers)
        {
            var scope = answer switch
            {
                ProviderAnswer.Unasked => FetchScope.New,
                ProviderAnswer.NotFound => FetchScope.Missing,
                _ => FetchScope.All,
            };
            _videos.Fetch(
                entries
                    .Where(entry => entry.Answer == answer)
                    .Select(entry => entry.Entry)
                    .ToArray(),
                source,
                scope
            );
        }
    }

    internal async Task SaveMetadata(
        Entry entry,
        VideoChoice choice,
        ProviderOption source,
        CancellationToken cancellation,
        FetchScope scope = FetchScope.New
    )
    {
        await (
            _videos ?? throw new InvalidOperationException("Library has no video lookup.")
        ).Identify(entry, choice, source, cancellation, scope);
        // The person's choice answers what the Inspector's last lookup reported.
        if (Selected?.Entry.EntryId == entry.EntryId)
        {
            _outcome = null;
            ShowInformation();
        }
    }

    internal async Task Recover()
    {
        _failure = null;
        Changed(nameof(Failure));
        if (_starting is { IsFaulted: true } && _videos is not null)
            _starting = _videos.Initialize(Text.Language);
        RetryRequested?.Invoke(this, EventArgs.Empty);
        await Observe();
        if (
            !_disposed
            && _failure is null
            && _videos is not null
            && _starting is { IsCompletedSuccessfully: true }
        )
            _videos.Retry();
    }

    internal Task Observe(LibraryReadiness readiness)
    {
        lock (_gate)
        {
            if (_disposed)
                return Task.CompletedTask;
            _readiness = readiness;
            _hasCatalogue |= readiness != LibraryReadiness.Offline;
        }
        return Observe();
    }

    private async Task Observe()
    {
        if (_disposed)
            return;
        if (!IsAvailable)
            RefreshReadiness();
        var starting = _starting;
        try
        {
            if (starting is not null)
                await starting;
            if (!_disposed && ReferenceEquals(starting, _starting))
                RefreshReadiness();
        }
        catch (Exception error)
        {
            if (!_disposed && ReferenceEquals(starting, _starting))
                Report(error);
        }
    }

    internal void Disconnect()
    {
        lock (_gate)
        {
            _readiness = LibraryReadiness.Offline;
            Pause();
        }
        _dispatcher.TryEnqueue(() =>
        {
            if (!_disposed)
                RefreshReadiness();
        });
    }

    private void Pause()
    {
        if (_disposed)
            return;
        _facts?.SetConnected(false);
        _videos?.Refresh(false, Text.Language);
    }

    private void RefreshReadiness()
    {
        lock (_gate)
        {
            if (CanLookup)
            {
                _facts?.SetConnected(true);
                _videos?.Refresh(true, Text.Language);
            }
            else
                Pause();
        }
        if (!IsAvailable)
            CancelRequests();
        if (IsAvailable && !_available)
            Refresh();
        else
        {
            RefreshState();
            RefreshCommands();
            Changed(nameof(Status));
        }
    }

    private void CancelRequests()
    {
        _typing = false;
        _revision++;
        _search?.Cancel();
        _rating?.Cancel();
        _detail?.Cancel();
        CancelInformation();
    }

    // Their listeners rebuild menus and the empty state, which closes what
    // the person has open, so these notify only when they change.
    private void RefreshState()
    {
        if (_canShowTorrent != CanShowTorrent)
        {
            _canShowTorrent = CanShowTorrent;
            Changed(nameof(CanShowTorrent));
        }
        if (_available != IsAvailable)
        {
            _available = IsAvailable;
            Changed(nameof(IsAvailable));
        }
        if (_emptyText != EmptyText)
        {
            _emptyText = EmptyText;
            Changed(nameof(EmptyText));
        }
    }

    internal void SetVisible(bool visible)
    {
        _visible = visible;
        if (!visible)
            CancelRequests();
        else
            Refresh();
        ShareDisplayed();
    }

    /// <summary>
    /// Sets the entries whose rows the table realizes. Library reads file
    /// facts and identifies videos only for these, and only while the page
    /// shows.
    /// </summary>
    internal void SetDisplayed(IReadOnlySet<long> entries)
    {
        _displayed = entries;
        ShareDisplayed();
    }

    /// <summary>
    /// The entries on screen while the page shows. The host passes them to
    /// the subtitle feature, which checks only their folders for subtitle files.
    /// </summary>
    internal IReadOnlySet<long> Displayed { get; private set; } = new HashSet<long>();

    /// <summary>Raised on the UI thread when <see cref="Displayed"/> changes.</summary>
    internal event EventHandler? DisplayedChanged;

    private void ShareDisplayed()
    {
        // Only rows of the current results can be on screen.
        Displayed = _visible
            ? _displayed.Where(_rows.ContainsKey).ToHashSet()
            : new HashSet<long>();
        _facts?.SetDisplayed(Displayed);
        _videos?.SetDisplayed(Displayed);
        DisplayedChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Filter(string section, string? value, int? season = null)
    {
        if (!_filters.TryGetValue(Configuration, out var filters))
            _filters[Configuration] = filters = [];
        if (value is null)
            filters.Remove(section);
        else
            filters[section] = value;
        if (section == "series")
        {
            if (value is not null && season is { } number)
                filters["season"] = number.ToString(
                    System.Globalization.CultureInfo.InvariantCulture
                );
            else
                filters.Remove("season");
        }
        Changed(nameof(Filters));
        FiltersRequested?.Invoke(this, EventArgs.Empty);
        SearchChanged();
    }

    internal void FilterSeries(VideoChoice series, int? season = null) =>
        Filter("series", Store.SeriesKey(series), season);

    internal string FilterText(string section, string value) =>
        section switch
        {
            "series" => Facets
                .FirstOrDefault(facet => facet.Section == section && facet.Value == value)
                ?.Label
                ?? Text.Get("library", "series"),
            "season" => Text.Format("library", "season_number", value),
            "kind" when int.TryParse(value, out var kind) && Enum.IsDefined((FileKind)kind) =>
                Text.Get((FileKind)kind),
            "type" => TypeText(value),
            _ when Store.Buckets.ContainsKey(section) => Text.Get(
                "library",
                value switch
                {
                    "empty" => "zero_size",
                    "year" => "this_year",
                    _ => value,
                }
            ),
            _ => value,
        };

    internal string TypeText(string type) =>
        Text.Get("library", type.Length == 0 ? "unidentified" : type);

    internal void Refresh()
    {
        if (_disposed)
            return;
        RefreshRows();
        DetailChanged?.Invoke(this, EventArgs.Empty);
        RefreshState();
        RefreshCommands();
        CoverageChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshRows()
    {
        _refresh = true;
        if (
            _visible
            && IsAvailable
            && _store is not null
            && (_searching is null || _searching.IsCompleted)
        )
            _searching = Search();
    }

    private void SearchChanged(bool typing = false)
    {
        _typing = typing;
        _revision++;
        _search?.Cancel();
        RefreshRows();
        ((RelayCommand)ClearFilters).Refresh();
    }

    private async Task Search()
    {
        while (_visible && IsAvailable && _store is not null)
        {
            var revision = _revision;
            _refresh = false;
            _rating?.Cancel();
            using var cancellation = new CancellationTokenSource();
            _search = cancellation;
            try
            {
                if (_typing)
                {
                    _typing = false;
                    await Task.Delay(FileSelection.SearchPause, cancellation.Token);
                }
                var query = new Query(Query, Configuration)
                {
                    CatalogId = LookupCatalog,
                    IncludesFacets = ShowsFacets,
                    Configurations = _filters.ToDictionary(
                        pair => pair.Key,
                        pair =>
                            (IReadOnlyDictionary<string, string>)
                                new Dictionary<string, string>(pair.Value)
                    ),
                };
                var matches = await _store.Search(query, cancellation.Token);
                if (revision != _revision || !IsAvailable || !_visible)
                    continue;
                var previous = Selected;
                var previousEntry = previous?.Entry;
                var retained = new HashSet<long>();
                var rows = new List<LibraryRow>(matches.Entries.Count);
                List<LibraryRow> updated = [];
                List<Entry> unrated = [];
                var rowsChanged = _rowsQuery?.Configuration != query.Configuration;
                foreach (var entry in matches.Entries)
                {
                    retained.Add(entry.EntryId);
                    // An unchanged entry keeps the IMDb rating it already
                    // received, so a search neither blanks nor re-sorts it.
                    var isKnown =
                        _imdb.TryGetValue(entry.EntryId, out var known) && known.Source == entry;
                    var shown = isKnown ? known.Rated : entry;
                    if (!isKnown || known.Version != _dataVersion)
                        unrated.Add(entry);
                    if (!_rows.TryGetValue(entry.EntryId, out var row))
                        _rows[entry.EntryId] = row = new LibraryRow(shown, this);
                    else
                    {
                        if (row.Entry != shown)
                        {
                            rowsChanged = true;
                            updated.Add(row);
                        }
                        row.Update(shown);
                    }
                    rows.Add(row);
                }
                foreach (var key in _rows.Keys.Where(key => !retained.Contains(key)).ToArray())
                    _rows.Remove(key);
                // Without text or filters, Videos and Files find every video,
                // so an entry they lack has left Library or needs no rating.
                if (
                    query is
                    {
                        Text.Length: 0,
                        Filters.Count: 0,
                        Configuration: not LibraryConfiguration.Music,
                    }
                )
                    foreach (var key in _imdb.Keys.Where(key => !retained.Contains(key)).ToArray())
                        _imdb.Remove(key);
                // A row the search removed stops being read, even when no cell
                // shows another row in its place.
                ShareDisplayed();
                rowsChanged |= !Rows.SequenceEqual(rows);
                var facetsChanged =
                    query.IncludesFacets
                    && (
                        FacetsConfiguration != query.Configuration
                        || !Facets.SequenceEqual(matches.Facets)
                    );
                var countsChanged =
                    Counts.Count != matches.Counts.Count
                    || Counts.Any(pair =>
                        !matches.Counts.TryGetValue(pair.Key, out var count) || count != pair.Value
                    );
                if (rowsChanged)
                {
                    // Every person's change raises the revision; a background refresh keeps it.
                    RowsSearched = revision != _rowsRevision;
                    Rows = rows;
                    UpdatedRows = updated;
                }
                _rowsRevision = revision;
                _rowsQuery = query;
                if (query.IncludesFacets)
                    Facets = matches.Facets;
                Counts = matches.Counts;
                var selection =
                    _selections.Remove(Configuration, out var remembered)
                    && Selection.Items.Count == 0
                        ? remembered
                        : Selection;
                var items = selection
                    .Items.Cast<LibraryRow>()
                    .Where(row => retained.Contains(row.Entry.EntryId))
                    .Select(row => _rows[row.Entry.EntryId])
                    .ToArray();
                var current =
                    selection.Current is LibraryRow focused
                    && _rows.TryGetValue(focused.Entry.EntryId, out var restored)
                        ? restored
                        : items.FirstOrDefault();
                Select(new Selection(items, current));
                if (
                    Selected is not null
                    && ReferenceEquals(previous, Selected)
                    && previousEntry != Selected.Entry
                )
                    DetailChanged?.Invoke(this, EventArgs.Empty);
                if (Selected is not null && previousEntry?.Path != Selected.Entry.Path)
                    Changed(nameof(Selected));
                if (rowsChanged)
                    Changed(nameof(Rows));
                if (facetsChanged)
                    Changed(nameof(Facets));
                if (countsChanged)
                    Changed(nameof(Counts));
                Changed(nameof(Status));
                RefreshState();
                RefreshCommands();
                if (unrated.Count > 0)
                    _ratings = Rate(unrated, query, revision);
                await RefreshOrigins(cancellation.Token);
            }
            catch (OperationCanceledException)
            {
                System.Diagnostics.Debug.WriteLine("Library search cancelled.");
            }
            catch (Exception error)
            {
                if (!cancellation.IsCancellationRequested)
                    Report(error);
            }
            finally
            {
                if (ReferenceEquals(_search, cancellation))
                    _search = null;
            }
            if (revision == _revision && !_refresh)
                return;
        }
    }

    // The torrents of the selected file stay shown while they are read again.
    // Those of another file are dropped, because no refresh reads them.
    private async Task RefreshOrigins(CancellationToken cancellation)
    {
        if (_origins is not { } origins)
            return;
        if (Selected?.Entry.EntryId == origins.EntryId)
            ApplyOrigins(origins.EntryId, await ReadOrigins(origins.EntryId, cancellation));
        else
            _origins = null;
    }

    // The IMDb lookup runs after the rows are shown, so it never delays them.
    // A row changes only when its rating differs from the one it shows, and
    // the table then settles its sort once for the batch.
    private async Task Rate(IReadOnlyList<Entry> unrated, Query query, int revision)
    {
        using var cancellation = new CancellationTokenSource();
        _rating = cancellation;
        var store = _store!;
        var previous = _ratings;
        // Data replaced during the lookup makes its ratings out of date.
        var version = _dataVersion;
        try
        {
            if (previous is not null)
                await previous;
            // Store.Rate interprets every file name before its first wait,
            // which would delay input on this thread.
            var rated = await Task.Run(
                () => store.Rate(unrated, cancellation.Token),
                cancellation.Token
            );
            if (
                cancellation.IsCancellationRequested
                || revision != _revision
                || !ReferenceEquals(_rowsQuery, query)
                || !ReferenceEquals(store, _store)
                || !IsAvailable
                || !_visible
            )
                return;
            var changed = false;
            for (var index = 0; index < unrated.Count; index++)
            {
                var entry = unrated[index];
                var shown = rated.Entries[index];
                _imdb[entry.EntryId] = (entry, shown, rated.IsComplete ? version : null);
                if (_rows.TryGetValue(entry.EntryId, out var row) && row.Entry != shown)
                {
                    row.Update(shown);
                    changed = true;
                }
            }
            if (changed)
            {
                Changed(nameof(Rows));
                DetailChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (OperationCanceledException)
        {
            System.Diagnostics.Debug.WriteLine("Library ratings cancelled.");
        }
        catch (Exception error)
        {
            if (!cancellation.IsCancellationRequested && ReferenceEquals(store, _store))
                ReportCommand(error);
        }
        finally
        {
            if (ReferenceEquals(_rating, cancellation))
                _rating = null;
        }
    }

    public void Select(LibraryRow? row) =>
        Select(row is null ? Selection.Empty : new Selection([row], row));

    internal void Select(Selection selection)
    {
        if (
            Selection.Items.SequenceEqual(selection.Items)
            && ReferenceEquals(Selection.Current, selection.Current)
        )
            return;
        var previous = Selected;
        Selection = selection;
        if (!ReferenceEquals(previous, Selected))
        {
            CancelInformation();
            FileType = Application = string.Empty;
            ApplicationIcon = null;
            Changed(nameof(Selected));
            Changed(nameof(Section));
            Changed(nameof(CanShowInformation));
            Changed(nameof(Message));
        }
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        Changed(nameof(Selection));
        Changed(nameof(SupportsMetadata));
        Changed(nameof(Status));
        RefreshCommands();
    }

    internal async Task ReadDetail(CancellationToken token)
    {
        if (_loadedDetail?.Entry.EntryId != Selected?.Entry.EntryId)
        {
            _loadedDetail = null;
            _outcome = null;
        }
        if (
            token.IsCancellationRequested
            || _store is null
            || Selected is not { } selected
            || !IsAvailable
        )
            return;
        _detail?.Cancel();
        var entry = selected.Entry;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        _detail = cancellation;
        try
        {
            var detail = await _store.Detail(entry.EntryId, LookupCatalog, cancellation.Token);
            if (
                !ReferenceEquals(selected, Selected)
                || selected.Entry != entry
                || cancellation.IsCancellationRequested
                || !IsAvailable
            )
                return;
            var changed =
                _loadedDetail?.Entry != detail?.Entry
                || Cast != (detail?.Cast ?? string.Empty)
                || Synopsis != (detail?.Synopsis ?? string.Empty)
                || Series != detail?.Series
                || Directors != (detail?.Directors ?? string.Empty)
                || Certification != (detail?.Certification ?? string.Empty)
                || _loadedDetail?.BoxOffice != detail?.BoxOffice
                || !Episodes.SequenceEqual(detail?.Episodes ?? []);
            _loadedDetail = detail;
            ApplyOrigins(entry.EntryId, detail?.Origins ?? []);
            if (changed)
            {
                Changed(nameof(Cast));
                Changed(nameof(Synopsis));
            }
        }
        catch (OperationCanceledException)
        {
            System.Diagnostics.Debug.WriteLine("Library detail read cancelled.");
        }
        catch (Exception error)
        {
            if (!cancellation.IsCancellationRequested)
                Report(error);
        }
        finally
        {
            if (ReferenceEquals(_detail, cancellation))
                _detail = null;
        }
    }

    internal void ShowTorrent(string origin)
    {
        if (CanShowTorrent && Origins.FirstOrDefault(item => item.OriginId == origin) is { } source)
            TorrentRequested?.Invoke(this, source);
    }

    internal void ReportCommand(Exception error)
    {
        var store = _store;
        if (error is SqliteException or DatabaseVersionException)
            Report(error);
        else
            _dispatcher.TryEnqueue(() =>
            {
                if (!_disposed && ReferenceEquals(store, _store))
                    CommandFailed?.Invoke(this, error);
            });
    }

    internal void Report(Exception error)
    {
        var store = _store;
        _dispatcher.TryEnqueue(() =>
        {
            if (_disposed || !ReferenceEquals(store, _store))
                return;
            _failure = error;
            RefreshReadiness();
            Changed(nameof(Failure));
            Changed(nameof(Message));
        });
    }

    internal void Opened(LibraryRow row, string path, Exception? error)
    {
        if (row.Entry.Path != path)
            return;
        row.OpeningFailure = error;
        row.Refresh();
        if (ReferenceEquals(row, Selected))
            Changed(nameof(Message));
    }

    internal void Associate(FileAssociation association)
    {
        var extension = Path.GetExtension(Selected?.Entry.Path) ?? string.Empty;
        FileType =
            association.Type.Length == 0 ? extension : association.Type + " (" + extension + ")";
        Application = association.Application;
        ApplicationIcon = association.Icon;
        Changed(nameof(FileType));
    }

    internal void RefreshText()
    {
        foreach (var row in Rows)
            row.Refresh();
        Changed(string.Empty);
    }

    private void Changed(string property) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));

    private void RefreshCommands()
    {
        foreach (
            var command in new[]
            {
                Open,
                OpenFolder,
                Properties,
                FetchMetadata,
                ShowSettings,
                EraseMetadata,
                Retry,
                ClearFilters,
                RefreshMetadata,
            }
        )
            ((RelayCommand)command).Refresh();
    }

    internal Dictionary<LibraryConfiguration, Dictionary<string, string>> SaveFilters() =>
        _filters.ToDictionary(pair => pair.Key, pair => new Dictionary<string, string>(pair.Value));

    internal void RestoreFilters(
        IReadOnlyDictionary<LibraryConfiguration, Dictionary<string, string>> filters
    )
    {
        foreach (var pair in filters)
            if (Enum.IsDefined(pair.Key))
                _filters[pair.Key] = new Dictionary<string, string>(pair.Value);
        Changed(nameof(Filters));
        Refresh();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            Pause();
            _disposed = true;
        }
        Stop();
    }

    private void Stop()
    {
        Disconnect();
        CancelRequests();
        if (_videos is not null)
        {
            _videos.Changed -= OnVideosChanged;
            _videos.Stored -= OnStored;
            _videos.BatchFailed -= OnBatchFailed;
            _videos.BatchLimited -= OnBatchLimited;
            _videos.Failed -= OnWorkerFailed;
        }
        _ = Download?.Cancel();
        if (_facts is not null)
        {
            _facts.Changed -= OnStored;
            _facts.Failed -= OnWorkerFailed;
        }
    }

    public ValueTask DisposeAsync() => new(_closing ??= Drain());

    private async Task Drain()
    {
        Dispose();
        await Detach();
    }

    internal async Task Detach()
    {
        Stop();
        var starting = _starting;
        var searching = _searching;
        var ratings = _ratings;
        var facts = _facts;
        var videos = _videos;
        var download = Download;
        _starting = null;
        _hasCatalogue = false;
        _store = null;
        _facts = null;
        _videos = null;
        Download = null;
        if (download is not null)
            await download.Cancel();
        _rows.Clear();
        _imdb.Clear();
        _origins = null;
        _selections.Clear();
        Select(Selection.Empty);
        Rows = [];
        _rowsQuery = null;
        Facets = [];
        Counts = new Dictionary<LibraryConfiguration, int>();
        _failure = null;
        Changed(string.Empty);
        RefreshState();
        if (starting is not null)
        {
            try
            {
                await starting;
            }
            catch (Exception error)
            {
                System.Diagnostics.Debug.WriteLine(error);
            }
        }
        if (facts is not null)
            await facts.DisposeAsync();
        if (videos is not null)
        {
            // Closing the lookup cancels its changes, so the person's last
            // provider choice finishes saving first.
            await _choiceSave;
            await videos.DisposeAsync();
        }
        if (searching is not null)
            await searching;
        if (ratings is not null)
            await ratings;
    }
}

public sealed class LibraryRow(Entry entry, Browser library) : INotifyPropertyChanged
{
    private Strings Text => library.Text;
    internal Exception? OpeningFailure { get; set; }
    public string Failure =>
        OpeningFailure is null
            ? string.Empty
            : (
                OpeningFailure is Win32Exception { NativeErrorCode: 2 }
                    ? Text.Get("library", "missing")
                : OpeningFailure
                    is Win32Exception { NativeErrorCode: 3 or 5 or 21 or 53 or 64 or 67 or 1231 }
                    ? Text.Get("library", "unavailable")
                : Text.Get("library", "opening_error")
            )
                + " "
                + Text.Error(OpeningFailure);
    public Entry Entry { get; private set; } = entry;
    public string Name => Entry.Name;
    public string Glyph => OpeningFailure is not null ? Segoe.CircleX : KindGlyph;

    // The file's kind, which a failed open does not change.
    internal string KindGlyph =>
        Entry.Kind == FileKind.Video && Entry.Type == "episode" ? Segoe.Tv
        : FileName.Glyph(Entry.Kind);
    public string Folder => Entry.Folder;
    public string Title => Entry.Title;
    public string Type => library.TypeText(Entry.Type);
    public string Year => Entry.Year?.ToString() ?? string.Empty;
    public string ImdbRating => RatingCell(RatingSource.Imdb);
    public string TmdbRating => RatingCell(RatingSource.Tmdb);
    public string RottenTomatoesRating => RatingCell(RatingSource.RottenTomatoes);
    public string PopcornmeterRating => RatingCell(RatingSource.Popcornmeter);
    public string MetacriticRating => RatingCell(RatingSource.Metacritic);
    public string ImdbTip => RatingTip(RatingSource.Imdb);
    public string TmdbTip => RatingTip(RatingSource.Tmdb);
    public string RottenTomatoesTip => RatingTip(RatingSource.RottenTomatoes);
    public string PopcornmeterTip => RatingTip(RatingSource.Popcornmeter);
    public string MetacriticTip => RatingTip(RatingSource.Metacritic);
    public string Genres => Entry.Genres;
    public string Cast => Entry.Cast;

    // Table cells. Details and sorting read the plain values above, because a
    // dash there would show as a field and sort among real values.
    public string YearCell => Provided(Year);
    public string GenresCell => Provided(Genres);
    public string CastCell => Provided(Cast);
    public string Artist => Entry.Artist;
    public string Album => Entry.Album;
    public string Subtitles =>
        HasOneSubtitle
            ? Text.LanguageName(Entry.Subtitles[0])
            : string.Join(", ", Entry.Subtitles.Select(language => language.ToUpperInvariant()));

    // The cell shows one language by its name and several by their codes, which
    // the tooltip names.
    public bool HasOneSubtitle => Entry.Subtitles.Count == 1;
    public string? SubtitlesTip =>
        Entry.Subtitles.Count > 1
            ? string.Join(", ", Entry.Subtitles.Select(Text.LanguageName))
            : null;
    public string Track => Entry.Track?.ToString() ?? string.Empty;
    public string Duration =>
        Entry.Duration is { } seconds
            ? TimeSpan.FromSeconds(seconds).ToString(@"h\:mm\:ss")
            : string.Empty;
    public string Bitrate =>
        Entry.Bitrate is { } bits
            ? bits >= 1_000_000
                ? Text.Format("library", "bitrate_mbps", bits / 1_000_000d)
                : Text.Format("library", "bitrate_kbps", bits / 1_000d)
            : string.Empty;
    public string Resolution =>
        Entry.Width is { } width && Entry.Height is { } height
            ? Text.Format("library", "dimensions", width, height)
            : string.Empty;
    public string Size => Text.Bytes(Entry.Size);
    public string Modified =>
        Entry.Modified is { } time
            ? Text.Time(DateTimeOffset.FromUnixTimeSeconds(time))
            : string.Empty;
    public string Created =>
        Entry.Created is { } time
            ? Text.Time(DateTimeOffset.FromUnixTimeSeconds(time))
            : string.Empty;
    public string Kind => Text.Get(Entry.Kind);

    /// <summary>
    /// The score on the site's own scale, as IMDb's 6.7, Rotten Tomatoes' 59%
    /// or Metacritic's 50, followed by the vote count, because a high score
    /// from a few votes means little. Empty when the site has no rating.
    /// </summary>
    internal string RatingText(RatingSource source) =>
        source.Read(Entry.Ratings) is not { } rating ? string.Empty
        : rating.Votes is { } votes
            ? Text.Format("library", "rating_votes", Score(source, rating), Text.Compact(votes))
        : Score(source, rating);

    private string Score(RatingSource source, Rating rating)
    {
        var value = rating.Value / 10 * source.Maximum;
        return source.IsPercent ? Text.Format("units", "percent", value / 100)
            : source.Maximum == 10 ? value.ToString("0.0")
            : value.ToString("0");
    }

    private string RatingCell(RatingSource source) =>
        Provided(source.Read(Entry.Ratings) is { } rating ? Score(source, rating) : string.Empty);

    // An empty provider cell of an unmatched file shows a dash, so a file the
    // provider does not have differs from one not looked up yet. Only table
    // cells use it.
    private string Provided(string value) =>
        value.Length == 0 && Entry.IsUnmatched ? Strings.NoValue : value;

    internal string RatingTip(RatingSource source)
    {
        if (source.Read(Entry.Ratings) is not { } rating)
            return string.Empty;
        var sample = Text.Get(
            "library",
            "sample_" + source.Sample(Entry.Ratings).ToString().ToLowerInvariant()
        );
        if (rating.Kind == VideoKind.Series)
            sample += " · " + Text.Get("library", "series_rating");
        if (rating.Votes is not { } votes)
            return sample;
        var count = Text.FormatCount(
            "library",
            source == RatingSource.RottenTomatoes || source == RatingSource.Metacritic
                ? "reviews"
                : "votes",
            votes
        );
        return count + "\n" + sample;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    internal void Update(Entry value)
    {
        if (Entry == value)
            return;
        if (Entry.Path != value.Path)
            OpeningFailure = null;
        Entry = value;
        Refresh();
    }

    internal void Refresh() =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}
