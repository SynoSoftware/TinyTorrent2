using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows.Input;
using Microsoft.UI.Xaml.Controls;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Engine;

namespace Syno.TinyTorrent.Shell;

// The window's toast stack: what each toast says, how long it stays and what
// closing it means. MainWindow says when time on screen passes and when the
// stack shows.
public sealed class Notifications
{
    // Fluent 2 toasts: at most four timed toasts show. A finished download
    // stays visible in the list after its toast goes.
    private const int MaxTimed = 4;

    private readonly MainViewModel _owner;
    private readonly Strings _text;

    internal Notifications(MainViewModel owner, Strings text)
    {
        _owner = owner;
        _text = text;
    }

    // Oldest first, so the newest toast sits nearest the window corner.
    public ObservableCollection<Toast> Toasts { get; } = [];

    private Toast.CommandError? Error => Toasts.OfType<Toast.CommandError>().FirstOrDefault(toast => toast.Key is null);

    internal event EventHandler<string>? AnnouncementRequested;

    internal void Announce(string message) => AnnouncementRequested?.Invoke(this, message);

    private void Announce(Toast toast) =>
        Announce(
            string.Join(
                Environment.NewLine,
                new[] { toast.Title, toast.Subject, toast.Others, toast.Message, toast.File }.Where(value =>
                    value.Length > 0
                )
            )
        );

    internal void AnnounceAccepted(string group, string key) =>
        Announce(_text.Format("outcomes", "accepted", _text.Get(group, key)));

    internal void Report(Exception error) => Report(error, ErrorTitle(error), null, null);

    internal void Report(Exception error, MoveRecovery recovery)
    {
        var key = Toasts.OfType<Toast.CommandError>().FirstOrDefault(toast =>
            toast.Failure.Recovery is { } earlier && earlier.TorrentIds.Intersect(recovery.TorrentIds).Any())?.Key
            ?? "move:" + recovery.TorrentIds[0];
        Report(new CommandFailure(error, "failed_redownload", null, null, null, null, recovery), key);
    }

    internal void Report(
        Exception error,
        string title,
        Func<string>? subject,
        Func<string>? reason
    ) => Report(new CommandFailure(error, title, subject, reason, null, null));

    // A later failure of the same kind replaces the earlier toast, so a burst
    // of engine problems never stacks. A command's failure has no kind; it
    // replaces the one error toast without a kind.
    private void Report(CommandFailure failure, string? kind = null)
    {
        var toast = Toasts.OfType<Toast.CommandError>().FirstOrDefault(shown => shown.Key == kind);
        if (toast is null)
        {
            toast = new Toast.CommandError(failure, _owner, kind);
            Toasts.Add(toast);
        }
        else
        {
            toast.Failure = failure;
        }
        Describe(toast);
        Announce(toast);
    }

    private string ErrorTitle(Exception error) =>
        error is CommandException { Command: { } command }
        && _text.Find("notifications", "failed_" + command) is not null
            ? "failed_" + command
            : "failed";

    // The title key for a torrent problem's code. Only these codes stop the
    // torrent; every other torrent problem comes from a move, after which the
    // torrent keeps running in its old folder.
    internal static string ProblemTitle(string code) =>
        code is "torrent_error" or "download_path_missing" or "download_path_invalid"
            or "download_path_unavailable" or "disk_full" or "drive_stalled"
            or "alias_conflict" or "unknown"
            ? "torrent_stopped"
            : "failed_move";

    // The error lasts until the person closes it or a later command succeeds.
    internal void ClearError()
    {
        if (Error is { } toast)
            Toasts.Remove(toast);
    }

    internal void ResolveMove(string[] torrentIds)
    {
        foreach (var toast in Toasts.OfType<Toast.CommandError>().ToArray())
        {
            if (toast.Failure.Recovery is not { } recovery)
                continue;
            var remaining = recovery.TorrentIds.Except(torrentIds).ToArray();
            if (remaining.Length == 0)
                Toasts.Remove(toast);
            else if (remaining.Length != recovery.TorrentIds.Length)
            {
                toast.Failure = toast.Failure with { Recovery = recovery with { TorrentIds = remaining } };
                Describe(toast);
            }
        }
    }

