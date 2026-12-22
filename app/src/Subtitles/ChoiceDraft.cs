using System.ComponentModel;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Network;

namespace Syno.TinyTorrent.Subtitles;

// The supplier's subtitles for one video, and the one that the person chooses
// when automatic matching found none for the exact release.
internal sealed class ChoiceDraft : IDraft
{
    private readonly Acquisition _model;
    private readonly long _entryId;
    private string? _language;
    private SubtitleCandidate? _choice;
    private RetryCommand? _command;
    private RequestBlock? _block;
    private CancellationTokenSource? _request;
    private Exception? _failure;

    internal ChoiceDraft(Strings text, Acquisition model, long entryId)
    {
        Text = text;
        _model = model;
        _entryId = entryId;
        Languages = model
            .EffectiveLanguages.Where(language => model.Supplier?.Supports(language) == true)
            .ToArray();
        _language = Languages.FirstOrDefault();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    internal Strings Text { get; }
    internal string[] Languages { get; }

    // Null until a search has answered.
    internal IReadOnlyList<SubtitleCandidate>? Candidates { get; private set; }
    internal SubtitleCandidate? Choice
    {
        get => _choice;
        set
        {
            _choice = value;
            PropertyChanged?.Invoke(this, new(nameof(CanSubmit)));
        }
    }
    public bool IsPending { get; private set; }
    private bool IsSearching => _request is not null && !IsPending;
    internal bool IsBusy => IsSearching || IsPending;
    internal bool HasResults => !IsSearching && !TargetChanged && Candidates is { Count: > 0 };
    private bool IsEmpty => !IsBusy && _failure is null && Candidates is { Count: 0 };
    private bool TargetChanged => _failure is SubtitleException { Reason: SubtitleFailure.Changed };
    public bool CanSubmit => !IsPending && !IsSearching && HasDraft;
    public bool HasDraft => !TargetChanged && _choice is not null;
    internal bool CanChooseLanguage => !IsPending && !TargetChanged;
    internal bool CanChoose => !IsBusy && !TargetChanged;
    private bool CanSearch =>
        !IsBusy
        && !TargetChanged
        && _language is not null
        && (_block is null || _block.CanForce);
    public ClosePolicy ClosePolicy => new ClosePolicy.Save();
    public DialogLabels Labels =>
        new(
            Text.Get("subtitles", "choose"),
            Segoe.Captions,
            HasResults
                ? new DialogButton(
                    Text.Get("subtitles", "download_choice"),
                    Segoe.Download,
                    Text.Get("subtitles", "choose_tip")
                )
                : null
        )
        {
            Secondary = CanSearch
                ? new DialogButton(
                    Text.Get("subtitles", "search_again"),
                    Segoe.Search,
                    _block is null
                        ? Text.Get("subtitles", "search_again_hint")
                        : Text.Protection(_block)
                )
                : null,
            Close = IsSearching ? DialogButton.Cancel(Text) : DialogButton.Close(Text),
        };
    internal string Status =>
        IsPending ? Text.Get("subtitles", "downloading_choice")
        : IsSearching ? Text.Get("subtitles", "searching")
        : IsEmpty ? Text.Get("subtitles", "no_candidates")
        : HasResults ? Text.Get("subtitles", "select_candidate")
        : string.Empty;
    internal string Description =>
        !IsBusy && _failure is null && _block is { CanForce: false } ? Text.Protection(_block)
        : IsEmpty
            ? Text.Get(
                "subtitles",
                Languages.Length > 1 ? "no_candidates_languages" : "no_candidates_hint"
            )
        : string.Empty;
    internal string Message => _failure is null ? string.Empty : Text.Error(_failure);

    internal Task Choose(string language)
    {
        _language = language;
        return Find();
    }

    internal async Task Find(bool user = false)
    {
        if (IsPending)
            return;
        if (_language is not { } language)
        {
            _failure = new SubtitleException(SubtitleFailure.Unconfigured);
            Raise();
            return;
        }
        var command =
            user && _block?.CanForce == true
                ? new RetryCommand(DateTimeOffset.UtcNow.UtcTicks)
                : null;
        _command = command;
        Stop();
        using var request = new CancellationTokenSource();
        _request = request;
        Candidates = null;
        _choice = null;
        _failure = null;
        _block = null;
        Raise();
        try
        {
            if (!user)
            {
                var block = await _model.Protection(_entryId, language, request.Token);
                request.Token.ThrowIfCancellationRequested();
                _block = block;
            }
            var candidates = await _model.Candidates(_entryId, language, request.Token, command);
            if (!request.IsCancellationRequested)
                Candidates = candidates;
        }
        catch (Exception error)
        {
            if (!request.IsCancellationRequested)
                _failure = Explain(error);
        }
        finally
        {
            if (ReferenceEquals(_request, request))
            {
                if (!request.IsCancellationRequested)
                {
                    try
                    {
                        var block = await _model.Protection(_entryId, language, request.Token);
                        if (!request.IsCancellationRequested)
                            _block = block;
                    }
                    catch (Exception error)
                    {
                        if (!request.IsCancellationRequested)
                            _failure = Explain(error);
                    }
                }
                if (ReferenceEquals(_request, request))
                {
                    _request = null;
                    Raise();
                }
            }
        }
    }

    public async Task<bool> Submit()
    {
        if (!CanSubmit || _choice is not { } candidate)
            return false;
        Stop();
        using var request = new CancellationTokenSource();
        _request = request;
        IsPending = true;
        _failure = null;
        Raise();
        var command = _command;
        _command = null;
        try
        {
            await _model.Choose(_entryId, candidate, request.Token, command);
            return true;
        }
        catch (Exception error)
        {
            if (!request.IsCancellationRequested)
            {
                if (error is RequestBlockedException { Block.Kind: not RequestBlockKind.Unusable })
                    _command = command;
                _failure = Explain(error);
                _block = (error as RequestBlockedException)?.Block ?? _block;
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

    public void Stop() => _request?.Cancel();

    // Choosing again creates a new draft, so a closed one holds nothing to drop.
    public Task Discard() => Task.CompletedTask;

    // Naming no property says that any of them may have changed.
    private void Raise() => PropertyChanged?.Invoke(this, new(string.Empty));

    // A cancellation the dialog did not start means a settings change or the
    // video leaving its torrent stopped the request.
    private static Exception Explain(Exception error) =>
        error is OperationCanceledException
            ? new SubtitleException(SubtitleFailure.Changed)
            : error;
}
