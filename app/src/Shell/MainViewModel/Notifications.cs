using System.Text.Json;
using System.Windows.Input;
using Microsoft.Data.Sqlite;
using Microsoft.UI.Xaml.Controls;
using SQLitePCL;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Storage;
using Syno.TinyTorrent.Torrents;
using SubtitleException = Syno.TinyTorrent.Subtitles.SubtitleException;

namespace Syno.TinyTorrent.Shell;

public sealed partial class MainViewModel
{
    // The torrents the person resumed, which start once every transfer may
    // run, or none after Resume all; null when no such toast shows.
    private Torrent[]? _waiting;

    // A lasting problem and the action that resolves it, which Fluent 2
    // requires on an error or warning message bar. Fluent 2 allows a second
    // action, shown before it, such as Open folder for a file in the data
    // folder that the person fixes outside the app. Details, shown last, opens
    // the list behind a status that covers several torrents.
    internal sealed record Status(
        StatusKind Kind,
        string Title,
        string Body,
        InfoBarSeverity Severity,
        StatusAction? Action,
        StatusAction? Secondary = null,
        StatusAction? Details = null
    )
    {
        internal bool HasAction => Action is not null;
        internal bool HasSecondary => Secondary is not null;
        internal bool HasDetails => Details is not null;
        internal bool CanSnooze => Kind == StatusKind.Location;
    }

    internal sealed record StatusAction(ICommand Command, DialogButton Button)
    {
        internal string Text => Button.Text;
        internal string Glyph => Button.Glyph;
        internal string Tip => Button.ToolTip ?? string.Empty;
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

    private static readonly StatusKind[] StatusKinds = Enum.GetValues<StatusKind>();

    // The statuses the person closed. Fluent 2 brings a closed message bar
    // back while its problem lasts, so each returns when its problem changes
    // or happens again, and at the next start.
    private readonly Dictionary<StatusKind, Status> _closedStatuses = [];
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

    // The message bar's content, which stays while the bar hides; ShowsStatus
    // says whether it shows.
    internal Status? AppStatus { get; private set; }
    public bool ShowsStatus => _showsStatus;
    public bool HasResumeToast => _waiting is not null && IsSessionPaused;
    public string ResumeMessage => _waiting is null ? string.Empty : Waiting(_waiting);
    public ICommand ResolvePause { get; }
    internal DialogButton PauseButton =>
        PausedBy switch
        {
            PauseReason.Adapter => Act.Settings.Button(Text, Text.Get("notifications", "settings_tip")),
            PauseReason.Schedule => Act.Resume.Button(Text, Text.Get("notifications", "resume_schedule_tip")),
            _ => Act.Resume.Button(Text, Text.Get("notifications", "resume_all_tip")),
        };

    public void DismissResume()
    {
        _waiting = null;
        Changed(nameof(HasResumeToast));
    }

    // Leaves only these torrents in the toast, which closes with the last one.
    private void KeepWaiting(IEnumerable<Torrent> torrents)
    {
        Torrent[] waiting = [.. torrents];
        _waiting = waiting.Length > 0 ? waiting : null;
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
        foreach (var (kind, closed) in _closedStatuses)
        {
            if (StatusOf(kind) is { } current ? current != closed : HasEnded(kind))
                _closedStatuses.Remove(kind);
        }
        var status = Problems()
            .FirstOrDefault(problem => !_closedStatuses.ContainsKey(problem.Kind));
        if (status is not null && status != AppStatus)
        {
            AppStatus = status;
            Changed(nameof(AppStatus));
        }
        var shows = status is not null;
        if (shows == _showsStatus)
            return;
        _showsStatus = shows;
        Changed(nameof(ShowsStatus));
    }

    // The lasting problems the bar may show now, most important first.
    private IEnumerable<Status> Problems()
    {
        foreach (var kind in StatusKinds)
        {
            var shows = kind switch
            {
                StatusKind.Engine => true,
                StatusKind.Storage => _connected,
                StatusKind.Discovery => IsRunning && Page == WindowPage.Library,
                _ => IsRunning,
            };
            if (shows && StatusOf(kind) is { } status)
                yield return status;
        }
    }