    internal void Receive(JsonElement message)
    {
        var kind = message.GetProperty("kind").GetString();
        var name = message.GetProperty("name").GetString() ?? string.Empty;
        var torrentId = message.GetProperty("torrent_id").GetString() ?? string.Empty;
        var count = message.TryGetProperty("count", out var total) ? total.GetInt32() : 1;
        var @switch = message.GetProperty("switch").GetString();
        // Only conditions and failures carry a folder.
        string? Folder() =>
            message.GetProperty("folder").GetString() is { Length: > 0 } named ? named : null;
        // A lasting problem shows in the message bar instead of a toast.
        if (message.TryGetProperty("condition", out var condition) && condition.ValueKind == JsonValueKind.Object)
        {
            var key = condition.GetProperty("key").GetString()!;
            var resolved = condition.GetProperty("change").GetString() == "resolved";
            var cause = message.GetProperty("code").GetString() ?? string.Empty;
            var reason = message.GetProperty("detail").GetString() ?? string.Empty;
            // For the stopped condition the engine describes one torrent; for
            // several it sends only the code they share, empty when their
            // problems differ.
            if (key == "missing")
                _owner.ObserveMissing(
                    resolved
                        ? null
                        : new MainViewModel.MissingCondition(
                            name,
                            message
                                .GetProperty("questions")
                                .EnumerateArray()
                                .ToDictionary(
                                    asked => asked.GetProperty("torrent_id").GetString()!,
                                    asked => new Torrents.Question(
                                        asked.GetProperty("question").GetUInt64(),
                                        asked.GetProperty("files").GetInt32(),
                                        asked.GetProperty("size").GetInt64()
                                    )
                                )
                        )
                );
            else if (key != "stopped")
                _owner.ObserveLocation(
                    key,
                    resolved
                        ? null
                        : new MainViewModel.LocationCondition(
                            Folder() ?? string.Empty,
                            reason.Length > 0 ? reason : null,
                            count
                        )
                );
            else if (resolved)
                _owner.ObserveStopped(null);
            else if (count == 1)
                _owner.ObserveStopped(new MainViewModel.StoppedCondition.One(name, cause, reason));
            else
                _owner.ObserveStopped(
                    new MainViewModel.StoppedCondition.Several(count, cause.Length > 0 ? cause : null)
                );
            return;
        }
        if (kind == "completed")
            ShowCompletion(torrentId, name, @switch);
        else if (kind == "followed" && Folder() is { } followed)
            ShowFollowed(name, followed, @switch);
        else if (kind is "error" or "add_failed" or "delete_failed")
        {
            var recovery = message.TryGetProperty("recovery", out var move) && move.ValueKind == JsonValueKind.Object
                ? new MoveRecovery(move.GetProperty("torrent_ids").EnumerateArray().Select(id => id.GetString()!).ToArray(),
                    move.GetProperty("destination").GetString()!)
                : null;
            var detail = message.GetProperty("detail").GetString() ?? string.Empty;
            var code =
                message.GetProperty("code").GetString() is { Length: > 0 } problem ? problem
                : kind == "error"
                    ? torrentId.Length == 0 ? "unknown"
                        : "torrent_error"
                : kind;
            // A torrent problem that concerns one file or folder sends only its
            // path as the detail.
            var file =
                kind == "error" && code != "torrent_error" && Path.IsPathFullyQualified(detail)
                    ? detail
                    : null;
            var error = new CommandException(code, file is null ? detail : null);
            // The title already says what failed, so the engine's reason
            // alone is the body; without one, the error code's text is. A
            // torrent problem's detail only names what it concerns, such as a
            // file, so its code's text comes first, except for a torrent
            // error, whose detail is the reason libtorrent gave.
            string Reason()
            {
                // The title already says that the torrent was not added.
                if (code == "add_failed" && detail.Length == 0)
                    return _text.Problems(string.Empty, count);
                var reason =
                    kind == "delete_failed" && detail is "recycle_failed" or "unrecyclable_kept"
                        ? _text.Get("errors", detail)
                    : kind == "error" && code != "torrent_error" ? _text.Error(error)
                    : detail.Length > 0 ? detail
                    : _text.Error(error);
                return _text.Problems(reason, count);
            }
            var title = kind switch
            {
                "add_failed" => "not_added",
                "delete_failed" => "not_deleted",
                _ => ProblemTitle(code),
            };
            var folder = Folder();
            FailurePlace? place =
                kind == "error" && torrentId.Length > 0 ? new FailurePlace.OfTorrent(torrentId, folder)
                : folder is not null ? new FailurePlace.Folder(folder)
                : null;
            Report(new CommandFailure(error, title, () => name, Reason, place, @switch, recovery, file),
                recovery is null ? kind : "move:" + recovery.TorrentIds[0]);
        }
    }

