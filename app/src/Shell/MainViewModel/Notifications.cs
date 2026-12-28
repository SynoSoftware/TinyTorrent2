using System.Windows.Input;
using Microsoft.Data.Sqlite;
using Microsoft.UI.Xaml.Controls;
using SQLitePCL;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Storage;
using Syno.TinyTorrent.Torrents;

namespace Syno.TinyTorrent.Shell;

public sealed partial class MainViewModel
{
    // The torrents the person resumed, which start once every transfer may
    // run, or none after Resume all; null when no such toast shows.
    private Torrent[]? _waiting;

    // A lasting problem and the action that resolves it, which Fluent 2
    // requires on an error or warning message bar. Fluent 2 allows a second
    // action, shown before it, such as Open folder for a file in the data
    // folder that the person fixes outside the app. The engine saves that the
    // person closed a CanPostpone status, so it stays closed after a restart.
    // Details, shown last, opens the list behind a status that covers several
    // torrents.
    internal sealed record Status(
        string Title,
        string Body,
        InfoBarSeverity Severity,
        StatusAction? Action,
        StatusAction? Secondary = null,
        StatusAction? Details = null,
        bool CanSnooze = false,
        bool CanPostpone = false
    )
    {
        internal bool HasAction => Action is not null;
        internal bool HasSecondary => Secondary is not null;
        internal bool HasDetails => Details is not null;
    }

    internal sealed record StatusAction(ICommand Command, string Text, string Glyph, string Tip)
    {
        internal StatusAction(ICommand command, DialogButton button)
            : this(command, button.Text, button.Glyph, button.ToolTip ?? string.Empty) { }
    }

    // The torrents that wait for the person's Retry, as the engine reports
    // them until it resolves the condition.
    internal abstract record StoppedCondition
    {
        private StoppedCondition() { }

        internal sealed record One(string Name, string Code, string Detail) : StoppedCondition;

        // SharedCode is the problem they share; null when their problems differ.
        internal sealed record Several(int Count, string? SharedCode) : StoppedCondition;
    }

    // The torrents that wait for one drive root or UNC share. CauseKey is
    // the errors text of the cause, when the engine names one.
    internal sealed record LocationCondition(string Root, string? CauseKey, int Count);

    // The started torrents whose question waits for the person's answer.
    // Questions holds each one by its torrent's ID; Name is the torrent's name
    // when it holds one.
    internal sealed record MissingCondition(
        string Name,
        IReadOnlyDictionary<string, Question> Questions
    );

    // The status the person closed. Fluent 2 brings a closed message bar
    // back while its problem lasts, so it returns when the problem changes
    // and at the next start.
    private Status? _dismissedStatus;
    private bool _showsStatus;

    private StoppedCondition? _stopped;
    private MissingCondition? _missing;

    // In the order the engine raised them, keyed by its condition key.
    private readonly List<(string Key, LocationCondition Location)> _locations = [];
    private (long Started, TimeSpan Duration)? _locationSnooze;

    private bool LocationsSnoozed => _locationSnooze is { } snooze
        && (snooze.Duration == Timeout.InfiniteTimeSpan
            || Environment.TickCount64 - snooze.Started < snooze.Duration.TotalMilliseconds);

    // The events the window reports as toasts.
    public Notifications Notifications { get; }

    // The message bar's content, the latest status; ShowsStatus says whether
    // it shows.
    internal Status? AppStatus { get; private set; }
    public bool ShowsStatus => _showsStatus;
    public bool HasResumeToast => _waiting is not null && IsSessionPaused;
    public string ResumeMessage => _waiting is null ? string.Empty : Waiting(_waiting);
    public ICommand ResolvePause { get; }
    public string PauseAction =>
        PausedBy == PauseReason.Adapter
            ? Text.Get("notifications", "settings")
            : Text.Get("notifications", "resume");
    public string PauseActionTip =>
        Text.Get(
            "notifications",
            PausedBy switch
            {
                PauseReason.Adapter => "settings_tip",
                PauseReason.Schedule => "resume_schedule_tip",
                _ => "resume_all_tip",
            }
        );
    public string PauseActionGlyph =>
        PausedBy == PauseReason.Adapter ? Syno.Segoe.Wrench : Syno.Segoe.Play;