    // The status of this kind, also while the bar may not show it; null when
    // the window knows of no such problem or the person snoozed it.
    private Status? StatusOf(StatusKind kind)
    {
#if CAPTURE
        if (_presentedStatus is { } presented)
            return presented.Kind == kind ? presented : null;
#endif
        return kind switch
        {
            StatusKind.Engine => EngineStatus(),
            StatusKind.Storage => StorageStatus(),
            StatusKind.Stopped => _stopped is { } stopped ? StoppedStatus(stopped) : null,
            StatusKind.Location => _locations.Count > 0 && !LocationsSnoozed
                ? LocationStatus()
                : null,
            StatusKind.Missing => _missing is { } missing ? MissingStatus(missing) : null,
            StatusKind.Features => Features.Failure is { } failure ? FeatureStatus(failure) : null,
            StatusKind.Discovery => DiscoveryStatus(),
            StatusKind.Subtitles => SubtitleStatus(),
            StatusKind.Language => LanguageStatus(),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    // Whether a problem of this kind is over once it has no status. Without a
    // running engine the window forgets the torrents' problems, although they
    // may last. An automatic retry of a failed subtitle save clears the
    // failure until the save fails again.
    private bool HasEnded(StatusKind kind) =>
        kind switch
        {
            StatusKind.Engine => true,
            StatusKind.Storage => _connected,
            StatusKind.Subtitles => IsRunning && Subtitles is not { HasFailedSaves: true },
            _ => IsRunning,
        };

    // A closed status compares by its text, so a new language would bring it back.
    private void TranslateClosed()
    {
        foreach (var kind in _closedStatuses.Keys.ToArray())
        {
            if (StatusOf(kind) is { } status)
                _closedStatuses[kind] = status;
        }
    }

    public void DismissStatus()
    {
        if (!_showsStatus || AppStatus is not { } status)
            return;
        _closedStatuses[status.Kind] = status;
        SyncStatus();
        // The engine saves the answer, so the bar stays closed after a restart.
        if (status.Kind == StatusKind.Missing && _missing is { } missing)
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
        _closedStatuses[StatusKind.Missing] = MissingStatus(missing);
        SyncStatus();
        try
        {
            await MissingDraft.Answer(missing.Questions, answer);
        }
        catch (Exception error)
        {
            _closedStatuses.Remove(StatusKind.Missing);
            SyncStatus();
            Notifications.Report(error);
        }
    }

    internal void SnoozeLocations(TimeSpan duration)
    {
        if (!_showsStatus || AppStatus?.CanSnooze != true)
            return;
        _locationSnooze = (Environment.TickCount64, duration);
        SyncStatus();
    }

    // A lasting problem shows in the message bar instead of a toast.
    internal void ReceiveToast(JsonElement message)
    {
        if (
            message.TryGetProperty("condition", out var condition)
            && condition.ValueKind == JsonValueKind.Object
        )
            ObserveCondition(condition, message);
        else
            Notifications.Receive(message);
    }

    private void ObserveCondition(JsonElement condition, JsonElement message)
    {
        var key = condition.GetProperty("key").GetString()!;
        var resolved = condition.GetProperty("change").GetString() == "resolved";
        var name = message.GetProperty("name").GetString() ?? string.Empty;
        var code = message.GetProperty("code").GetString() ?? string.Empty;
        var detail = message.GetProperty("detail").GetString() ?? string.Empty;
        var count = message.GetProperty("count").GetInt32();
        // For the stopped condition the engine describes one torrent; for
        // several it sends only the code they share, empty when their
        // problems differ.
        if (key == "stopped")
            ObserveStopped(
                resolved ? null
                : count == 1 ? new StoppedCondition.One(name, code, detail)
                : new StoppedCondition.Several(count, code.Length > 0 ? code : null)
            );
        else if (key == "missing")
            ObserveMissing(
                resolved
                    ? null
                    : new(
                        name,
                        message
                            .GetProperty("questions")
                            .EnumerateArray()
                            .ToDictionary(
                                asked => asked.GetProperty("torrent_id").GetString()!,
                                asked => new Question(
                                    asked.GetProperty("question").GetUInt64(),
                                    asked.GetProperty("files").GetInt32(),
                                    asked.GetProperty("size").GetInt64()
                                )
                            )
                    )
            );
        else
            ObserveLocation(
                key,
                resolved
                    ? null
                    : new(
                        message.GetProperty("folder").GetString() ?? string.Empty,
                        detail.Length > 0 ? detail : null,
                        count
                    )
            );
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
        Changed(nameof(CurrentStatus));
    }

    internal bool IsLocationUnavailable(string path) =>
        _locations.Any(known =>
            FolderComparer.Instance.Equals(path, known.Location.Root)
            || FolderComparer.Instance.Contains(known.Location.Root, path)
        );

    private Status? EngineStatus()
    {
        var reason = _disconnection?.Reason ?? string.Empty;
        if (_connected || _sessionId is null && reason.Length == 0)
            return null;
        var title =
            _disconnection is { IsOtherVersion: true } ? "other_version"
            : _sessionId is null ? "not_started"
            : "stopped";
        var stopped = Text.Get("window", "disconnected");
        return new(
            StatusKind.Engine,
            Text.Get("notifications", title),
            _sessionId is null ? reason
                : reason.Length == 0 ? stopped
                : Text.Format("errors", "detail", stopped, reason),
            InfoBarSeverity.Error,
            CanRestart
                ? new(Restart, Act.Restart.Button(Text, Text.Get("connection", "restart_tip")))
                : null
        );
    }

    private Status? StorageStatus()
    {
        if (_startup != EngineStartup.Failed)
            return null;
        var failed = Text.Get("window", "storage_failed");
        return new(
            StatusKind.Storage,
            Text.Get("notifications", "storage"),
            string.IsNullOrWhiteSpace(_startupError)
                ? failed
                : Text.Format("errors", "detail", failed, _startupError),
            InfoBarSeverity.Error,
            new(
                OpenDataFolder,
                Act.OpenFolder.Button(Text, Text.Get("notifications", "storage_tip"))
            )
        );
    }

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
            StatusKind.Stopped,
            title,
            body,
            InfoBarSeverity.Error,
            new(
                RetryAll,
                Act.Retry.Button(Text, Text.Get("notifications", tip))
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
            StatusKind.Location,
            Text.Get("notifications", "location_unavailable"),
            Reason(reason, location.Root),
            InfoBarSeverity.Warning,
            ShowErrorsAction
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
            StatusKind.Missing,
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
                Act.Skip.Button(Text, Text.Get("missing", single ? "skip_tip_one" : "skip_all_tip"))
            ),
            new(
                RedownloadMissing,
                Act.Redownload.Button(
                    Text,
                    Text.Get("missing", single ? "redownload_tip_one" : "redownload_all_tip")
                )
            ),
            single
                ? null
                : new(
                    ReviewStarted,
                    Act.Review.Button(Text, Text.Get("missing", "review_tip"))
                )
        );
    }