    // A torrent that finishes again replaces its earlier toast.
    private void ShowCompletion(string torrentId, string name, string? @switch)
    {
        if (
            Toasts
                .OfType<Toast.Completion>()
                .FirstOrDefault(shown => shown.TorrentId == torrentId) is
            { } earlier
        )
            Toasts.Remove(earlier);
        var toast = new Toast.Completion(torrentId, name, @switch);
        toast.Action = new RelayCommand(
            () => OpenCompletion(toast),
            () => _owner.CanEdit && _owner.Find(torrentId) is not null
        );
        Show(toast);
        Announce(_text.Format("notifications", "completed", name));
    }

    // The engine chose a folder on another drive by itself, so the toast
    // names the torrent and the folder. Opening the folder is what the toast
    // offers, so the toast closes with it.
    private void ShowFollowed(string name, string folder, string? @switch)
    {
        var toast = new Toast.Followed(name, folder, @switch);
        toast.Action = new RelayCommand(
            () =>
            {
                Toasts.Remove(toast);
                _owner.RequestOpen(folder);
                return Task.CompletedTask;
            },
            () => true
        );
        Show(toast);
        Announce(toast);
    }

    // Opening the folder is what the toast offers, so the toast closes with it.
    private async Task OpenCompletion(Toast.Completion toast)
    {
        if (!_owner.CanEdit || _owner.Find(toast.TorrentId) is not { } torrent)
            return;
        Toasts.Remove(toast);
        await _owner.OpenTorrent(torrent, true);
    }

    // Undo puts back the choices at and inside the folder that Leave folder
    // out replaced, and closes the toast.
    internal void ShowLeftOut(string folder, IReadOnlyList<FolderChoice> replaced)
    {
        var toast = new Toast.LeftOut(folder);
        toast.Action = new RelayCommand(
            async () =>
            {
                Toasts.Remove(toast);
                await _owner.ChangeFolders(choices => choices.Replace(folder, replaced), folder);
            },
            () => _owner.Disk is not null
        );
        Show(toast);
        Announce(_text.Format("discovery", "left_out_done", folder));
    }

    internal void ShowOutcome(string group, string key, string subject)
    {
        var toast = new Toast.Outcome(group, key, subject);
        Show(toast);
        Announce(toast.Title);
    }

    // Work that fails again, such as an automatic run that restarts, replaces
    // its earlier failure, so lasting toasts cannot pile up.
    internal void ShowWorkResult(WorkResult result)
    {
        if (
            result.Outcome == WorkOutcome.Failed
            && Toasts
                .OfType<Toast.Work>()
                .FirstOrDefault(shown =>
                    shown.Result.Outcome == WorkOutcome.Failed
                    && shown.Result.Observation.Description == result.Observation.Description
                ) is
            { } earlier
        )
            Toasts.Remove(earlier);
        var toast = new Toast.Work(result);
        Show(toast);
        Announce(toast);
    }

    // Fetch metadata leaves a file unidentified when its title reached the
    // search limit, which only raising the limit lets the batch search again.
    internal void ShowSearchLimit(int files)
    {
        var toast = new Toast.SearchLimit(files);
        // Changing the limit is what the toast offers, so it closes with it.
        toast.Action = new RelayCommand(
            () =>
            {
                Toasts.Remove(toast);
                return _owner.RequestSettings(new(SettingsCategory.Plugins, "lookups"));
            },
            () => true
        );
        Show(toast);
        Announce(toast.Title);
    }

    // Beyond the limit the oldest timed toast gives way to the new one.
    private void Show(Toast toast)
    {
        Describe(toast);
        Toasts.Add(toast);
        if (
            Toasts.Where(shown => shown.Remaining is not null).ToArray() is
            { Length: > MaxTimed } timed
        )
            Toasts.Remove(timed[0]);
    }

