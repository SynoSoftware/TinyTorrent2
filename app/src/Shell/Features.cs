using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.UI.Dispatching;
using SQLitePCL;
using Syno.TinyTorrent.Library;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Engine;
using Syno.TinyTorrent.Shared.Network;
using Syno.TinyTorrent.Shared.Storage;
using ImdbDataset = Syno.TinyTorrent.Library.Imdb.Dataset;
using ImdbProvider = Syno.TinyTorrent.Library.Imdb.Provider;
using LibraryBrowser = Syno.TinyTorrent.Library.Browser;
using LibrarySource = Syno.TinyTorrent.Torrents.LibrarySource;
using MdbListProvider = Syno.TinyTorrent.Library.MdbList.Provider;
using OmdbProvider = Syno.TinyTorrent.Library.Omdb.Provider;
using SubtitleAcquisition = Syno.TinyTorrent.Subtitles.Acquisition;
using TmdbProvider = Syno.TinyTorrent.Library.Tmdb.Provider;
using WikidataProvider = Syno.TinyTorrent.Library.Wikidata.Provider;

namespace Syno.TinyTorrent.Shell;

/// <summary>
/// Starts, watches, resets and closes the features that share the Library
/// database: Library lookup, subtitles and geolocation. Neither feature owns
/// the other's lifetime, so this host coordinates them.
/// </summary>
internal sealed class Features
{
    private readonly MainViewModel _owner;
    private readonly PipeClient _client;
    private readonly ProviderHttp _http;
    private readonly DispatcherQueue _dispatcher;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _access = new(1);
    private bool _refreshing;
    private bool _pending;
    private Database? _database;
    private Task<bool>? _opening;
    private RequestPolicy? _policy;
    private LibrarySource? _source;
    private DiskSource? _disk;
    private bool _libraryShown;
    private bool _active;
    private HttpRoute? _route;
    private bool _routePending;
    private Task? _subtitlesStarting;
    private Task? _settled;
    private bool _resetting;
    private Exception? _failure;

    internal Features(
        MainViewModel owner,
        PipeClient client,
        ProviderHttp http,
        DispatcherQueue dispatcher
    )
    {
        _owner = owner;
        _client = client;
        _http = http;
        _dispatcher = dispatcher;
        Library.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(Library.Failure) or "")
                Raise();
        };
        Library.DisplayedChanged += (_, _) => Subtitles?.SetDisplayed(Library.Displayed);
    }

    /// <summary>
    /// Raised on the UI thread when <see cref="Failure"/>, <see cref="Subtitles"/>,
    /// <see cref="LookupLimit"/> or the subtitle state may have changed.
    /// </summary>
    internal event EventHandler? Changed;

    /// <summary>Raised on the UI thread when <see cref="Disk"/> or its state may have changed.</summary>
    internal event EventHandler? DiskChanged;

    internal bool IsClosed { get; private set; }

    // Disk discovery, once the Library database is open and its saved option
    // is read, so no surface shows a state before it is known.
    internal DiskSource? Disk => _disk is { IsStarted: true } disk ? disk : null;

    internal SubtitleAcquisition? Subtitles { get; private set; }

    internal int LookupLimit => _policy?.Limit ?? RequestPolicy.DefaultLimit;

    // Whether the saved proxy or adapter applies yet. The update check waits
    // for it too, so no request leaves before it does.
    internal bool HasRoute => _route is not null;

    internal FeatureFailure? Failure =>
        (_failure ?? Library.FailureCause ?? Subtitles?.DatabaseFailure) is { } cause
            ? new(
                cause,
                _failure is null && !Library.HasFailure && _database?.IsIncompatible != true,
                Condition(cause)
            )
            : null;

    private DatabaseCondition Condition(Exception cause) =>
        _database?.IsIncompatible == true ? DatabaseCondition.Incompatible
        : cause is SqliteException { SqliteErrorCode: raw.SQLITE_READONLY }
            && _database?.IsReadOnlyFile == true
            ? DatabaseCondition.ReadOnlyFile
        : DatabaseCondition.Other;

#if CAPTURE
    internal bool CanStart { get; set; } = true;