    private StatusAction ShowErrorsAction =>
        new(
            ShowErrors,
            Act.ShowTorrents.Button(Text, Text.Get("notifications", "show_torrents_tip"))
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
                StatusKind.Features,
                title,
                error is IOException or UnauthorizedAccessException
                    ? Text.Error(error)
                    : Text.Get("errors", "database_incompatible"),
                InfoBarSeverity.Error,
                new(
                    DeleteDatabase,
                    Act.Delete.Button(Text, Text.Get("window", "delete_database_tip"))
                )
            );
        if (failure.Database == DatabaseCondition.ReadOnlyFile)
            return new(
                StatusKind.Features,
                title,
                Text.Format("window", "database_read_only", Database.FileName),
                InfoBarSeverity.Error,
                new(
                    RepairDatabase,
                    Act.Repair.Button(Text, Text.Get("window", "repair_database_tip"))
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
                    Act.OpenFolder.Button(Text, Text.Get("window", "database_folder_tip"))
                )
            );

        Status Retry(string body, StatusAction? dataFolder = null) =>
            new(
                StatusKind.Features,
                title,
                body,
                InfoBarSeverity.Error,
                new(
                    RetryFeatures,
                    Act.Retry.Button(Text, Text.Get("window", "retry_features_tip"))
                ),
                dataFolder
            );
    }

    private Status? SubtitleStatus()
    {
        if (
            Subtitles is not { Failure: var failure } subtitles
            || !subtitles.Enabled && !subtitles.Finding
            || failure
                is not (
                    SubtitleFailure.Authentication
                    or SubtitleFailure.Unconfigured
                    or SubtitleFailure.Unavailable
                    or SubtitleFailure.Route
                    or SubtitleFailure.Save
                )
        )
            return null;
        return new(
            StatusKind.Subtitles,
            Text.Get("notifications", "subtitles_paused"),
            SubtitleException.Describe(Text, failure),
            InfoBarSeverity.Warning,
            // A folder that refused a file is fixed outside the app, so its
            // action tries the work again.
            failure == SubtitleFailure.Save
                ? new(
                    RetrySubtitleWork,
                    Act.Retry.Button(Text, Text.Get("notifications", "subtitles_retry_tip"))
                )
                : new(
                    ShowSubtitleSettings,
                    Act.Settings.Button(Text, Text.Get("notifications", "subtitles_tip"))
                )
        );
    }

    private Status? LanguageStatus() =>
        _languageSaved
            ? null
            : new(
                StatusKind.Language,
                Text.Get("notifications", "language"),
                Text.Get("errors", "language_unsaved"),
                InfoBarSeverity.Warning,
                new(
                    ShowSettings,
                    Act.Settings.Button(Text, Text.Get("notifications", "language_tip"))
                )
            );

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

    internal void ShowNotificationSettings(Toast toast)
    {
        Notifications.Dismiss(toast);
        RequestSettings(new(SettingsCategory.General, "notifications"));
    }
}