    // Subtitle work fails in the background, often for several movies at
    // once, so one toast names the latest file and counts the others.
    internal void ShowSubtitleFailure(Subtitles.FileFailure failure)
    {
        var toast = Toasts.OfType<Toast.SubtitleError>().FirstOrDefault();
        if (toast is null)
        {
            var added = toast = new Toast.SubtitleError(failure);
            // The folder is where the person sees what stopped the file.
            toast.OpenFolder = new RelayCommand(
                () =>
                {
                    if (Path.GetDirectoryName(added.Latest.Path) is { Length: > 0 } folder)
                    {
                        _owner.RequestOpen(folder);
                    }
                },
                () => true
            );
            Toasts.Add(toast);
        }
        else
        {
            toast.Latest = failure;
            toast.Count++;
        }
        Describe(toast);
        Announce(toast.Message);
    }

    // A toast for a condition shows while the condition holds, and every
    // toast follows the model's state and language, so MainViewModel calls
    // this on each change instead of each place that changes the state.
    internal void Sync()
    {
        var resume = Toasts.OfType<Toast.Resume>().FirstOrDefault();
        if (_owner.HasResumeToast && resume is null)
            Toasts.Add(new Toast.Resume());
        else if (!_owner.HasResumeToast && resume is not null)
            Toasts.Remove(resume);
        foreach (var toast in Toasts)
        {
            Describe(toast);
            if (toast is Toast.Completion { Action: RelayCommand open })
                open.Refresh();
        }
    }

    // Counts time on screen down. MainWindow calls it only while the person
    // can see the stack and is not reading or using it, and says which toasts
    // show: one that waits for room keeps its time.
    internal void Elapse(TimeSpan interval, Func<Toast, bool> isOnScreen)
    {
        foreach (var toast in Toasts.ToArray())
        {
            if (toast.Remaining is not { } remaining || !isOnScreen(toast))
            {
                continue;
            }
            toast.Remaining = remaining - interval;
            if (toast.Remaining <= TimeSpan.Zero)
                Dismiss(toast);
        }
    }

    // Timed toasts the person saw retire when the stack hides, so showing it
    // again does not replay them. Lasting toasts show again, and toasts that
    // arrived while it was hidden, or that wait for room, wait to be shown.
    internal void Retire(Func<Toast, bool> isOnScreen)
    {
        foreach (var toast in Toasts.Where(toast => toast.Remaining is not null && isOnScreen(toast)).ToArray())
        {
            Dismiss(toast);
        }
    }

    // Closing a condition's toast ends what it reports, so the condition
    // does not bring the toast back.
    internal void Dismiss(Toast toast)
    {
        if (toast is Toast.Resume)
            _owner.DismissResume();
        else
            Toasts.Remove(toast);
    }