    public void DismissResume()
    {
        _waiting = null;
        Changed(nameof(HasResumeToast));
    }

    // Says when the resumed torrents start, so the person knows the resume took
    // effect although the rows stay paused.
    private string Waiting(Torrent[] torrents)
    {
        if (torrents.Length == 0)
            return Text.Format("notifications", "starts_all", MissingAdapter);
        var (key, detail) = PausedBy switch
        {
            PauseReason.Adapter => ("starts_adapter", MissingAdapter),
            PauseReason.Schedule when Settings.Schedule.NextChange(DateTime.Now) is { } change => (
                "starts_until",
                change
            ),
            PauseReason.Schedule => ("starts_schedule", string.Empty),
            _ => ("starts_resume", string.Empty),
        };
        return Text.FormatCount("notifications", key, torrents.Length, torrents[0].Name, detail);
    }

    private void SyncMessages()
    {
        SyncStatus();
        Notifications.Sync();
    }

    // Raising AppStatus or ShowsStatus runs this sync again, which then finds
    // nothing new.
    private void SyncStatus()
    {
        var status = CurrentStatus;
        if (status is not null && status != AppStatus)
        {
            AppStatus = status;
            Changed(nameof(AppStatus));
        }
        var shows = status is not null && status != _dismissedStatus;
        if (shows == _showsStatus)
            return;
        _showsStatus = shows;
        Changed(nameof(ShowsStatus));
    }

    public void DismissStatus()
    {
        _dismissedStatus = CurrentStatus;
        SyncStatus();
        if (_dismissedStatus?.CanPostpone == true && _missing is { } missing)
            _ = PostponeMissing(missing);
    }

    private async Task PostponeMissing(MissingCondition missing)
    {
        if (!CanEdit)
            return;
        try
        {
            await MissingDraft.Postpone(missing.Questions);
        }
        catch (Exception error)
        {
            Notifications.Report(error);
        }
    }

    // The bar closes at the click. The engine first searches for the files
    // again, and it reports the condition anew when it cannot apply the answer.
    private async Task AnswerMissing(MissingAnswer answer)
    {
        if (_missing is not { } missing)
            return;
        _dismissedStatus = CurrentStatus;
        SyncStatus();
        try
        {
            await MissingDraft.Answer(missing.Questions, answer);
        }
        catch (Exception error)
        {
            _dismissedStatus = null;
            SyncStatus();
            Notifications.Report(error);
        }
    }

    internal void SnoozeLocations(TimeSpan duration)
    {
        if (CurrentStatus?.CanSnooze != true)
            return;
        _locationSnooze = (Environment.TickCount64, duration);
        if (_dismissedStatus?.CanSnooze == true)
            _dismissedStatus = null;
        SyncStatus();
    }

    // Records the stopped torrents the engine reported, or forgets them when
    // stopped is null because the engine resolved the condition.
    internal void ObserveStopped(StoppedCondition? stopped)
    {
        _stopped = stopped;
        Changed(nameof(CurrentStatus));
    }

    // Records a location condition the engine raised or updated, or forgets
    // it when location is null because the engine resolved it.
    internal void ObserveLocation(string key, LocationCondition? location)
    {
        var index = _locations.FindIndex(known => known.Key == key);
        if (location is null)
        {
            if (index >= 0)
                _locations.RemoveAt(index);
        }
        else if (index >= 0)
            _locations[index] = (key, location);
        else
            _locations.Add((key, location));
        Changed(nameof(CurrentStatus));
    }

    // Records the torrents with a question the engine reported, or forgets
    // them when missing is null because the engine resolved the condition.
    internal void ObserveMissing(MissingCondition? missing)
    {
        _missing = missing;
        // The next notice is about other files, even when its text is the same.
        if (missing is null && _dismissedStatus?.CanPostpone == true)
            _dismissedStatus = null;
        Changed(nameof(CurrentStatus));
    }

