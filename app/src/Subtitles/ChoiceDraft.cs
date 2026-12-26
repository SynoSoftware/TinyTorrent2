using System.ComponentModel;
using Syno.TinyTorrent.Controls;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Network;

namespace Syno.TinyTorrent.Subtitles;

// The supplier's subtitles for one video, and the one that the person chooses
// when automatic matching found none for the exact release.
internal sealed class ChoiceDraft : IDraft
{
    private readonly Acquisition _model;
    private readonly long _entryId;
    private readonly string _name;
    private string? _language;
    private SubtitleCandidate? _choice;
    private RetryCommand? _command;
    private RequestBlock? _block;
    private CancellationTokenSource? _request;
    private Exception? _failure;

    /// <param name="name">The video's file name, which the person compares with the releases.</param>
    internal ChoiceDraft(Strings text, Acquisition model, long entryId, string name)
    {
        Text = text;
        _model = model;
        _entryId = entryId;
        _name = name;
        Languages = model
            .EffectiveLanguages.Where(language => model.Supplier?.Supports(language) == true)
            .ToArray();
        _language = Languages.FirstOrDefault();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    internal Strings Text { get; }
    internal string[] Languages { get; }

    // Null until a search has answered.
    private IReadOnlyList<SubtitleCandidate>? Candidates { get; set; }
    internal SubtitleCandidate? Choice
    {
        get => _choice;
        set
        {
            _choice = value;
            // A failed download is about the subtitle chosen then. A list that
            // empties reports no choice, and its failure stays.
            if (value is not null && _failure is not null)
            {
                _failure = null;
                Raise();
                return;
            }
            PropertyChanged?.Invoke(this, new(nameof(CanSubmit)));
        }
    }
    public bool IsPending { get; private set; }
    private bool IsSearching => _request is not null && !IsPending;
    internal bool IsBusy => IsSearching || IsPending;
    private bool TargetChanged =>
        _failure is SubtitleException { Reason: SubtitleFailure.Changed }
            or SubtitleSettingsChangedException;
    public bool CanSubmit => !IsPending && !IsSearching && HasDraft;
    public bool HasDraft => !TargetChanged && _choice is not null;
    internal bool CanChooseLanguage => !IsPending && !TargetChanged;
    internal bool CanSearch =>
        !IsBusy
        && !TargetChanged
        && _language is not null
        && (_block is null || _block.CanForce);
    public ClosePolicy ClosePolicy => new ClosePolicy.Save();
    public DialogLabels Labels =>
        new(
            Text.Get("subtitles", "choose"),
            Segoe.Captions,
            new DialogButton(
                Text.Get("subtitles", "download_choice"),
                Segoe.Download,
                Text.Get("subtitles", "choose_tip")
            )
        )
        {
            Subject = _name,
        };
    internal string SearchTip =>
        _block is null ? Text.Get("subtitles", "search_hint") : Text.Protection(_block);

    // A hold that the person cannot pass, which ends by itself or in Settings.
    private RequestBlock? Hold => _block is { CanForce: false } block ? block : null;
    private ChoiceView.Note? Failure =>
        _failure switch
        {
            null => null,
            RequestBlockedException blocked => ChoiceView.Held(Text, blocked.Block),
            var failure => ChoiceView.Failed(Text.Error(failure)),
        };
    internal ChoiceView View
    {
        get
        {
            if (IsSearching)
            {
                return new ChoiceView.Note(string.Empty)
                {
                    Detail = Text.Get("subtitles", "searching"),
                };
            }
            if (!TargetChanged && Candidates is { Count: > 0 } candidates)
            {
                return new ChoiceView.Results(
                    candidates,
                    Text.Get("subtitles", IsPending ? "downloading_choice" : "select_candidate")
                )
                {
                    Summary = Hold switch
                    {
                        null => string.Empty,
                        { RetryAt: null } hold => Text.Protection(hold.Kind),
                        var hold => Text.Retry(hold),
                    },
                    SummaryGlyph = Segoe.Clock,
                    SummaryTip = Hold?.RetryAt is null ? null : SearchTip,
                    Refusal = Failure,
                };
            }
            if (Failure is { } failure)
            {
                return failure;
            }
            if (Candidates is { Count: 0 })
            {
                return new ChoiceView.Note(Text.Get("subtitles", "no_candidates"))
                {
                    Detail =
                        Hold is null
                            ? Text.Get(
                                "subtitles",
                                Languages.Length > 1
                                    ? "no_candidates_languages"
                                    : "no_candidates_hint"
                            )
                            : SearchTip,
                };
            }
            return Hold is { } block
                ? ChoiceView.Held(Text, block)
                : new ChoiceView.Note(string.Empty);
        }
    }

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
                if (!request.IsCancellationRequested && !TargetChanged)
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

    // A settings change has its own failure. A cancellation the dialog did
    // not start can still mean the video left its torrent.
    private static Exception Explain(Exception error) =>
        error is OperationCanceledException
            ? new SubtitleException(SubtitleFailure.Changed)
            : error;
}
