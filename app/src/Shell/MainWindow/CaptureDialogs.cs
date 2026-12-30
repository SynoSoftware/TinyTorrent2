using System.ComponentModel;
using System.Reflection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shared.Engine;
using Syno.TinyTorrent.Torrents;

namespace Syno.TinyTorrent.Shell;

public sealed partial class MainWindow
{
    // Shows the workspace's headers, its messages and the Add dialog.
    private async Task CaptureAddLayout(Torrent target, List<object> outcomes, List<string> completed)
    {
        await Model.AddDraft.Discard();
        await CaptureMatrix(
            async (_, size) =>
            {
                var language = Model.Text.Language;
                var theme = Model.Theme;
                var prefix =
                    "add-layout-"
                    + language
                    + "-"
                    + theme
                    + "-"
                    + size.Width
                    + "x"
                    + size.Height
                    + "-";
                await ShowTorrents();
                Model.CloseInspector();
                await CapturePage(prefix + "header");
                if (language == "en" && size.Width == 1040)
                {
                    var states = new[] { (ThemeButton, "PointerOver") };
                    try
                    {
                        foreach (var (button, state) in states)
                            if (!VisualStateManager.GoToState(button, state, false))
                                throw new InvalidOperationException(
                                    "The caption state is unavailable: " + state
                                );
                        await CaptureUi(prefix + "caption-states");
                    }
                    finally
                    {
                        foreach (var (button, _) in states)
                            VisualStateManager.GoToState(
                                button,
                                button.IsEnabled ? "Normal" : "Disabled",
                                false
                            );
                    }
                }
                Torrents.Selection = new Syno.TableView.Selection((object[])[target], target);
                await SelectTorrent();
                Run(Model.Properties);
                Model.Inspector.Select(InspectorSection.General);
                await CaptureReady(Model.Inspector, () => !Model.Inspector.IsLoading);
                await CapturePage(
                    prefix + "headers",
                    InspectorContent.Content as FrameworkElement
                );
                var before = new
                {
                    height = Torrents.ActualHeight,
                    inspector = InspectorContent
                        .TransformToVisual(Root)
                        .TransformPoint(new Windows.Foundation.Point())
                        .Y,
                    detail = InspectorContent.ActualHeight,
                    footer = StatusBar
                        .TransformToVisual(Root)
                        .TransformPoint(new Windows.Foundation.Point())
                        .Y,
                };
                if (CommandErrorToast is not null)
                    throw new InvalidOperationException(
                        "The layout fixture already has a command failure."
                    );
                try
                {
                    Model.Notifications.Report(
                        new InvalidOperationException(
                            Model.Text.Get("errors", "invalid_destination")
                        )
                    );
                    await CapturePage(
                        prefix + "command-error",
                        InspectorContent.Content as FrameworkElement
                    );
                    outcomes.Add(
                        new
                        {
                            journey = prefix + "command-error layout",
                            scope = "Simulated command failure; no engine operation",
                            before,
                            after = new
                            {
                                height = Torrents.ActualHeight,
                                inspector = InspectorContent
                                    .TransformToVisual(Root)
                                    .TransformPoint(new Windows.Foundation.Point())
                                    .Y,
                                detail = InspectorContent.ActualHeight,
                                footer = StatusBar
                                    .TransformToVisual(Root)
                                    .TransformPoint(new Windows.Foundation.Point())
                                    .Y,
                            },
                        }
                    );
                }
                finally
                {
                    Model.Notifications.ClearError();
                }
                await CaptureLayout();
                var stopped = new MainViewModel.Status(
                    StatusKind.Engine,
                    Model.Text.Get("notifications", "stopped"),
                    Model.Text.Get("window", "disconnected"),
                    InfoBarSeverity.Error,
                    new(
                        Model.Restart,
                        Act.Restart.Button(Model.Text, Model.Text.Get("connection", "restart_tip"))
                    )
                );
                var workspace = new
                {
                    width = Torrents.ActualWidth,
                    height = Torrents.ActualHeight,
                    footer = StatusBar
                        .TransformToVisual(Root)
                        .TransformPoint(new Windows.Foundation.Point())
                        .Y,
                };
                try
                {
                    Model.PresentedStatus = stopped;
                    await CapturePage(prefix + "connection-overlay");
                    outcomes.Add(
                        new
                        {
                            journey = prefix + "overlay layout",
                            scope = "Presentation only; the engine remains connected",
                            before = workspace,
                            after = new
                            {
                                width = Torrents.ActualWidth,
                                height = Torrents.ActualHeight,
                                footer = StatusBar
                                    .TransformToVisual(Root)
                                    .TransformPoint(new Windows.Foundation.Point())
                                    .Y,
                            },
                            caption = new
                            {
                                theme = ThemeButton.ActualWidth,
                                inset = AppWindow.TitleBar.RightInset,
                            },
                        }
                    );
                    Model.Notifications.Report(
                        new InvalidOperationException(
                            Model.Text.Get("errors", "invalid_destination")
                        )
                    );
                    await CapturePage(prefix + "combined-errors");
                    CaptureInvoke(
                        CaptureElements(ToastStack)
                            .OfType<Button>()
                            .Single(button =>
                                button is not Controls.ActionButton
                                && button.DataContext
                                    is Toast.CommandError { Key: null }
                            )
                    );
                    await CaptureLayout();
                    if (CommandErrorToast is not null || Model.CurrentStatus != stopped)
                        throw new InvalidOperationException(
                            "Dismissing a command error changed connection state or retained the error."
                        );
                    outcomes.Add(
                        new
                        {
                            journey = prefix + "error dismissal",
                            scope = "Simulated messages; the engine remains connected",
                            commandCleared = true,
                            connectionStateUnchanged = true,
                        }
                    );
                }
                finally
                {
                    Model.Notifications.ClearError();
                    Model.PresentedStatus = null;
                }
                await CaptureNotifications(prefix, target);
                Model.CloseInspector();
                Model.AddDraft.EditingMagnet = true;
                var closed = ShowAdd();
                await CaptureLayout();
                var dialog =
                    _interaction?.Dialog
                    ?? throw new InvalidOperationException(
                        "The Add dialog did not open: " + CommandErrorToast?.Message
                    );
                try
                {
                    await CapturePage(prefix + "add", dialog.Content as FrameworkElement);
                    var editor = CaptureElements(dialog)
                        .OfType<TextBox>()
                        .Single(control => control.Name == "MagnetInput");
                    var magnet =
                        "magnet:?xt=urn:btih:"
                        + target.Hashes[0]
                        + "&dn=Example%20download"
                        + string.Concat(
                            Enumerable
                                .Range(1, 12)
                                .Select(index =>
                                    "&tr=https%3A%2F%2Ftracker"
                                    + index
                                    + ".example.invalid%2Fannounce"
                                )
                        );
                    editor.Text = magnet;
                    await CapturePage(
                        prefix + "long-magnet",
                        dialog.Content as FrameworkElement
                    );
                    if (Model.AddDraft.Magnet != magnet)
                        throw new InvalidOperationException(
                            "The wrapped magnet editor changed its input."
                        );
                    editor.Text = "invalid magnet";
                    var preview = CaptureElements(dialog)
                        .OfType<Button>()
                        .Single(control => control.Name == "Preview");
                    var previewTop = preview
                        .TransformToVisual(dialog)
                        .TransformPoint(new Windows.Foundation.Point())
                        .Y;
                    CaptureInvoke(preview);
                    await CaptureReady(
                        Model.AddDraft,
                        () => Model.AddDraft.HasMagnetError && !Model.AddDraft.IsBusy
                    );
                    if (
                        editor.Text != "invalid magnet"
                        || Model.AddDraft.Magnet != "invalid magnet"
                    )
                        throw new InvalidOperationException(
                            "The magnet editor lost its rejected input."
                        );
                    await CapturePage(
                        prefix + "magnet-error",
                        dialog.Content as FrameworkElement
                    );
                    outcomes.Add(
                        new
                        {
                            journey = prefix + "magnet validation",
                            before = previewTop,
                            after = preview
                                .TransformToVisual(dialog)
                                .TransformPoint(new Windows.Foundation.Point())
                                .Y,
                            rejectedInputRetained = true,
                        }
                    );
                    if (language == "es" && theme == "dark" && size.Width == 720)
                    {
                        editor.Text = "magnet:?xt=urn:btih:" + target.Hashes[0];
                        CaptureInvoke(preview);
                        await CaptureReady(
                            Model.AddDraft,
                            () => Model.AddDraft.HasSources && !Model.AddDraft.IsBusy
                        );
                        await CapturePage(
                            prefix + "magnet-preview",
                            dialog.Content as FrameworkElement
                        );
                        outcomes.Add(
                            new
                            {
                                journey = "magnet preview",
                                rejectedInputRetained = true,
                                previewVisible = Model.AddDraft.HasSources,
                            }
                        );
                    }
                    await Model.AddDraft.Discard();
                    Model.AddDraft.EditingMagnet = true;
                    Model.AddDraft.Paused = true;
                    var hash = Guid.NewGuid().ToString("N") + "01234567";
                    editor.Text = "magnet:?xt=urn:btih:" + hash;
                    await CaptureLayout();
                    var destination = CaptureElements(dialog)
                        .OfType<ComboBox>()
                        .Single(control => control.Name == "Destination");
                    var folder = CaptureElements(destination)
                        .OfType<TextBox>()
                        .Single(control => control.Name == "EditableText");
                    var original = Model.AddDraft.Destination;
                    folder.Focus(FocusState.Programmatic);
                    folder.Text = "relative-download-folder";
                    await CaptureLayout();
                    if (Model.AddDraft.Destination != "relative-download-folder")
                        throw new InvalidOperationException(
                            $"The folder edit did not reach the draft: editor={folder.Text}, control={destination.Text}, draft={Model.AddDraft.Destination}."
                        );
                    CaptureInvoke(dialog);
                    await CaptureReady(
                        Model.AddDraft,
                        () => !Model.AddDraft.IsBusy && Model.AddDraft.Failure is not null
                    );
                    if (
                        Model.AddDraft.Failure
                        is not CommandException
                        {
                            Command: "add",
                            Reason: EngineFailure.Destination
                        }
                    )
                        throw new InvalidOperationException(
                            "The destination fixture failed before its Add command."
                        );
                    await CaptureLayout();
                    if (
                        FocusManager.GetFocusedElement(Root.XamlRoot)
                            is not DependencyObject focused
                        || !CaptureElements(destination).Contains(focused)
                    )
                        throw new InvalidOperationException(
                            "A destination refusal did not focus the folder editor."
                        );
                    await CapturePage(
                        prefix + "destination-error",
                        dialog.Content as FrameworkElement
                    );
                    outcomes.Add(
                        new
                        {
                            journey = prefix + "destination refusal",
                            message = Model.Text.Error(Model.AddDraft.Failure),
                            focus = (
                                FocusManager.GetFocusedElement(Root.XamlRoot)
                                as FrameworkElement
                            )?.Name,
                            folderRetained = folder.Text == "relative-download-folder",
                            sources = Model.AddDraft.Sources.Count,
                        }
                    );
                    folder.Text = original;
                    await CaptureReady(
                        Model.AddDraft,
                        () => Model.AddDraft.CanSubmit && Model.AddDraft.Failure is null
                    );
                    await CapturePage(
                        prefix + "destination-corrected",
                        dialog.Content as FrameworkElement
                    );
                    if (language == "en" && theme == "light" && size.Width == 720)
                    {
                        CaptureInvoke(dialog);
                        await closed.WaitAsync(TimeSpan.FromSeconds(20));
                        await CaptureReady(
                            Model,
                            () =>
                                Model.Torrents.Any(torrent => torrent.Hashes.Contains(hash))
                        );
                        outcomes.Add(
                            new
                            {
                                journey = "destination correction retry",
                                accepted = true,
                            }
                        );
                    }
                }
                finally
                {
                    dialog.Hide();
                    await closed;
                }
                completed.Add(prefix);
            },
            ["en", "es"]
        );
    }