#endif

    private LibraryBrowser Library => _owner.Library;
    private Geolocation Geolocation => _owner.Geolocation;
    private BackgroundWork Work => _owner.Work;

    // Whether a step that began with `subtitles` attached may go on after a
    // wait. A step that began with no worker attached passes null.
    private bool MayContinue(SubtitleAcquisition? subtitles) =>
        !_owner.IsClosing && !IsClosed && !_resetting && ReferenceEquals(subtitles, Subtitles);

    // Whether subtitle work can run: the engine is connected and the Library
    // source is ready.
    private bool IsReady => _source is { IsReady: true } && _owner.IsConnected;

    // Recovery clears the message bar, so its success is not reported.
    private BackgroundWork.Operation BeginRecovery()
    {
        var operation = Work.Begin(
            new(
                new WorkDescription.Maintenance(MaintenanceWork.Recovery),
                new WorkProgress.Unknown(),
                new WorkExecution.Finishing()
            )
        );
        operation.ReportsSuccess = false;
        return operation;
    }

    internal void Report(Exception error)
    {
        if (IsClosed)
            return;
        _failure = error;
        Raise();
    }

    private void Raise()
    {
        if (!IsClosed)
            Changed?.Invoke(this, EventArgs.Empty);
    }

    // Feature events arrive on worker threads. The UI thread drops one whose
    // instance a reset or close has replaced meanwhile.
    private void Post<T>(T instance, Func<T?> current, Action action)
        where T : class =>
        _dispatcher.TryEnqueue(() =>
        {
            if (ReferenceEquals(current(), instance))
                action();
        });

    internal void Observe(JsonElement snapshot)
    {
        if (_owner.IsClosing || IsClosed || _resetting)
            return;
#if CAPTURE
        if (!CanStart)
            return;
#endif
        if (_source is not null || _owner.DataDirectory is not { } directory)
            return;
        _database ??= new Database(directory);
        // Every feature queries the database as it starts, so they start
        // only after it opened: a file they cannot use then fails once,
        // and it is opened again only by Retry or Delete.
        _opening ??= Open(_database);
        if (_opening is not { IsCompletedSuccessfully: true, Result: true })
            return;
        var policy = _policy ??= new RequestPolicy(_database);
        // Automatic lookups wait, so starting the window does not compete
        // with them for the network.
        var settled = _settled ??= Task.Delay(TimeSpan.FromSeconds(30));
        var imdb = new ImdbDataset(_http, directory, policy);
        var store = new Store(_database, imdb);
        // The list is the order Settings shows the providers in.
        var videos = new VideoLookup(
            store,
            settled,
            (ProviderOption[])[
                TmdbProvider.Option,
                WikidataProvider.Option,
                OmdbProvider.Option,
                MdbListProvider.Option,
                ImdbProvider.Option(imdb),
            ],
            policy,
            _http
        )
        {
            Work = Work,
        };
        Library.Attach(store, videos, new FileFacts(_database, Work));
        Geolocation.Attach(directory, policy);
        var subtitles = new SubtitleAcquisition(_database, _http, policy)
        {
            Work = Work,
            LogDirectory = App.LogDirectory,
        };
        Subtitles = subtitles;
        subtitles.SetDisplayed(Library.Displayed);
        subtitles.Changed += (_, _) => Post(subtitles, () => Subtitles, Raise);
        subtitles.LanguagesChanged += (_, _) =>
            Post(subtitles, () => Subtitles, Library.StoredChanged);
        subtitles.FileFailed += (_, failure) =>
            Post(subtitles, () => Subtitles, () => _owner.Notifications.ShowSubtitleFailure(failure));
        Raise();
        _subtitlesStarting = subtitles.Initialize(_owner.Text.Language);
        if (_routePending && _route is { } route)
            _ = ApplyRoute(route, includeDataset: false);
        var source = new LibrarySource(_client, new FileSources(_database));
        _source = source;
        source.Changed += (_, _) =>
        {
            lock (_gate)
            {
                if (!ReferenceEquals(_source, source))
                    return;
                if (!source.IsReady)
                    Disconnect();
            }
            Post(source, () => _source, () => _ = RefreshSource());
        };
        source.Failed += (_, error) =>
            Post(
                source,
                () => _source,
                () =>
                {
                    Report(error);
                    if (error is SqliteException or DatabaseVersionException)
                        Library.Report(error);
                }
            );
        source.Published += (_, _) =>
            Post(
                source,
                () => _source,
                () =>
                {
                    Library.StoredChanged();
                    _ = RefreshSource();
                }
            );
        source.Observe(snapshot);
        var disk = new DiskSource(new FileSources(_database), Work);
        _disk = disk;
        disk.SetShown(_libraryShown);
        disk.SetActive(_active);
        disk.Changed += (_, _) => Post(disk, () => _disk, () => DiskChanged?.Invoke(this, EventArgs.Empty));
        disk.Published += (_, _) =>
            Post(
                disk,
                () => _disk,
                () =>
                {
                    Library.StoredChanged();
                    _ = RefreshSource();
                }
            );
        disk.TorrentFilesGone += (_, torrents) => _ = source.Look(torrents);
        _ = Start(disk);
    }

    private async Task Start(DiskSource disk)
    {
        try
        {
            await disk.Start();
            // The installer's choices change Library's and subtitles' saved
            // settings, so they wait until both have read them. A start that
            // failed reports itself, and the choices it can still take apply.
            await Task.WhenAll(Library.Started, _subtitlesStarting ?? Task.CompletedTask)
                .ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
            await SetupChoices.Apply(_owner);
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (ReferenceEquals(disk, _disk))
        {
            Report(error);
        }
    }

    // Disk discovery asks gozler when Library is shown, and when the window
    // becomes active while it is.
    internal void SetLibraryShown(bool shown)
    {
        _libraryShown = shown;
        _disk?.SetShown(shown);
    }

    internal void SetActive(bool active)
    {
        _active = active;
        _disk?.SetActive(active);
    }

    private async Task<bool> Open(Database database)
    {
        try
        {
            await database.Run(_ => true);
        }
        catch (Exception error)
        {
            if (ReferenceEquals(database, _database))
                Report(error);
            return false;
        }
        if (ReferenceEquals(database, _database))
            _owner.RequestSnapshot();
        return true;
    }

    // Applies the saved proxy or adapter to every feature request.
    internal async Task ConfigureRoute()
    {
        if (IsClosed)
            return;
        var settings = _owner.Settings;
        var route = settings.Proxy.RouteSettings(settings.Adapter.ConfirmedText ?? string.Empty);
        if (_route == route)
            return;
        // The first snapshot confirms HTTP without clearing holds saved across restarts.
        _routePending = _route is not null;
        _route = route;
        // The new route ends a running data download, which the person did
        // not ask for, so it is stopped as an interruption first.
        _ = Library.Download?.Interrupt();
        _ = Geolocation.Download.Interrupt();
        _http.Configure(route);
        if (_routePending && Subtitles is not null)
            await ApplyRoute(route, includeDataset: true);
    }

    // The database can open or recover later. Only a new route interrupts downloads.
    private async Task ApplyRoute(HttpRoute route, bool includeDataset)
    {
        await _access.WaitAsync();
        var applied = false;
        try
        {
            if (IsClosed || !_routePending || !ReferenceEquals(_route, route))
                return;
            if (_database is not { } database || Subtitles is not { } subtitles)
                return;
            await Library.SuspendProtection(() => subtitles.Suspend(Apply), includeDataset);

            async Task Apply()
            {
                applied = await database
                    .Run(connection =>
                    {
                        RequestPolicy.ClearBackoff(connection);
                        subtitles.ChangeRoute(connection);
                        return true;
                    })
                    .ConfigureAwait(false);
            }
        }
        catch (Exception error)
        {
            if (ReferenceEquals(_route, route))
                Report(error);
        }
        finally
        {
            // Refreshing the views can fail after the transaction committed.
            // Repeating it would erase holds earned on the new route.
            if (applied && ReferenceEquals(_route, route))
                _routePending = false;
            _access.Release();
        }
    }

    private async Task RefreshSource()
    {
        _pending = true;
        if (_refreshing)
            return;
        _refreshing = true;
        try
        {
            while (_pending)
            {
                _pending = false;
                await Refresh();
            }
        }
        finally
        {
            _refreshing = false;
        }
    }

    // Brings the features up to date with the connection, the torrent files
    // and the interface language.
    internal async Task Refresh(bool wait = false)
    {
        // Observe attaches the worker and the Library source together, and
        // Detach removes both, so the worker identifies the source too.
        var subtitles = Subtitles;
        Task reconciling = Task.CompletedTask;
        await _access.WaitAsync();
        try
        {
            Task observing;
            lock (_gate)
            {
                if (!MayContinue(subtitles))
                {
                    return;
                }
                var readiness =
                    !_owner.IsConnected || _source is not { IsCurrent: true }
                        ? LibraryReadiness.Offline
                    : _source.IsReady ? LibraryReadiness.Ready
                    : LibraryReadiness.Current;
                _disk?.SetReady(readiness != LibraryReadiness.Offline);
                observing = Library.Observe(readiness);
            }
            await observing;
            Raise();
            if (subtitles is null)
            {
                return;
            }
            lock (_gate)
            {
                if (!MayContinue(subtitles) || !IsReady)
                {
                    return;
                }
            }
            if (_subtitlesStarting is { } initializing)
                await initializing;
            lock (_gate)
            {
                if (!MayContinue(subtitles) || !IsReady)
                {
                    return;
                }
                subtitles.SetConnected(true);
            }
            await subtitles.SetLanguage(_owner.Text.Language);
            reconciling = Reconcile(subtitles);
        }
        catch (Exception error)
        {
            lock (_gate)
                Subtitles?.SetConnected(false);
            Report(error);
        }
        finally
        {
            _access.Release();
        }
        if (wait)
            await reconciling;
    }

    private async Task Reconcile(SubtitleAcquisition subtitles)
    {
        var failure = _failure;
        try
        {
            await subtitles.Reconcile();
            lock (_gate)
            {
                if (!MayContinue(subtitles) || !IsReady)
                {
                    return;
                }
                if (!_routePending && ReferenceEquals(_failure, failure))
                    _failure = null;
            }
            Raise();
        }
        catch (OperationCanceledException) when (subtitles.IsDisposed)
        {
            System.Diagnostics.Debug.WriteLine(
                "Subtitle reconciliation cancelled: worker is stopping."
            );
        }
        catch (Exception error)
        {
            lock (_gate)
            {
                if (!MayContinue(subtitles))
                {
                    return;
                }
                subtitles.SetConnected(false);
            }
            Report(error);
        }
    }

    // The message bar's Retry.
    internal async Task Retry()
    {
        var database = _database;
        if (IsClosed || _resetting)
            return;
        try
        {
            if (_database?.RequiresReopen == true)
            {
                await Reset(false);
                return;
            }
            if (_opening is { IsCompleted: true, Result: false })
                _opening = null;
            using var operation = BeginRecovery();
            if (_routePending && _route is { } route && Subtitles is not null)
            {
                await ApplyRoute(route, includeDataset: false);
                if (IsClosed || _routePending || !ReferenceEquals(database, _database))
                    return;
            }
            if (Library.HasFailure)
                await Library.Recover();
            else
                _owner.RequestSnapshot();
            await RetrySubtitles();
            operation.Outcome = Library.HasFailure ? WorkOutcome.Failed : WorkOutcome.Completed;
        }
        catch (Exception error)
        {
            if (ReferenceEquals(database, _database))
                Report(error);
        }
    }

    // The message bar's Repair: the database file is read-only.
    internal async Task Repair()
    {
        if (_database is not { } database)
            return;
        try
        {
            database.ClearReadOnly();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Report(error);
            return;
        }
        await Retry();
    }

    // Deletes a database that an earlier or later version created.
    internal async Task Delete()
    {
        if (IsClosed || _database?.IsIncompatible != true)
            return;
        await Reset(true);
    }

    private async Task Reset(bool delete)
    {
        var database = _database;
        await _access.WaitAsync();
        try
        {
            if (
                IsClosed
                || database is null
                || !ReferenceEquals(database, _database)
                || delete && !database.IsIncompatible
            )
                return;
            _resetting = true;
            using var operation = BeginRecovery();
            Disconnect();
            await Detach();
            if (delete)
                await database.DeleteIncompatible();
            await database.DisposeAsync();
            _database = null;
            _opening = null;
            _policy = null;
            _failure = null;
            Raise();
            operation.Outcome = WorkOutcome.Completed;
        }
        catch (Exception error)
        {
            Report(error);
        }
        finally
        {
            _resetting = false;
            _access.Release();
        }
        if (!IsClosed)
            _owner.RequestSnapshot();
    }

    internal Task<Statistics?> ReadStatistics() => Read(database => database.ReadStatistics());

    internal Task<long?> ReadDatabaseSize() =>
        Read<long?>(async database => await database.ReadSize());

    // A read of a database that was replaced meanwhile returns nothing.
    private async Task<T?> Read<T>(Func<Database, Task<T>> read)
    {
        if (IsClosed || !Library.IsAvailable || _database is not { } database)
            return default;
        try
        {
            var result = await read(database);
            return ReferenceEquals(database, _database) ? result : default;
        }
        catch (OperationCanceledException)
        {
            System.Diagnostics.Debug.WriteLine("Database summary read cancelled.");
        }
        catch (Exception error)
        {
            if (ReferenceEquals(database, _database))
                Report(error);
        }
        return default;
    }

    internal async Task SaveLookupLimit(int limit)
    {
        await _access.WaitAsync();
        try
        {
            // The Settings field keeps its input when nothing was saved.
            if (IsClosed || _policy is not { } policy)
                throw new IOException(_owner.Text.Get("notifications", "library_unavailable"));
            await policy.SaveLimit(limit, CancellationToken.None);
            Raise();
            Subtitles?.RefreshLookupLimit();
        }
        finally
        {
            _access.Release();
        }
    }

    /// <summary>
    /// Resets request protection for <paramref name="providerId"/>, or for
    /// every provider and supplier when it is null.
    /// </summary>
    internal async Task ResetProtection(string? providerId)
    {
        await _access.WaitAsync();
        try
        {
            if (IsClosed || _database is not { } database || Subtitles is not { } subtitles)
                return;
            using var operation = Work.Begin(
                new(
                    new WorkDescription.Maintenance(MaintenanceWork.ResetProtection),
                    new WorkProgress.Unknown(),
                    new WorkExecution.Finishing()
                )
            );
            // The reset leaves the dataset downloads' protection alone, so a
            // running download goes on.
            await Library.SuspendProtection(
                () =>
                    subtitles.Suspend(() =>
                        database.Run(connection =>
                        {
                            Store.ResetProtection(connection, providerId);
                            subtitles.ResetProtection(connection, providerId);
                            RequestPolicy.Reset(connection, providerId);
                            return true;
                        })
                    ),
                includeDataset: false
            );
            operation.Outcome = WorkOutcome.Completed;
        }
        finally
        {
            _access.Release();
        }
    }

    internal Task RetrySubtitles() => RefreshSubtitles(retry: true);

    // Check and account saves can recover failed startup. Neither asks to
    // retry file saves, and an account save already requests reconciliation.
    internal Task EnsureSubtitles() => RefreshSubtitles(retry: false);

    private async Task RefreshSubtitles(bool retry)
    {
        if (IsClosed || _resetting || Subtitles is not { } subtitles)
            return;
        if (retry)
            subtitles.ResetSaveWarnings();
        else if (_subtitlesStarting is { IsCompletedSuccessfully: true } && _failure is null)
            return;
        if (_subtitlesStarting is { IsFaulted: true })
            _subtitlesStarting = subtitles.Initialize(_owner.Text.Language);
        if (_subtitlesStarting is { } starting)
            await starting;
        if (ReferenceEquals(subtitles, Subtitles))
            await Refresh(wait: retry);
    }

    internal void Disconnect()
    {
        lock (_gate)
        {
            Library.Disconnect();
            Subtitles?.SetConnected(false);
            _disk?.SetReady(false);
        }
    }

    // Ends every feature, detaches the Library browser and geolocation, and
    // then closes the database.
    internal async Task Close()
    {
        lock (_gate)
        {
            IsClosed = true;
            Disconnect();
        }
        await _access.WaitAsync();
        try
        {
            await Detach();
            if (_database is not null)
                await _database.DisposeAsync();
        }
        finally
        {
            _access.Release();
        }
    }

    // Runs after Close, so no feature writes its settings back. An
    // incompatible database holds no settings that apply.
    internal async Task ResetSettings()
    {
        if (_owner.DataDirectory is not { } directory)
            return;
        await using var database = new Database(directory);
        try
        {
            // Discovery's option is a setting, and switching it off withdraws
            // the files it found.
            await new FileSources(database).DisableDiscovery(CancellationToken.None);
            await database.ResetSettings();
        }
        catch (DatabaseVersionException) { }
    }

    private async Task Detach()
    {
        LibrarySource? source;
        DiskSource? disk;
        SubtitleAcquisition? subtitles;
        Task? starting;
        lock (_gate)
        {
            source = _source;
            disk = _disk;
            subtitles = Subtitles;
            starting = _subtitlesStarting;
            _source = null;
            _disk = null;
            Subtitles = null;
            _subtitlesStarting = null;
        }
        Raise();
        DiskChanged?.Invoke(this, EventArgs.Empty);
        var libraryClosing = Library.Detach();
        await Geolocation.Detach();
        if (source is not null)
            await source.DisposeAsync();
        if (disk is not null)
            await disk.DisposeAsync();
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
        await libraryClosing;
        if (subtitles is not null)
            await subtitles.DisposeAsync();
    }
}

/// <summary>Why the Library database features are unavailable.</summary>
/// <param name="SubtitlesOnly">Whether Library still works and only subtitles failed.</param>
internal sealed record FeatureFailure(
    Exception Cause,
    bool SubtitlesOnly,
    DatabaseCondition Database
);