    internal bool IsLocationUnavailable(string path) =>
        _locations.Any(known =>
            FolderComparer.Instance.Equals(path, known.Location.Root)
            || FolderComparer.Instance.Contains(known.Location.Root, path)
        );

    // One bar covers every torrent that needs Retry, and its Retry runs them
    // all, so torrents that stopped together need one click.
    private Status StoppedStatus(StoppedCondition stopped)
    {
        var (title, body, tip) = stopped switch
        {
            StoppedCondition.One one => (
                Text.Get("notifications", Notifications.ProblemTitle(one.Code)),
                Reason(Text.Error(one.Code, one.Detail), one.Name),
                "retry_torrent_tip"
            ),
            StoppedCondition.Several several => (
                Text.Format("notifications", "attention", several.Count),
                // A torrent error's text is each torrent's own libtorrent
                // message, so several of them share no reason to show.
                several.SharedCode is { } code and not "torrent_error"
                    ? Text.Error(code, null)
                    : Text.Get("notifications", "different_problems"),
                "retry_torrents_tip"
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(stopped)),
        };
        return new(
            title,
            body,
            InfoBarSeverity.Error,
            new(
                RetryAll,
                Text.Get("inspector", "retry"),
                Syno.Segoe.RotateCcw,
                Text.Get("notifications", tip)
            ),
            ShowErrorsAction
        );
    }

    // The reason comes first, so a long name trims and the reason stays in view.
    private string Reason(string reason, string subject) =>
        Text.Format(
            "errors",
            "line",
            reason.ReplaceLineEndings(" ").TrimEnd('.', '。'),
            subject
        );

    // The bar names the first location that stopped answering and counts
    // the others, which Show torrents lists with it.
    private Status LocationStatus()
    {
        var location = _locations[0].Location;
        var reason = location.CauseKey is { } cause
            ? Reason(
                Text.Get("errors", cause),
                Text.FormatCount("window", "torrents", location.Count)
            )
            : Text.FormatCount("notifications", "location_torrents", location.Count);
        if (_locations.Count > 1)
        {
            reason = Reason(reason, Text.Problems(string.Empty, _locations.Count));
        }
        return new(
            Text.Get("notifications", "location_unavailable"),
            Reason(reason, location.Root),
            InfoBarSeverity.Warning,
            ShowErrorsAction,
            CanSnooze: true
        );
    }

    // The torrents wait for the person and nothing failed, so the bar is a
    // warning, as for torrents that wait for their drive. Its answers cover
    // every torrent it counts. For several, Review opens the dialog that names
    // them and answers for each.
    private Status MissingStatus(MissingCondition missing)
    {
        var questions = missing.Questions.Values;
        var single = missing.Questions.Count == 1;
        return new(
            Text.Get("status", "files_missing"),
            Text.FormatCount(
                "missing",
                "reason",
                questions.Sum(question => question.Files),
                single
                    ? missing.Name
                    : Text.FormatCount("window", "torrents", missing.Questions.Count),
                Text.Bytes(questions.Sum(question => question.Size))
            ),
            InfoBarSeverity.Warning,
            new(
                SkipMissing,
                DialogButton.Skip(Text, Text.Get("missing", single ? "skip_tip_one" : "skip_all_tip"))
            ),
            new(
                RedownloadMissing,
                DialogButton.Redownload(
                    Text,
                    Text.Get("missing", single ? "redownload_tip_one" : "redownload_all_tip")
                )
            ),
            single
                ? null
                : new(
                    ReviewStarted,
                    Text.Get("missing", "review"),
                    Syno.Segoe.Files,
                    Text.Get("missing", "review_tip")
                ),
            CanPostpone: true
        );
    }

    // Show alone would not say what the bar shows, so the label is two words.
    private StatusAction ShowErrorsAction =>
        new(
            ShowErrors,
            Text.Get("notifications", "show_torrents"),
            Syno.Segoe.LocateFixed,
            Text.Get("notifications", "show_torrents_tip")
        );

