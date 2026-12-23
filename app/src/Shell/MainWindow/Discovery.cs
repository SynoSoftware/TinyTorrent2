using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Syno.TinyTorrent.Controls;
using Syno.TinyTorrent.Shared;
using Windows.System;

namespace Syno.TinyTorrent.Shell;

// Disk discovery's window parts: the facts that decide when it asks gozler,
// its Library commands and gozler's install prompt.
public sealed partial class MainWindow
{
    private void ConfigureDiscovery()
    {
        Model.GozlerRequested += async (_, _) => await InstallGozler();
        Activated += (_, args) =>
            Model.Features.SetActive(args.WindowActivationState != WindowActivationState.Deactivated);
        var refresh = new KeyboardAccelerator { Key = VirtualKey.F5 };
        _shortcuts.Add(Model.RefreshDiscovery, refresh);
        AddShortcut(
            refresh,
            () => Run(Model.RefreshDiscovery),
            canInvoke: () => Model.Page == WindowPage.Library
        );
    }

    // Discovery asks gozler only while the person can see Library.
    private void ObserveLibraryShown() =>
        Model.Features.SetLibraryShown(Model.Page == WindowPage.Library && !Model.IsMinimized);

    private bool Discovers => Model.Disk is { State.Status: not DiskStatus.Off };

    // The Library menu's page command, after its file commands.
    private IEnumerable<MenuEntry> DiscoveryMenu()
    {
        if (!Discovers)
            yield break;
        yield return new MenuSeparator();
        yield return new MenuCommand(
            Model.Text.Get("discovery", "refresh"),
            Segoe.FolderSearch,
            Model.RefreshDiscovery
        )
        {
            AccessKey = Model.Text.MenuKey("refresh_files"),
            Shortcut = ShortcutText(Model.RefreshDiscovery),
        };
    }

    // A file that a torrent lists stays in Library by the torrent's own
    // claim, so only a file that no torrent lists offers this. Its folder
    // comes first, then each folder above it, so one choice leaves out a game
    // or a whole drive.
    private MenuSubmenu LeaveOutMenu()
    {
        var folders = new List<string>();
        if (
            Model.Library.Selected is { } selected
            && Model.Library.HasOrigins(selected.Entry.EntryId)
            && Model.Library.Origins.Count == 0
        )
        {
            for (
                var folder = selected.Entry.Folder;
                !string.IsNullOrEmpty(folder);
                folder = Path.GetDirectoryName(folder)
            )
                folders.Add(folder);
        }
        // The toast's Undo and Settings undo the choice, and the files return
        // with their matches, so it asks nothing.
        return new MenuSubmenu(
            Model.Text.Get("discovery", "leave_out"),
            Segoe.CircleOff,
            [
                .. folders.Select(folder => new MenuCommand(
                    folder,
                    Segoe.Folder,
                    new RelayCommand(() => Model.LeaveOut(folder), () => Model.Disk is not null)
                )),
            ]
        )
        {
            AccessKey = Model.Text.MenuKey("leave_out"),
            IsEnabled = folders.Count > 0,
        };
    }

    // The prompt stays open while gozler's setup runs, and closes when gozler
    // is installed. Cancel stops a download, not a running setup. The refresh
    // that follows an update shows whether it worked.
    private async Task InstallGozler()
    {
        var setup = Model.GozlerSetup;
        await Interact(async interaction =>
        {
            setup.Begin();
            var lead = Line(string.Empty);
            AutomationProperties.SetLiveSetting(lead, AutomationLiveSetting.Polite);
            var progress = new ProgressBar { Margin = new Thickness(0, 4, 0, 4) };
            var support = new StackPanel { Spacing = 4 };
            var dialog = new Dialog
            {
                Content = new StackPanel { Spacing = 4, Children = { lead, progress, support } },
                IsMessage = true,
            };
            void ShowProgress()
            {
                var fraction =
                    (setup.Stage as InstallStage.Downloading)?.Progress as WorkProgress.Fraction;
                // A hidden bar would keep animating.
                progress.IsIndeterminate =
                    fraction is null && progress.Visibility == Visibility.Visible;
                if (fraction is not null)
                {
                    progress.Maximum = fraction.Total;
                    progress.Value = fraction.Completed;
                }
            }
            void Show()
            {
                var working = setup.Stage is InstallStage.Downloading or InstallStage.Running;
                progress.Visibility = working ? Visibility.Visible : Visibility.Collapsed;
                ShowProgress();
                lead.Text = Lead(setup);
                support.Children.Clear();
                foreach (var line in Support(setup))
                    support.Children.Add(line);
            }
            void Follow(object? sender, PropertyChangedEventArgs args)
            {
                switch (setup.Stage)
                {
                    case InstallStage.Installed:
                        dialog.Hide();
                        break;
                    // A download reports often, and only its bar changes.
                    case InstallStage.Downloading { Progress: WorkProgress.Fraction }:
                        ShowProgress();
                        break;
                    default:
                        Show();
                        break;
                }
            }
            setup.PropertyChanged += Follow;
            try
            {
                await ShowEditor(interaction, dialog, setup, Show);
            }
            finally
            {
                setup.PropertyChanged -= Follow;
            }
            return true;
        });
    }

    // The one fact that matters at the prompt's stage.
    private string Lead(GozlerSetup setup) =>
        setup.Stage switch
        {
            InstallStage.Downloading => Model.Text.Get("gozler", "downloading"),
            InstallStage.Running => Model.Text.Get("gozler", "running"),
            InstallStage.Failed { Detail: { } detail } => detail,
            InstallStage.Failed { Reason: InstallFailure.NotReleased } => Model.Text.Format(
                "gozler",
                "failure_notreleased",
                Gozler.SetupRelease.ToString(3)
            ),
            InstallStage.Failed failed => Model.Text.Get(
                "gozler",
                "failure_" + failed.Reason.ToString().ToLowerInvariant()
            ),
            _ => Model.Text.Get("gozler", setup.IsUpdate ? "update_body" : "body"),
        };

    // What the lead means for the person: what an installation needs, what
    // comes next, or how to go on after a failure.
    private IEnumerable<TextBlock> Support(GozlerSetup setup)
    {
        string[] keys = setup.Stage switch
        {
            InstallStage.Downloading => ["downloading_next"],
            InstallStage.Running => ["running_next"],
            InstallStage.Failed { Reason: InstallFailure.Damaged } => ["retry_download"],
            InstallStage.Failed failed => ["retry_" + failed.Reason.ToString().ToLowerInvariant()],
            _ when setup.IsUpdate => ["update_permission"],
            _ => ["service", "memory", "permission"],
        };
        var lines = keys.Select(key => SupportLine(Model.Text.Get("gozler", key))).ToArray();
        if (setup.Stage is InstallStage.Failed { Reason: InstallFailure.NotReleased })
        {
            var releases = new Hyperlink { NavigateUri = new Uri(Gozler.Releases) };
            releases.Inlines.Add(new Run { Text = Model.Text.Get("gozler", "releases") });
            lines[0].Inlines.Add(new Run { Text = " " });
            lines[0].Inlines.Add(releases);
        }
        return lines;
    }
}