    private void Describe(Toast toast)
    {
        switch (toast)
        {
            case Toast.Work work:
            {
                var result = work.Result;
                if (result.Outcome == WorkOutcome.Completed && result.SummaryKey == "up_to_date")
                {
                    work.Title = _text.Get("work", "up_to_date");
                    work.Subject = string.Empty;
                    work.Message = _text.Format("about", "version", _owner.Version);
                    break;
                }
                var update = result.Outcome == WorkOutcome.Completed
                    && result.SummaryKey == "update_available";
                if (update)
                {
                    work.Action = _owner.Updates.Install;
                    work.Label(Act.Update.Button(_text, _text.Get("about", "update_tip")));
                }
                work.Title = update
                    ? _text.Get("about", "available")
                    : _text.Get(result);
                work.Subject = string.Empty;
                var progress = result.Observation.Progress;
                var summary = result.SummaryKey is { } key
                    ? _text.Format("work", key, result.Arguments)
                    : progress is WorkProgress.Fraction { Unit: WorkUnit.Files or WorkUnit.Folders } fraction
                        ? _text.Format(
                            "work",
                            fraction.Unit == WorkUnit.Folders ? "folders" : "processed",
                            fraction.Completed,
                            fraction.Total
                        )
                        : string.Empty;
                var detail = result.Error is { } error ? _text.Error(error) : string.Empty;
                work.Message =
                    detail.Length == 0 ? summary
                    : summary.Length == 0 ? detail
                    : _text.Format("errors", "detail", summary, detail);
                break;
            }
            case Toast.Outcome outcome:
                outcome.Title = _text.Get(outcome.Group, outcome.Key);
                break;
            case Toast.SearchLimit limit:
                limit.Title = _text.Get("notifications", "search_limit");
                limit.Message = _text.FormatCount(
                    "notifications",
                    "search_limit_files",
                    limit.Files
                );
                limit.Label(Act.Settings.Button(_text, _text.Get("notifications", "search_limit_tip")));
                break;
            case Toast.Resume resume:
                resume.Title = _text.Get("notifications", "delayed");
                resume.Message = _owner.ResumeMessage;
                resume.Action = _owner.ResolvePause;
                resume.Label(_owner.PauseButton);
                break;
            case Toast.CommandError error:
                var failure = error.Failure;
                var isStorage = failure.Error is CommandException { Reason: EngineFailure.Storage };
                error.Title = _text.Get("notifications", failure.Title);
                if (failure.Recovery is { } recovery)
                {
                    // A torrent removed since the failure is left out.
                    var names = recovery.TorrentIds
                        .Select(id => _owner.Find(id)?.Name)
                        .OfType<string>()
                        .ToArray();
                    error.Subject = names.Length > 0
                        ? string.Join('\n', names.Take(Toast.NameLimit))
                        : _text.FormatCount("window", "torrents", recovery.TorrentIds.Length);
                    error.Others = names.Length > Toast.NameLimit
                        ? _text.Format("notifications", "others", names.Length - Toast.NameLimit)
                        : string.Empty;
                }
                else
                {
                    error.Subject = failure.Subject?.Invoke() ?? string.Empty;
                    error.Others = string.Empty;
                }
                error.Message = error.NeedsFolder && !error.IsDestinationError
                    ? _text.Get("errors", "move_locations_unavailable")
                    : failure.Reason?.Invoke() ?? _text.Error(failure.Error);
                error.File = error.NeedsFolder ? string.Empty : failure.File ?? string.Empty;
                error.Folder = failure.Error switch
                {
                    CommandException { Reason: EngineFailure.Destination } when failure.Place is FailurePlace.OfTorrent destination => destination.Path ?? string.Empty,
                    // The reason and the button are about the engine's own data, not the torrent's folder.
                    CommandException { Reason: EngineFailure.Move or EngineFailure.Storage } => string.Empty,
                    _ => failure.Recovery?.Destination ?? error.OpenPath ?? string.Empty,
                };
                error.ShowTorrent = failure.Recovery is not null || failure.Place is FailurePlace.OfTorrent ? error.Reveal : null;
                error.ShowText = _text.Word(failure.Recovery is null ? Act.ShowTorrent : Act.ShowTorrents);
                error.ShowTip = _text.Get("notifications", failure.Recovery is null ? "show_torrent_tip" : "show_selected_tip");
                error.Action = error.NeedsFolder ? error.Choose : error.IsDestinationError ? null
                    : failure.Recovery is not null ? error.Download
                    : isStorage ? _owner.OpenDataFolder
                    : failure.Place is null ? null : error.Open;
                error.Label(
                    error.NeedsFolder ? Act.Browse.Button(_text, _text.Get("commands", "set_folder"))
                    : failure.Recovery is not null ? Act.Download.Button(_text, _text.Get("file_action", "download_tip"))
                    : Act.OpenFolder.Button(_text, _text.Get("notifications", isStorage ? "storage_tip" : "files_folder_tip"))
                );
                error.Switch = failure.Switch;
                error.Open.Refresh();
                error.Reveal.Refresh();
                error.Download.Refresh();
                error.Choose.Refresh();
                break;
            case Toast.SubtitleError subtitle:
                var latest = subtitle.Latest;
                var reason = Subtitles.SubtitleException.Describe(_text, latest.Reason);
                subtitle.Title = _text.Get(
                    "notifications",
                    latest.Reason == SubtitleFailure.Delete
                        ? "subtitle_not_deleted"
                        : "subtitle_not_saved"
                );
                subtitle.Subject = Path.GetFileName(latest.Path);
                subtitle.Message = _text.Problems(reason, subtitle.Count);
                // Data that cannot be read is the supplier's, which Settings changes.
                var isSupplier = latest.Reason == SubtitleFailure.Format;
                subtitle.Action = isSupplier ? _owner.ShowSubtitleSettings : subtitle.OpenFolder;
                subtitle.Label(
                    isSupplier
                        ? Act.Settings.Button(_text, _text.Get("notifications", "subtitles_tip"))
                        : Act.OpenFolder.Button(_text, _text.Get("notifications", "files_folder_tip"))
                );
                break;
            case Toast.Followed followed:
                followed.Title = _text.Get("notifications", "followed");
                followed.Message = _text.Get("notifications", "followed_message");
                followed.Label(Act.OpenFolder.Button(_text, _text.Get("notifications", "files_folder_tip")));
                break;
            case Toast.LeftOut left:
                left.Title = _text.Get("discovery", "left_out_toast");
                left.Label(Act.Undo.Button(_text, _text.Get("discovery", "undo_tip")));
                break;
            case Toast.Completion completion:
                var finished = _owner.Find(completion.TorrentId);
                completion.Title = _text.Get("notifications", "finished");
                completion.Message = finished?.SizeText ?? string.Empty;
                completion.Folder = finished?.SavePath ?? string.Empty;
                completion.Label(
                    Act.OpenFolder.Button(
                        _text,
                        _text.Format("notifications", "open_folder_tip", completion.Subject)
                    )
                );
                break;
        }
        toast.CloseText = _text.Get("commands", "close");
        toast.MoreText = _text.Get("notifications", "more");
    }
}

