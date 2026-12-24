using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Torrents;
using Windows.Graphics;

namespace Syno.TinyTorrent.Shell;

public sealed partial class MainWindow
{
    // Shows the Files tab and two settings pages in both languages, and then
    // checks that the language changes kept file priorities and settings.
    private async Task CaptureDetailsFiles(Torrent target, List<object> outcomes, List<string> completed)
    {
        var settingValues = Model
            .Settings.All.Select(setting => (setting.Name, setting.Input, setting.IsOn))
            .ToArray();
        (int Index, int Priority)[]? priorities = null;
        await CaptureMatrix(
            async (_, size) =>
            {
                var prefix =
                    "details-"
                    + Model.Text.Language
                    + "-"
                    + Model.Theme
                    + "-"
                    + size.Width
                    + "x"
                    + size.Height
                    + "-";
                await ShowTorrents();
                Torrents.Selection = new Syno.TableView.Selection((object[])[target], target);
                await SelectTorrent();
                Run(Model.Properties);
                Model.Inspector.Select(InspectorSection.Files);
                await CaptureLayout();
                await CaptureReady(
                    Model.Inspector,
                    () => !Model.Inspector.IsLoading && Model.Inspector.HasFiles
                );
                priorities ??= ReadPriorities();
                await CapturePage(
                    prefix + "properties-Files",
                    InspectorContent.Content as FrameworkElement
                );
                if (size.Width == 720)
                {
                    var priority = CaptureElements(InspectorContent)
                        .OfType<ComboBox>()
                        .First();
                    priority.IsDropDownOpen = true;
                    try
                    {
                        await CapturePage(prefix + "priority-choices");
                    }
                    finally
                    {
                        priority.IsDropDownOpen = false;
                    }
                }
                await CaptureCategories(prefix + "settings-");
                completed.Add(prefix);
            },
            ["en", "es"]
        );
        await Model.Settings.Theme.Select("light");
        await CaptureReady(Model, () => Model.CanClose && Model.Theme == "light");
        Model.SelectLanguage("en");
        await CaptureReady(Model, () => Model.CanClose && Model.Text.Language == "en");
        var scale = Root.XamlRoot.RasterizationScale;
        var minimum =
            (
                (Microsoft.UI.Windowing.OverlappedPresenter)AppWindow.Presenter
            ).PreferredMinimumWidth
            ?? 0;
        AppWindow.Resize(
            new SizeInt32(Math.Max((int)(720 * scale), minimum), (int)(560 * scale))
        );
        await ShowTorrents();
        await CapturePage(
            "details-en-light-720x560-reverse-properties-Files",
            InspectorContent.Content as FrameworkElement
        );
        await CaptureCategories("details-en-light-720x560-reverse-settings-");
        var originalTheme = settingValues
            .Single(setting => setting.Name == Model.Settings.Theme.Name)
            .Input;
        var originalLanguage = settingValues
            .Single(setting => setting.Name == Model.Settings.Language.Name)
            .Input;
        await Model.Settings.Theme.Select(originalTheme);
        await CaptureReady(Model, () => Model.CanClose && Model.Theme == originalTheme);
        Model.SelectLanguage(originalLanguage);
        await CaptureReady(
            Model,
            () => Model.CanClose && Model.Text.Language == originalLanguage
        );
        var prioritiesRetained =
            priorities is not null && priorities.SequenceEqual(ReadPriorities());
        var settingsRetained = settingValues.SequenceEqual(
            Model.Settings.All.Select(setting =>
                (setting.Name, setting.Input, setting.IsOn)
            )
        );
        var fileChanges = Model.Inspector.HasFileChanges;
        var settingDraft = Model.Settings.Schedule.HasDraft;
        var pending = Model.Settings.IsPending;
        outcomes.Add(
            new
            {
                journey = "live language selected choices",
                languages = new[] { "en", "es", "en" },
                prioritiesRetained,
                settingsRetained,
                fileChanges,
                settingDraft,
                pending,
            }
        );
        if (
            !prioritiesRetained
            || !settingsRetained
            || fileChanges
            || settingDraft
            || pending
        )
            throw new InvalidOperationException(
                "Changing the capture language altered file priorities or settings."
            );

        (int Index, int Priority)[] ReadPriorities() =>
            Model
                .Inspector.Files.Roots.SelectMany(root => root.Nodes())
                .Where(file => file.Index >= 0)
                .Select(file => (file.Index, file.Priority))
                .OrderBy(file => file.Index)
                .ToArray();

        async Task CaptureCategories(string prefix)
        {
            foreach (
                var category in new[] { SettingsCategory.Appearance, SettingsCategory.Network }
            )
            {
                await ShowSettings(new(category));
                await CapturePage(prefix + category, _settingsPage);
            }
        }
    }