    private void RefreshFeedback()
    {
        if (Features.IsClosed)
            return;
        Changed(nameof(CurrentStatus));
        ((RelayCommand)RetryFeatures).Refresh();
        ((RelayCommand)DeleteDatabase).Refresh();
        ((RelayCommand)RepairDatabase).Refresh();
        ((RelayCommand)DownloadSubtitles).Refresh();
    }

    // The message bar names the cause. It offers the fix the app can make,
    // or Open folder beside Retry when the person fixes the file outside the
    // app.
    private Status FeatureStatus(FeatureFailure failure)
    {
        var title = Text.Get(
            "notifications",
            failure.SubtitlesOnly ? "subtitles_unavailable" : "library_unavailable"
        );
        var error = failure.Cause;
        // An incompatible database fails both features, whichever reports
        // first, but a failed deletion of it says why it failed.
        if (failure.Database == DatabaseCondition.Incompatible)
            return new(
                title,
                error is IOException or UnauthorizedAccessException
                    ? Text.Error(error)
                    : Text.Get("errors", "database_incompatible"),
                InfoBarSeverity.Error,
                new(
                    DeleteDatabase,
                    Text.Get("file_action", "delete"),
                    Syno.Segoe.Trash2,
                    Text.Get("window", "delete_database_tip")
                )
            );
        if (failure.Database == DatabaseCondition.ReadOnlyFile)
            return new(
                title,
                Text.Format("window", "database_read_only", Database.FileName),
                InfoBarSeverity.Error,
                new(
                    RepairDatabase,
                    Text.Get("window", "repair_database"),
                    Syno.Segoe.Wrench,
                    Text.Get("window", "repair_database_tip")
                )
            );
        if (error is not SqliteException { SqliteErrorCode: var code })
            return Retry(Text.Error(error));
        var cause = code switch
        {
            raw.SQLITE_READONLY or raw.SQLITE_PERM or raw.SQLITE_CANTOPEN => "database_denied",
            raw.SQLITE_IOERR => "database_disk",
            raw.SQLITE_FULL => "database_full",
            raw.SQLITE_BUSY or raw.SQLITE_LOCKED => "database_in_use",
            _ => null,
        };
        // Any other code is a defect, and SQLite's own message is what a
        // report of it needs.
        return cause is null
            ? Retry(Text.Error(error))
            : Retry(
                Text.Format("window", cause, Database.FileName),
                new(
                    OpenDataFolder,
                    Text.Get("commands", "open_folder"),
                    Syno.Segoe.FolderOpen,
                    Text.Get("window", "database_folder_tip")
                )
            );

        Status Retry(string body, StatusAction? dataFolder = null) =>
            new(
                title,
                body,
                InfoBarSeverity.Error,
                new(
                    RetryFeatures,
                    Text.Get("inspector", "retry"),
                    Syno.Segoe.RotateCcw,
                    Text.Get("window", "retry_features_tip")
                ),
                dataFolder
            );
    }

    // A toast's More menu offers what the engine's popup menu offers, and the
    // engine turns the switches off for both. Each choice closes the toast,
    // because the person has decided about it.
    internal Task TurnOffToasts(Toast toast) =>
        toast.Switch is { } @switch ? TurnOff(toast, @switch) : Task.CompletedTask;

    internal Task TurnOffAllToasts(Toast toast) => TurnOff(toast, "all");

    private async Task TurnOff(Toast toast, string @switch)
    {
        if (!CanEdit)
            return;
        Notifications.Dismiss(toast);
        try
        {
            await _client.Send("turn_off", new { @switch }, Requester.Person);
        }
        catch (Exception error)
        {
            Notifications.Report(error);
        }
    }

    internal Task ShowNotificationSettings(Toast toast)
    {
        Notifications.Dismiss(toast);
        return RequestSettings(new(SettingsCategory.General, "notifications"));
    }
}