// A failed command as its toast describes it: a title key from the
// notifications text, the torrent it names, the reason when the engine sent
// one instead of an error code, where Open folder goes, the Settings switch
// that turns off the problem, and the path of the file or folder that the
// reason is about.
internal sealed record CommandFailure(
    Exception Error,
    string Title,
    Func<string>? Subject,
    Func<string>? Reason,
    FailurePlace? Place,
    string? Switch,
    MoveRecovery? Recovery = null,
    string? File = null
);

internal sealed record MoveRecovery(string[] TorrentIds, string Destination);

// Where a failure's Open folder goes.
internal abstract record FailurePlace
{
    private FailurePlace() { }

    // A torrent's current folder, found by its durable identity, which also
    // shows the torrent. Path is the folder the engine named, which Open
    // folder uses once the torrent is gone.
    internal sealed record OfTorrent(string TorrentId, string? Path) : FailurePlace;

    // The folder where the person finishes a failed deletion.
    internal sealed record Folder(string Path) : FailurePlace;
}

// One message in the window's toast stack. Each kind carries the facts it
// reports, so closing the toast is what forgets them. Notifications describes
// it again on every change, so its text follows the state and the language.
public abstract partial class Toast : INotifyPropertyChanged
{
    // Fluent 2: a timed toast closes after seven seconds on screen.
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(7);

    private string _title = string.Empty;
    private string _subject = string.Empty;
    private string _others = string.Empty;
    private string _message = string.Empty;
    private string _file = string.Empty;
    private ICommand? _action;
    private string _actionText = string.Empty;
    private string _actionTip = string.Empty;
    private string _actionGlyph = string.Empty;
    private string _closeText = string.Empty;
    private string _moreText = string.Empty;
    private string? _switch;
    private ICommand? _showTorrent;
    private string _showText = string.Empty;
    private string _showTip = string.Empty;
    private string _folder = string.Empty;

