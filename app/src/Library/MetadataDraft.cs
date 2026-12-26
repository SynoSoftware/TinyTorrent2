using System.ComponentModel;
using System.Globalization;
using Syno.TinyTorrent.Controls;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Network;

namespace Syno.TinyTorrent.Library;

// The Fetch metadata dialog's search for one video, and the match that the
// person chooses from its results.
internal sealed class MetadataDraft : IDraft
{
    private readonly Browser _library;
    private readonly Entry _entry;
    private RequestBlock? _block;
    private RequestBlock? _detailBlock;
    private CancellationTokenSource? _request;
    private CancellationTokenSource? _protection;
    private Exception? _failure;
    private VideoChoice? _choice;

    internal MetadataDraft(Browser library, Entry entry, ProviderOption source)
    {
        _library = library;
        _entry = entry;
        Sources = library.OnlineProviders;
        Source = source;
        Query = FileName.Interpret(entry.Name).Title;
        YearInput = entry.Year?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    internal Strings Text => _library.Text;
    internal IReadOnlyList<ProviderOption> Sources { get; }

    // Applies to this dialog only, and starts at the one the person chose.
    internal ProviderOption? Source { get; private set; }
    internal string Query { get; private set; }
    internal string YearInput { get; private set; }
    private int? Year =>
        int.TryParse(YearInput, NumberStyles.None, CultureInfo.InvariantCulture, out var year)
        && year is >= 1000 and <= 9999
            ? year
            : null;

    // An empty year is valid and searches every year.
    private bool IsYearInvalid => YearInput.Length > 0 && Year is null;
    private bool CanSearch => !string.IsNullOrWhiteSpace(Query) && !IsYearInvalid;

    // Null until a search has answered.
    internal IReadOnlyList<VideoChoice>? Choices { get; private set; }
    internal VideoChoice? Choice
    {
        get => _choice;
        set
        {
            _choice = value;
            _detailBlock = null;
            // A failed save is about the match chosen then. A list that empties
            // reports no choice, and its failure stays.
            if (value is not null && _failure is not null)
            {
                _failure = null;
                Raise();
                return;
            }
            Raise(nameof(CanSubmit));
        }
    }
    public bool IsPending { get; private set; }
    public bool HasDraft => _choice is not null;
    public bool CanSubmit =>
        !IsPending && HasDraft && (_detailBlock is null || _detailBlock.CanForce);
    private bool RequiresForce => _detailBlock?.CanForce == true;

    // Only the person's own Force passes search protection, so closing the
    // window drops a choice that needs it.
    public ClosePolicy ClosePolicy =>
        RequiresForce ? new ClosePolicy.Discard() : new ClosePolicy.Save();
    public DialogLabels Labels =>
        new(
            Text.Get("library", "fetch_metadata"),
            Segoe.Film,
            _detailBlock is { CanForce: true } block
                ? new DialogButton(
                    Text.Get("request_protection", "force_button"),
                    Segoe.Check,
                    Text.Protection(block)
                )
                : DialogButton.Save(Text, Text.Get("library", "save_metadata_tip"))
        )
        {
            Subject = _entry.Name,
        };

    internal bool IsWorking => _request is not null;

    // Off while an edited query's search protection is read, because the
    // answer decides whether the button fetches or forces.
    internal bool CanFetch =>
        !IsWorking
        && _protection is null
        && Source is not null
        && CanSearch
        && (_block is null || _block.CanForce);
    internal string FetchText =>
        _block?.CanForce == true
            ? Text.Get("request_protection", "force_button")
            : Text.Get("library", "fetch");
    internal string FetchTip =>
        _block is null
            ? Text.Format("library", "fetch_metadata_tip", Source?.Name ?? string.Empty)
            : Text.Protection(_block);
    internal string YearError =>
        IsYearInvalid ? Text.Get("library", "invalid_year") : string.Empty;

    // The search found nothing for the year, so its matches are by title only.
    private bool IsBroadened { get; set; }
    private string BroadenedTip =>
        Year is { } year
            ? Text.Format("library", "title_only_tip", $"{Query} ({year})")
            : string.Empty;

    // Only a route failure has a fix in Settings; other failures need another
    // source or a later try.
    private ChoiceView.Note? Failure =>
        _failure switch
        {
            null => null,
            RequestBlockedException blocked => ChoiceView.Held(Text, blocked.Block),
            RouteException route => ChoiceView.Failed(_library.Error(route)) with
            {
                Fix = new DialogButton(
                    Text.Get("commands", "settings"),
                    Segoe.Settings,
                    Text.Get("notifications", "settings_tip")
                ),
            },
            var failure => ChoiceView.Failed(_library.Error(failure)),
        };
    internal ChoiceView View
    {
        get
        {
            if (IsWorking && !IsPending)
            {
                return new ChoiceView.Note(string.Empty)
                {
                    Detail = Text.Format(
                        "library",
                        "searching_metadata",
                        Source?.Name ?? string.Empty
                    ),
                };
            }
            if (Choices is { Count: > 0 } choices)
            {
                var matches = Text.FormatCount("library", "match", choices.Count);
                return new ChoiceView.Results(
                    choices,
                    Text.Get("library", IsPending ? "saving_metadata" : "choose_match")
                )
                {
                    Summary = IsBroadened
                        ? Text.Format("library", "title_only_matches", matches)
                        : matches,
                    SummaryGlyph = IsBroadened ? Segoe.Search : string.Empty,
                    SummaryTip = IsBroadened ? BroadenedTip : null,
                    Refusal = Failure,
                };
            }
            if (Failure is { } failure)
            {
                return failure;
            }
            return Choices is null
                ? new ChoiceView.Note(string.Empty)
                {
                    Detail = Text.Get("library", "matches_hint"),
                }
                : new ChoiceView.Note(Text.Get("library", "no_metadata_found"))
                {
                    Detail = Text.Get("library", "no_metadata_hint"),
                };
        }
    }

    internal Task Choose(ProviderOption? source)
    {
        Source = source;
        return Find();
    }

    // The query's results no longer apply. The status and the error stay until
    // the new query's protection is read, so typing does not make them flicker.
    internal async Task Edit(string query, string year)
    {
        if (Query == query && YearInput == year)
            return;
        Query = query;
        YearInput = year;
        Stop();
        _block = null;
        _failure = null;
        IsBroadened = false;
        if (!CanSearch)
        {
            Clear();
            Raise();
            return;
        }
        using var protection = new CancellationTokenSource();
        _protection = protection;
        Clear();
        Raise(nameof(Choices));
        try
        {
            await ReadProtection(protection.Token);
        }
        finally
        {
            if (ReferenceEquals(_protection, protection))
            {
                _protection = null;
                Raise(nameof(CanFetch));
            }
        }
    }

    private async Task ReadProtection(CancellationToken cancellation, bool automatic = false)
    {
        if (Source is not { } source || !CanSearch)
            return;
        RequestBlock? block;
        try
        {
            block = await _library.Protection(
                Query,
                _entry.Name,
                source,
                cancellation,
                Year,
                automatic
            );
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            System.Diagnostics.Debug.WriteLine(
                $"Metadata search protection read cancelled ({source.ProviderId})."
            );
            return;
        }
        catch (Exception error)
        {
            if (!cancellation.IsCancellationRequested)
                Report(error);
            return;
        }
        if (cancellation.IsCancellationRequested)
            return;
        _block = block;
        if (_failure is RequestBlockedException || block is not null && Choices is null)
            _failure = block is null ? null : new RequestBlockedException(block);
        Raise();
    }

    internal async Task Find(bool user = false)
    {
        if (Source is not { } source || !CanSearch)
            return;
        var scope =
            user && _block?.CanForce == true ? FetchScope.Missing
            : user && _entry.HasMetadata ? FetchScope.All
            : FetchScope.New;
        Stop();
        using var request = new CancellationTokenSource();
        _failure = null;
        IsBroadened = false;
        Clear();
        Track(request);
        try
        {
            if (!user)
                await ReadProtection(request.Token, automatic: true);
            request.Token.ThrowIfCancellationRequested();
            var answer = await _library.FindVideo(
                Query,
                _entry.Name,
                source,
                request.Token,
                scope,
                Year,
                automatic: !user
            );
            if (!request.IsCancellationRequested)
            {
                _failure = null;
                IsBroadened = answer.Broadened;
                Choices = answer.Choices;
                Raise(nameof(Choices));
            }
        }
        catch (OperationCanceledException)
        {
            System.Diagnostics.Debug.WriteLine($"Metadata search cancelled ({source.ProviderId}).");
        }
        catch (Exception error)
        {
            if (!request.IsCancellationRequested)
                Report(error);
        }
        finally
        {
            if (ReferenceEquals(_request, request))
            {
                if (!request.IsCancellationRequested)
                    await ReadProtection(request.Token);
                if (ReferenceEquals(_request, request))
                    Track(null);
            }
        }
    }

    public async Task<bool> Submit()
    {
        if (_choice is not { } choice || Source is not { } source || IsPending)
            return false;
        Stop();
        using var request = new CancellationTokenSource();
        IsPending = true;
        _failure = null;
        Track(request);
        try
        {
            await _library.SaveMetadata(
                _entry,
                choice,
                source,
                request.Token,
                RequiresForce ? FetchScope.Missing : FetchScope.New
            );
            return true;
        }
        catch (OperationCanceledException)
        {
            System.Diagnostics.Debug.WriteLine($"Metadata save cancelled ({source.ProviderId}).");
            return false;
        }
        catch (Exception error)
        {
            if (!request.IsCancellationRequested)
            {
                _detailBlock = (error as RequestBlockedException)?.Block;
                Report(error);
            }
            return false;
        }
        finally
        {
            IsPending = false;
            if (ReferenceEquals(_request, request))
                _request = null;
            Raise();
        }
    }

    public void Stop()
    {
        _request?.Cancel();
        _protection?.Cancel();
    }

    // Fetching again creates a new draft, so a closed one holds nothing to drop.
    public Task Discard() => Task.CompletedTask;

    private void Clear()
    {
        Choices = null;
        _choice = null;
        _detailBlock = null;
    }

    private void Report(Exception error)
    {
        _failure = error;
        Raise();
    }

    private void Track(CancellationTokenSource? request)
    {
        _request = request;
        Raise();
    }

    // Naming no property says that any of them may have changed.
    private void Raise(string property = "") => PropertyChanged?.Invoke(this, new(property));
}