    // With layoutOnly the journey ends before the first accepted removal or
    // move, so the fixture keeps every torrent and file.
    private async Task CaptureFiles(List<object> outcomes, List<string> completed, bool layoutOnly = false)
    {
        var store =
            Model.DataDirectory
            ?? throw new InvalidOperationException("The files capture has no store.");
        using var document = JsonDocument.Parse(
            await File.ReadAllTextAsync(Path.Combine(store, "files-capture.json"))
        );
        var fixture = document.RootElement;
        var source =
            fixture.GetProperty("source").GetString()
            ?? throw new InvalidOperationException("The files capture has no source.");
        var collision =
            fixture.GetProperty("collision").GetString()
            ?? throw new InvalidOperationException("The files capture has no collision folder.");
        var destination =
            fixture.GetProperty("destination").GetString()
            ?? throw new InvalidOperationException("The files capture has no destination.");
        var torrentIds = fixture
            .GetProperty("torrents")
            .EnumerateArray()
            .Select(value => value.GetString())
            .ToArray();
        var group = torrentIds
            .Select(torrentId => Model.Torrents.Single(torrent => torrent.TorrentId == torrentId))
            .ToArray();
        var outside = Model.Torrents.Single(torrent =>
            torrent.TorrentId == fixture.GetProperty("outside").GetString()
        );
        var root =
            Path.GetDirectoryName(store)
            ?? throw new InvalidOperationException("The files capture has no fixture root.");
        foreach (var path in new[] { source, collision, destination })
        {
            var relative = Path.GetRelativePath(root, path);
            if (
                Path.IsPathFullyQualified(relative)
                || relative == ".."
                || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            )
                throw new InvalidOperationException(
                    "A files capture path is outside its disposable fixture."
                );
        }
        if (
            group.Length != 3
            || Model.Torrents.Count != 4
            || group.Any(torrent => !FolderComparer.Instance.Equals(torrent.SavePath, source))
            || !FolderComparer.Instance.Equals(outside.SavePath, collision)
        )
            throw new InvalidOperationException(
                "The files capture torrent scope does not match its disposable fixture."
            );
        var sourceFile = Path.Combine(source, "shared.bin");
        var collisionFile = Path.Combine(collision, "shared.bin");
        var movedFile = Path.Combine(destination, "shared.bin");
        var unrelated = Path.Combine(source, "keep.txt");
        var sourceHash = fixture.GetProperty("source_hash").GetString();
        var collisionHash = fixture.GetProperty("collision_hash").GetString();
        var unrelatedHash = fixture.GetProperty("unrelated_hash").GetString();
        CheckBytes(sourceFile, sourceHash);
        CheckBytes(collisionFile, collisionHash);
        CheckBytes(unrelated, unrelatedHash);
        await ShowTorrents();
        Model.CloseInspector();

        Task Matrix(string name, FrameworkElement? content = null) =>
            CaptureMatrix(
                async (suffix, _) =>
                {
                    var prefix = "files-" + suffix + "-" + name;
                    await CapturePage(prefix, content);
                    completed.Add(prefix);
                }
            );

        async Task<(ContentDialog Dialog, Task Closed)> Open(Torrent[] torrents, ICommand command, FileDraft draft)
        {
            Torrents.Selection = new Syno.TableView.Selection(torrents, torrents[0]);
            await SelectTorrent();
            Run(command);
            // The dialog opens only after the scope arrives.
            await CaptureReady(draft, () => draft.CanRefresh);
            await CaptureLayout();
            var dialog =
                _interaction?.Dialog
                ?? throw new InvalidOperationException("The file command did not open its dialog.");
            var closed =
                _interaction?.Completion.Task
                ?? throw new InvalidOperationException("The file dialog has no completion.");
            if (draft.HasError)
                throw new InvalidOperationException(
                    "The file scope could not be read: " + draft.Message
                );
            return (dialog, closed);
        }

        void Choose(ContentDialog dialog, string path)
        {
            Model.MoveDraft.Destination = path;
            CaptureElements(dialog)
                .OfType<CheckBox>()
                .Single(control => AutomationProperties.GetAutomationId(control) == "IncludeShared")
                .IsChecked = true;
        }

        var (dialog, closed) = await Open(group, Model.MoveFiles, Model.MoveDraft);
        try
        {
            await Matrix("move-selection", dialog.Content as FrameworkElement);
        }
        finally
        {
            dialog.Hide();
            await closed;
        }

        (dialog, closed) = await Open([group[0]], Model.MoveFiles, Model.MoveDraft);
        try
        {
            if (!Model.MoveDraft.HasShared || Model.MoveDraft.CanSubmit)
                throw new InvalidOperationException(
                    "The shared move did not require its outside owners."
                );
            await Matrix("move-shared", dialog.Content as FrameworkElement);
            Choose(dialog, collision);
            await CaptureLayout();
            if (!Model.MoveDraft.CanSubmit || !dialog.IsPrimaryButtonEnabled)
                throw new InvalidOperationException(
                    "The complete shared scope cannot submit its move."
                );
            await Matrix("move-confirm", dialog.Content as FrameworkElement);
            CaptureInvoke(dialog);
            await CaptureReady(
                Model.MoveDraft,
                () => Model.MoveDraft.HasError || _interaction?.Dialog is null
            );
            if (
                _interaction?.Dialog is null
                || !FolderComparer.Instance.Equals(Model.MoveDraft.Destination, collision)
                || !Model.MoveDraft.IncludeShared
            )
                throw new InvalidOperationException(
                    "The destination ownership refusal lost the dialog choices."
                );
            await CaptureLayout();
            await CaptureUi("files-move-refused-post-submit");
            CheckBytes(sourceFile, sourceHash);
            CheckBytes(collisionFile, collisionHash);
            CheckBytes(unrelated, unrelatedHash);
            outcomes.Add(
                new
                {
                    journey = "destination owned by another torrent",
                    primaryInvoked = true,
                    dialogStayedOpen = true,
                    destinationRetained = true,
                    sharedChoiceRetained = true,
                    message = Model.MoveDraft.Message,
                    sourceHash,
                    collisionHash,
                }
            );
            await Matrix("move-refused");
        }
        finally
        {
            dialog.Hide();
            await closed;
        }

        if (layoutOnly)
        {
            outcomes.Add(
                new
                {
                    journey = "capture scope",
                    pickerExercised = false,
                    scope = "Layout correction captures and one native ownership refusal; no accepted move or deletion. All fixture membership and bytes remain.",
                }
            );
            return;
        }

        (var removal, closed) = await Open([outside], Model.Remove, Model.RemovalDraft);
        try
        {
            CaptureInvoke(removal);
            await closed.WaitAsync(TimeSpan.FromSeconds(20));
        }
        finally
        {
            if (_interaction?.Dialog is not null)
                removal.Hide();
        }
        await CaptureReady(Model, () => !Model.Torrents.Contains(outside));
        CheckBytes(collisionFile, collisionHash);

        (dialog, closed) = await Open([group[0]], Model.MoveFiles, Model.MoveDraft);
        try
        {
            Choose(dialog, collision);
            await CaptureLayout();
            CaptureInvoke(dialog);
            await closed.WaitAsync(TimeSpan.FromSeconds(20));
        }
        finally
        {
            if (_interaction?.Dialog is not null)
            {
                dialog.Hide();
                await closed;
            }
        }
        await CaptureReady(
            Model,
            () =>
                group.All(torrent => !torrent.IsMoving && torrent.ErrorCode == "destination_exists")
        );
        CheckBytes(sourceFile, sourceHash);
        CheckBytes(collisionFile, collisionHash);
        CheckBytes(unrelated, unrelatedHash);
        if (group.Any(torrent => !FolderComparer.Instance.Equals(torrent.SavePath, source)))
            throw new InvalidOperationException(
                "The occupied-file collision changed the source location."
            );
        await Matrix("move-collision");
        (dialog, closed) = await Open([group[0]], Model.MoveFiles, Model.MoveDraft);
        try
        {
            outcomes.Add(
                new
                {
                    journey = "accepted move to an occupied file",
                    primaryInvoked = true,
                    rowError = group[0].ErrorCode,
                    sourceHash,
                    collisionHash,
                    chosenDestination = collision,
                    moveDestination = group[0].MoveDestination,
                    reopenedDestination = Model.MoveDraft.Destination,
                    destinationRetained = FolderComparer.Instance.Equals(
                        Model.MoveDraft.Destination,
                        collision
                    ),
                    scope = "Accepted asynchronous work closes the dialog; a cleared preflight marker requires choosing the folder again.",
                }
            );
            await CapturePage("files-collision-reopen", dialog.Content as FrameworkElement);
            Choose(dialog, destination);
            await CaptureLayout();
            CaptureInvoke(dialog);
            await closed.WaitAsync(TimeSpan.FromSeconds(20));
        }
        finally
        {
            if (_interaction?.Dialog is not null)
            {
                dialog.Hide();
                await closed;
            }
        }
        await CaptureReady(
            Model,
            () =>
                group.All(torrent =>
                    !torrent.IsMoving
                    && torrent.MoveDestination.Length == 0
                    && FolderComparer.Instance.Equals(torrent.SavePath, destination)
                )
        );
        CheckBytes(movedFile, sourceHash);
        CheckBytes(collisionFile, collisionHash);
        CheckBytes(unrelated, unrelatedHash);
        if (File.Exists(sourceFile))
            throw new InvalidOperationException(
                "The completed move left its payload at the source."
            );
        outcomes.Add(
            new
            {
                journey = "normal shared move",
                primaryInvoked = true,
                destination,
                sourceHash,
                sourceRemoved = true,
                groupMoved = group.Length,
                unrelatedHash,
                collisionHash,
            }
        );
        await CapturePage("files-moved");

        (dialog, closed) = await Open([group[0]], Model.Remove, Model.RemovalDraft);
        try
        {
            Model.RemovalDraft.DeleteDownloaded = true;
            if (!Model.RemovalDraft.HasShared || dialog.DefaultButton != ContentDialogButton.Primary)
                throw new InvalidOperationException(
                    "The partial deletion omitted shared-file protection or Delete as default."
                );
            await Matrix("delete-shared-confirm", dialog.Content as FrameworkElement);
            CaptureInvoke(dialog);
            await closed.WaitAsync(TimeSpan.FromSeconds(20));
        }
        finally
        {
            if (_interaction?.Dialog is not null)
            {
                dialog.Hide();
                await closed;
            }
        }
        await CaptureReady(Model, () => !Model.Torrents.Contains(group[0]));
        if (group.Skip(1).Any(torrent => !Model.Torrents.Contains(torrent)))
            throw new InvalidOperationException("The partial deletion removed an outside owner.");
        CheckBytes(movedFile, sourceHash);
        CheckBytes(collisionFile, collisionHash);
        CheckBytes(unrelated, unrelatedHash);
        outcomes.Add(
            new
            {
                journey = "delete one shared owner",
                primaryInvoked = true,
                removed = group[0].TorrentId,
                outsideOwnersRetained = 2,
                sharedBytesRetained = true,
                sourceHash,
                collisionHash,
                unrelatedHash,
            }
        );

        (dialog, closed) = await Open(group.Skip(1).ToArray(), Model.Remove, Model.RemovalDraft);
        try
        {
            Model.RemovalDraft.DeleteDownloaded = true;
            if (Model.RemovalDraft.HasShared || dialog.DefaultButton != ContentDialogButton.Primary)
                throw new InvalidOperationException(
                    "The full deletion scope or Delete as default is incorrect."
                );
            await Matrix("delete-group-confirm", dialog.Content as FrameworkElement);
            CaptureInvoke(dialog);
            await closed.WaitAsync(TimeSpan.FromSeconds(20));
        }
        finally
        {
            if (_interaction?.Dialog is not null)
            {
                dialog.Hide();
                await closed;
            }
        }
        await CaptureReady(Model, () => Model.Torrents.Count == 0);
        var until = DateTime.UtcNow.AddSeconds(20);
        while (File.Exists(movedFile) && DateTime.UtcNow < until)
            await Task.Delay(100);
        if (File.Exists(movedFile))
            throw new InvalidOperationException(
                "The whole group deletion did not remove its payload."
            );
        CheckBytes(collisionFile, collisionHash);
        CheckBytes(unrelated, unrelatedHash);
        outcomes.Add(
            new
            {
                journey = "delete the remaining shared group",
                primaryInvoked = true,
                membershipRemoved = true,
                payloadRemoved = true,
                unrelatedHash,
                collisionHash,
            }
        );
        await CapturePage("files-deleted");
        outcomes.Add(
            new
            {
                journey = "capture scope",
                pickerExercised = false,
                scope = "Real file commands and native primary buttons; destination supplied to the existing owner because system pickers are outside offscreen XAML capture.",
            }
        );
    }

    private static void CheckBytes(string path, string? expected)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var hash = Convert.ToHexString(SHA256.HashData(stream));
        if (!string.Equals(hash, expected, StringComparison.Ordinal))
            throw new InvalidOperationException("The files capture bytes changed: " + path);
    }
}