    private Toast(InfoBarSeverity severity, TimeSpan? lifetime)
    {
        Severity = severity;
        Remaining = lifetime;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    // The time on screen before the toast closes by itself; null for a
    // toast that stays until it is closed or its condition ends.
    internal TimeSpan? Remaining { get; set; }

    public InfoBarSeverity Severity { get; }
    public bool IsSuccess => Severity == InfoBarSeverity.Success;
    public bool IsInformational => Severity == InfoBarSeverity.Informational;
    public bool IsWarning => Severity == InfoBarSeverity.Warning;
    public bool IsError => Severity == InfoBarSeverity.Error;

    // Fluent 2 toast text: Title says what happened in one line, Message
    // gives the reason or the next step, and Subject names what it happened
    // to, such as a torrent, with a line for each name.
    public string Title
    {
        get => _title;
        internal set => Set(ref _title, value);
    }
    public string Subject
    {
        get => _subject;
        internal set
        {
            if (Set(ref _subject, value))
            {
                Changed(nameof(Names));
                Changed(nameof(HasOrigin));
            }
        }
    }

    // A toast lists this many names and counts the rest in Others, because
    // Show torrents lists them all.
    internal const int NameLimit = 3;

    // The subject's names, one for each line of Subject.
    public IReadOnlyList<string> Names => Subject.Length == 0 ? [] : Subject.Split('\n');

    // How many more the subject stands for, such as "and 9 more"; empty when
    // Names holds them all.
    public string Others
    {
        get => _others;
        internal set
        {
            if (Set(ref _others, value))
            {
                Changed(nameof(HasOthers));
            }
        }
    }
    public bool HasOthers => Others.Length > 0;
    public string Message
    {
        get => _message;
        internal set
        {
            if (Set(ref _message, value))
            {
                Changed(nameof(Lines));
                Changed(nameof(HasMessage));
            }
        }
    }
    public bool HasMessage => Message.Length > 0;

    // The message with each sentence on a line of its own, because the toast
    // trims a line that is too long instead of wrapping it.
    public string Lines => Headline.Lines(Message);

    // The path of the file or folder that Message is about, apart from it so
    // that a long path keeps its last name.
    public string File
    {
        get => _file;
        internal set
        {
            if (Set(ref _file, value))
                Changed(nameof(HasFile));
        }
    }
    public bool HasFile => File.Length > 0;
    public ICommand? Action
    {
        get => _action;
        internal set
        {
            if (Set(ref _action, value))
            {
                Changed(nameof(HasAction));
                Changed(nameof(HasButtons));
            }
        }
    }
    public bool HasAction => Action is not null;
    public bool HasButtons => HasAction || HasTorrent;
    public string Folder
    {
        get => _folder;
        internal set
        {
            if (Set(ref _folder, value))
            {
                Changed(nameof(HasFolder));
                Changed(nameof(HasOrigin));
            }
        }
    }
    public bool HasFolder => Folder.Length > 0;
    public bool HasOrigin => Subject.Length > 0 || HasFolder;
    public ICommand? ShowTorrent
    {
        get => _showTorrent;
        internal set
        {
            if (Set(ref _showTorrent, value))
            {
                Changed(nameof(HasTorrent));
                Changed(nameof(HasButtons));
            }
        }
    }
    public bool HasTorrent => ShowTorrent is not null;
    public string ShowText
    {
        get => _showText;
        internal set => Set(ref _showText, value);
    }
    public string ShowTip
    {
        get => _showTip;
        internal set => Set(ref _showTip, value);
    }
    public string ActionText
    {
        get => _actionText;
        private set => Set(ref _actionText, value);
    }
    public string ActionTip
    {
        get => _actionTip;
        private set => Set(ref _actionTip, value);
    }
    public string ActionGlyph
    {
        get => _actionGlyph;
        private set => Set(ref _actionGlyph, value);
    }

    internal void Label(DialogButton button)
    {
        ActionText = button.Text;
        ActionTip = button.ToolTip ?? string.Empty;
        ActionGlyph = button.Glyph;
    }
    public string CloseText
    {
        get => _closeText;
        internal set => Set(ref _closeText, value);
    }
    public string MoreText
    {
        get => _moreText;
        internal set => Set(ref _moreText, value);
    }

    // The engine's word for the Settings switch that turns off toasts like
    // this one, which the More menu offers; null when none does, such as for
    // a failure of the person's own command.
    internal string? Switch
    {
        get => _switch;
        set
        {
            if (Set(ref _switch, value))
                Changed(nameof(HasSwitch));
        }
    }
    public bool HasSwitch => Switch is not null;

    private bool Set<T>(ref T field, T value, [CallerMemberName] string property = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        Changed(property);
        return true;
    }

    private void Changed(string property) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));

    // Says when the torrents the person resumed start. It shows while
    // MainViewModel.HasResumeToast holds.
    internal sealed class Resume() : Toast(InfoBarSeverity.Informational, null);

    internal sealed class CommandError : Toast
    {
        internal CommandError(CommandFailure failure, MainViewModel owner, string? key = null)
            : base(InfoBarSeverity.Error, null)
        {
            _owner = owner;
            Failure = failure;
            Key = key;
            // Opening a listed torrent's folder asks the engine for it.
            Open = new RelayCommand(
                async () =>
                {
                    if (Listed is { } torrent)
                        await owner.OpenTorrent(torrent, true);
                    else if (OpenPath is { } folder)
                        owner.RequestOpen(folder);
                },
                () => Listed is not null ? owner.CanEdit : OpenPath is not null
            );
            Reveal = new RelayCommand(
                () =>
                {
                    // A torrent removed since the failure is left out, so
                    // the ones still listed are shown.
                    if (Failure.Recovery is { } recovery)
                        owner.Reveal([.. recovery.TorrentIds.Where(id => owner.Find(id) is not null)]);
                    else if (Listed is { } torrent)
                        owner.Reveal([torrent.TorrentId]);
                },
                () => owner.CanEdit && (Failure.Recovery is { } recovery ? recovery.TorrentIds.Any(id => owner.Find(id) is not null) : Listed is not null)
            );
            Download = new RelayCommand(
                async () =>
                {
                    if (Failure.Recovery is { } recovery)
                        await owner.RecoverMove(recovery);
                },
                () => owner.CanEdit && !NeedsFolder && Failure.Recovery is { } recovery &&
                    owner.FindRecoverable(recovery).Length > 0
            );
            Choose = owner.DownloadCommand(() => Failure.Recovery is { } recovery
                ? owner.FindRecoverable(recovery)
                : []);
        }

        private readonly MainViewModel _owner;
        internal CommandFailure Failure { get; set; }
        internal string? Key { get; }
        internal RelayCommand Open { get; }
        internal RelayCommand Reveal { get; }
        internal RelayCommand Download { get; }
        internal RelayCommand Choose { get; }
        internal bool IsDestinationError =>
            Failure.Error is CommandException { Reason: EngineFailure.Destination };
        internal bool NeedsFolder => Failure.Recovery is { } recovery
            && (IsDestinationError || _owner.IsLocationUnavailable(recovery.Destination));

        // The listed torrent the failure names; null once it is gone.
        private Torrents.Torrent? Listed =>
            Failure.Place is FailurePlace.OfTorrent place ? _owner.Find(place.TorrentId) : null;

        // The folder that Open folder shows.
        internal string? OpenPath =>
            Listed?.SavePath
            ?? Failure.Place switch
            {
                FailurePlace.OfTorrent place => place.Path,
                FailurePlace.Folder place => place.Path,
                _ => null,
            };
    }

    // The latest subtitle file that failed, and how many failed.
    internal sealed class SubtitleError(Subtitles.FileFailure latest)
        : Toast(InfoBarSeverity.Error, null)
    {
        internal Subtitles.FileFailure Latest { get; set; } = latest;
        internal int Count { get; set; } = 1;
        internal ICommand? OpenFolder { get; set; }
    }

    internal sealed class Completion : Toast
    {
        internal Completion(string torrentId, string name, string? @switch)
            : base(InfoBarSeverity.Success, Lifetime)
        {
            TorrentId = torrentId;
            Subject = name;
            Switch = @switch;
        }

        internal string TorrentId { get; }
    }

    // A torrent that now uses its files in a folder on another drive, where
    // the person moved them. It closes by itself like a finished download,
    // because nothing remains to do.
    internal sealed class Followed : Toast
    {
        internal Followed(string name, string folder, string? @switch)
            : base(InfoBarSeverity.Informational, Lifetime)
        {
            Subject = name;
            Folder = folder;
            Switch = @switch;
        }
    }

    // A folder the person left out of Library, which the toast can show again.
    internal sealed class LeftOut : Toast
    {
        internal LeftOut(string folder)
            : base(InfoBarSeverity.Informational, Lifetime)
        {
            Folder = folder;
        }
    }

    // A result the person asked for, such as a passed check. It closes by
    // itself like a finished download, because nothing remains to do.
    internal sealed class Outcome : Toast
    {
        internal Outcome(string group, string key, string subject)
            : base(InfoBarSeverity.Success, Lifetime)
        {
            Group = group;
            Key = key;
            Subject = subject;
        }

        // The text key of the title.
        internal string Group { get; }
        internal string Key { get; }
    }

    internal sealed class SearchLimit(int files) : Toast(InfoBarSeverity.Warning, Lifetime)
    {
        internal int Files { get; } = files;
    }

    // A failed result stays until the person closes it, because a
    // disappearing message cannot be the only explanation of failed work.
    internal sealed class Work(WorkResult result)
        : Toast(
            result.Outcome switch
            {
                WorkOutcome.Completed => InfoBarSeverity.Success,
                WorkOutcome.Cancelled => InfoBarSeverity.Informational,
                _ => InfoBarSeverity.Error,
            },
            result.Outcome == WorkOutcome.Failed ? null : Lifetime
        )
    {
        internal WorkResult Result { get; } = result;
    }
}