    private async Task CaptureRecovery(List<object> outcomes, List<string> completed)
    {
        await ShowTorrents();
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1040, 680));
        var torrents = Model.Torrents.ToArray();
        var directory = Model.DataDirectory ?? throw new InvalidOperationException("Recovery has no disposable store.");
        var destination = Path.Combine(Path.GetDirectoryName(directory)!, "payload");
        var source = torrents[0].SavePath;
        var absent = @"\\127.0.0.1\TinyTorrent-destination-absent-" + Guid.NewGuid();
        foreach (var download in new[] { false, true })
        {
            var invalid = download ? absent : Path.Combine(source, "another-folder");
            var editing = ShowMove(torrents, download: download, destination: invalid);
            await CaptureReady(Model.MoveDraft, () => Model.MoveDraft.CanSubmit);
            await CaptureLayout();
            CaptureInvoke(_interaction?.Dialog ?? throw new InvalidOperationException("The folder editor did not open."));
            await CaptureReady(Model.MoveDraft, () => !Model.MoveDraft.IsPending && Model.MoveDraft.DestinationError.Length > 0);
            if (_interaction?.Dialog is not { } dialog || editing.IsCompleted ||
                torrents.Any(torrent => torrent.SavePath != source || torrent.IsMoving || torrent.MoveDestination.Length > 0))
                throw new InvalidOperationException("An invalid destination closed the editor or changed a torrent.");
            await CapturePage(download ? "invalid-download-folder" : "invalid-move-folder");
            dialog.Hide();
            await editing;
            outcomes.Add(new { journey = "invalid destination stays inline", download, unchanged = true });
        }
        var moving = ShowMove(torrents, destination: destination);
        await CaptureReady(Model.MoveDraft, () => Model.MoveDraft.CanSubmit);
        await CaptureLayout();
        CaptureInvoke(_interaction?.Dialog ?? throw new InvalidOperationException("Move did not open."));
        await moving;
        await CaptureReady(Model, () => Model.Notifications.Toasts.OfType<Toast.CommandError>()
            .Any(toast => toast.Failure.Recovery is not null));
        var recovery = Model.Notifications.Toasts.OfType<Toast.CommandError>().Single(toast => toast.Failure.Recovery is not null);
        await CaptureReady(Model, () => recovery.Download.CanExecute(null));
        var original = recovery.Failure;
        var root = Path.GetPathRoot(source)!;
        const string location = "location:capture-recovery";
        recovery.Failure = original with { Recovery = original.Recovery! with { Destination = Path.Combine(source, "new-folder") } };
        Model.ObserveLocation(location, new(root, "download_path_unavailable", torrents.Length));
        if (recovery.Action != recovery.Choose || recovery.Download.CanExecute(null)
            || !recovery.Choose.CanExecute(null) || Model.IsLocationUnavailable(root.TrimEnd('\\') + "-other"))
            throw new InvalidOperationException("A known unavailable share still offered Download here, or matched another share.");
        await CapturePage("known-unavailable-recovery");
        Model.ObserveLocation(location, null);
        if (recovery.Action != recovery.Download)
            throw new InvalidOperationException("The recovery action did not follow the resolved location.");
        recovery.Failure = original with { Recovery = original.Recovery! with { Destination = absent } };
        Model.Notifications.Sync();
        recovery.Download.Execute(null);
        await CaptureReady(recovery, () => recovery.IsDestinationError && recovery.Action == recovery.Choose);
        if (torrents.Any(torrent => torrent.SavePath != source || torrent.IsMoving) ||
            Model.Notifications.Toasts.OfType<Toast.CommandError>().Count(toast => toast.Failure.Recovery is not null) != 1)
            throw new InvalidOperationException("A refused recovery changed storage or added another recovery toast.");
        await CapturePage("unavailable-recovery-destination");
        outcomes.Add(new { journey = "unavailable recovery destination", previousFolderRetained = true, oneToast = true });
        recovery.Failure = original;
        Model.Notifications.Sync();
        await CapturePage("move-recovery");
        recovery.Download.Execute(null);
        await CaptureReady(Model, () => torrents.All(torrent => torrent.SavePath == destination && !torrent.IsMoving && !torrent.IsError));
        if (_interaction is not null || Model.Notifications.Toasts.Contains(recovery))
            throw new InvalidOperationException("Download here opened an editor or retained the obsolete recovery toast.");
        outcomes.Add(new { journey = "direct batch recovery", torrents = torrents.Length, editorOpened = false, obsoleteToastRemoved = true });

        completed.Add("move-recovery");
        completed.Add("unavailable-recovery-destination");
    }

    private async Task CaptureDialogs(List<object> outcomes, List<string> completed)
    {
        await ShowTorrents();
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1040, 680));
        Model.AddDraft.EditingMagnet = true;
        var adding = ShowAdd();
        await CaptureLayout();
        var add = _interaction?.Dialog ?? throw new InvalidOperationException("Add did not open.");
        Model.AddDraft.Destination = @"\\127.0.0.1\TinyTorrent-absent-" + Guid.NewGuid();
        await CaptureReady(Model.AddDraft, () => Model.AddDraft.HasDestinationError);
        await CapturePage("unavailable-folder", add.Content as FrameworkElement);
        outcomes.Add(new { journey = "unavailable destination", warning = true });
        add.Hide();
        await adding;

        // Both fixtures' files go aside, the engine looks, and the question
        // opens for both; the files come back unchanged. Only a checked file
        // held data, and only a started torrent shows Files missing, so the
        // session and the fixtures run until the dialog closes.
        var asked = Model.Torrents.ToArray();
        var client = (PipeClient)typeof(MainViewModel)
            .GetField("_client", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(Model)!;
        var ids = asked.Select(torrent => torrent.TorrentId).ToArray();
        await client.Send("resume", new { torrent_ids = ids }, Requester.Window);
        await client.Send("session_pause", new { paused = false }, Requester.Window);
        foreach (var torrent in asked)
            await CaptureReady(torrent, () => torrent.Progress >= 1);
        var files = asked.Select(torrent => Path.Combine(torrent.SavePath, torrent.Name)).ToArray();
        var aside = new List<string>();
        try
        {
            foreach (var file in files)
            {
                File.Move(file, file + ".aside");
                aside.Add(file);
            }
            await client.Send("look", new { torrent_ids = ids }, Requester.Window);
            foreach (var torrent in asked)
                await CaptureReady(torrent, () => torrent.State == TorrentState.FilesMissing);
            // The engine reports the condition after two minutes, so the
            // capture gives the bar its condition directly.
            Model.ObserveMissing(
                new MainViewModel.MissingCondition(
                    asked[0].Name,
                    asked.ToDictionary(torrent => torrent.TorrentId, torrent => torrent.Question!)
                )
            );
            await SelectTorrent(new Syno.TableView.Selection((object[])[asked[0]], asked[0]));
            Model.OpenInspector();
            Model.Inspector.Select(InspectorSection.General);
            await CaptureReady(Model.Inspector, () => !Model.Inspector.IsLoading);
            await CapturePage("missing-bar-details");
            Model.ObserveMissing(null);
            var reviewing = ShowMissing(asked);
            await CaptureLayout();
            var missing = _interaction?.Dialog ?? throw new InvalidOperationException("Missing files did not open.");
            await CaptureReady(Model.MissingDraft, () => Model.MissingDraft.CanSubmit);
            await CapturePage("missing-files");
            var first = FocusManager.GetFocusedElement(Root.XamlRoot) as Control;
            if (first?.Name != "SecondaryButton")
                throw new InvalidOperationException($"Missing files started with focus on {first?.GetType().Name}:{first?.Name}.");
            missing.Hide();
            await reviewing;
            outcomes.Add(new { journey = "missing files", torrents = asked.Length, initialFocus = first.Name });
        }
        finally
        {
            foreach (var file in aside)
                File.Move(file + ".aside", file);
        }
        await client.Send("session_pause", new { paused = true }, Requester.Window);
        await client.Send("pause", new { torrent_ids = ids }, Requester.Window);

        var target = Model.Torrents.First();
        var count = Model.Torrents.Count;
        Torrents.Selection = new Syno.TableView.Selection((object[])[target], target);
        Torrents.FocusRows(FocusState.Keyboard);
        var removing = ShowRemoval([target], DeletionMode.Recycle);
        await CaptureLayout();
        await CaptureReady(Model.RemovalDraft, () => Model.RemovalDraft.CanSubmit && Model.RemovalDraft.CanRefresh);
        var dialog = _interaction?.Dialog ?? throw new InvalidOperationException("Remove did not open.");
        Model.RemovalDraft.DeleteDownloaded = false;
        Model.RemovalDraft.DeleteTorrentFiles = false;
        await CapturePage("removal-focus", dialog.Content as FrameworkElement);
        var focus = FocusManager.GetFocusedElement(Root.XamlRoot) as Control;
        if (focus?.Name != "PrimaryButton")
            throw new InvalidOperationException($"Remove started with focus on {focus?.GetType().Name}:{focus?.Name}.");
        var closed = false;
        var removedWhileOpen = false;
        var closing = 0;
        var closes = 0;
        dialog.Closing += (_, _) => closing++;
        dialog.Closed += (_, _) => { closed = true; closes++; };
        void MembershipChanged(object? sender, PropertyChangedEventArgs args) =>
            removedWhileOpen |= !closed && !Model.Contains(target);
        Model.PropertyChanged += MembershipChanged;
        try
        {
            CaptureInvoke(dialog);
            await removing;
            // The engine's reply can arrive before the snapshot without the torrent.
            await CaptureReady(Model, () => !Model.Contains(target));
        }
        finally
        {
            Model.PropertyChanged -= MembershipChanged;
        }
        if (removedWhileOpen)
            throw new InvalidOperationException("Removal changed membership before the modal closed.");
        if (closing != 1 || closes != 1)
            throw new InvalidOperationException($"Remove closed {closes} times and started closing {closing} times.");
        if (Model.Torrents.Count != count - 1)
            throw new InvalidOperationException($"Removal left {Model.Torrents.Count} of {count} torrents.");
        if (!Controls.VisualTree.Contains(Torrents, FocusManager.GetFocusedElement(Root.XamlRoot) as DependencyObject))
            throw new InvalidOperationException("Removal did not leave focus on the torrent table.");
        outcomes.Add(new { journey = "removal lifecycle", initialFocus = focus.Name,
            removedAfterClose = true, closes, focusReturnedToTable = true });
        completed.Add("unavailable-folder");
        completed.Add("removal-focus");
        completed.Add("missing-bar-details");
        completed.Add("missing-files");
    }
}
