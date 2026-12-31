using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Automation;
using Syno.TinyTorrent.Controls;
using Syno.TinyTorrent.Library;
using Syno.TinyTorrent.Shared;
using Windows.System;
using LibraryBrowser = Syno.TinyTorrent.Library.Browser;

namespace Syno.TinyTorrent.Shell;

public sealed partial class MainWindow
{
    private LibraryTable? _libraryTable;
    private CancellationTokenSource? _associationRead;
    private CancellationTokenSource? _originsRead;
    private MenuFlyout? _libraryMenu;

    private void ConfigureLibrary()
    {
        Model.Library.ShowsFacets = Model.IsFilterOpen;
        Model.Library.CommandFailed += (_, error) => Model.Notifications.Report(error);
        Model.Library.BatchLimited += (_, files) => Model.Notifications.ShowSearchLimit(files);
        // A submenu has no command, so the menu bar's Fetch metadata follows it here.
        Model.Library.FetchMetadata.CanExecuteChanged += (_, _) =>
        {
            if (Model.Page == WindowPage.Library)
                QueueMenus();
        };
        Model.Library.PropertyChanged += (_, args) =>
        {
            ObserveStatus();
            if (args.PropertyName == nameof(LibraryBrowser.Selected))
                UpdateAssociation();
            if (
                Model.Page == WindowPage.Library
                && args.PropertyName
                    is nameof(LibraryBrowser.Facets)
                        or nameof(LibraryBrowser.Filters)
                        or nameof(LibraryBrowser.Configuration)
                        or ""
            )
                RefreshLibraryFilters();
            // A right-click opens the menu before the torrents of its file are
            // read. They change only what two entries offer, so no entry moves.
            if (
                args.PropertyName == nameof(LibraryBrowser.Origins)
                && _libraryMenu is { IsOpen: true } menu
            )
            {
                MenuItems.Fill(menu.Items, LibraryContextEntries(), Model.Text);
            }
            if (
                Model.Page == WindowPage.Library
                && args.PropertyName
                    is nameof(LibraryBrowser.Origins)
                        or nameof(LibraryBrowser.Selection)
                        or nameof(LibraryBrowser.Selected)
                        or nameof(LibraryBrowser.IsAvailable)
                        or nameof(LibraryBrowser.CanShowTorrent)
                        or nameof(LibraryBrowser.Providers)
                        or nameof(LibraryBrowser.Configuration)
            )
                QueueMenus();
        };
        Model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainViewModel.IsFilterOpen))
                Model.Library.ShowsFacets = Model.IsFilterOpen;
            if (args.PropertyName == nameof(MainViewModel.IsClosing) && Model.IsClosing)
                _associationRead?.Cancel();
        };
        Model.Library.OpenRequested += async (_, row) =>
        {
            var path = row.Entry.Path;
            Model.Library.Opened(row, path, await OpenPath(path));
        };
        Model.Library.FolderRequested += (_, path) => Open(new(path));
        Model.Library.TorrentRequested += async (_, origin) =>
        {
            if (
                Model.Torrents.FirstOrDefault(torrent => torrent.TorrentId == origin.OriginId)
                is not { } torrent
            )
                return;
            if (!await RevealTorrents([torrent], keepsBack: true))
                return;
            Model.OpenInspector();
            (InspectorContent.Content as InspectorPane)?.RevealFile(origin.FileIndex);
        };
        Model.Library.SettingsRequested += async (_, _) =>
            await ShowSettings(new(SettingsCategory.Plugins, "video_provider"));
        Model.LibraryRequested += async (_, _) =>
        {
            if (await Model.Navigation.Navigate(WindowPage.Library))
                FocusPage();
        };
        Model.Library.FetchMetadataRequested += async (_, source) =>
        {
            if (Model.Library.Selection.Items.Count == 1 && Model.Library.Selected is { } selected)
                await FetchMetadata(
                    new MetadataDialog(new MetadataDraft(Model.Library, selected.Entry, source))
                );
            else
                await FetchBatch(source);
        };
        Model.SubtitlesRequested += async (_, videos) =>
        {
            if (videos is [var video])
                await ChooseSubtitle(video);
            else
                await DownloadSubtitles(videos.Select(entry => entry.EntryId).ToHashSet());
        };
        AddShortcut(
            new KeyboardAccelerator
            {
                Key = VirtualKey.Number1,
                Modifiers = VirtualKeyModifiers.Control,
            },
            Model.ShowTorrents
        );
        AddShortcut(
            new KeyboardAccelerator
            {
                Key = VirtualKey.Number2,
                Modifiers = VirtualKeyModifiers.Control,
            },
            Model.ShowLibrary
        );
        ConfigureDiscovery();
    }

    private WindowPage NavigationPage => Model.Navigation.Workspace;

    // Creates the Library view on its first visit, and reads the selected
    // file's association only while Library shows.
    private void UpdateLibraryPage()
    {
        ObserveLibraryShown();
        if (Model.Page != WindowPage.Library)
        {
            _associationRead?.Cancel();
            return;
        }
        if (_libraryTable is null)
        {
            _libraryTable = new LibraryTable(Model.Library);
            if (_placement?.LibraryLayouts is { } layouts)
                _libraryTable.RestoreLayouts(layouts);
            _libraryTable.ItemContextRequested += (_, args) =>
            {
                _libraryMenu = LibraryContextMenu();
                _libraryMenu.ShowAt(
                    args.Target,
                    new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions
                    {
                        Position = args.Position,
                    }
                );
            };
            LibraryContent.Content = _libraryTable;
        }
        UpdateAssociation();
        RefreshLibraryFilters();
    }

    private void RefreshNavigation()
    {
        var page = NavigationPage;
        TorrentsFace.Visibility = page == WindowPage.Torrents ? Visibility.Visible : Visibility.Collapsed;
        LibraryFace.Visibility = page == WindowPage.Library ? Visibility.Visible : Visibility.Collapsed;
        WorkspaceName.Text = page switch
        {
            WindowPage.Library => Model.Text.Get("library", "title"),
            _ => Model.Text.Get("window", "torrents"),
        };
        AutomationProperties.SetName(WorkspacePicker, WorkspaceName.Text);
        ToolTipService.SetToolTip(WorkspacePicker, Model.Text.Get("chrome", "workspace"));
    }

    private async void UpdateAssociation()
    {
        _associationRead?.Cancel();
        if (
            Model.Page != WindowPage.Library
            || Model.Library.Selected is not { } selected
            || !Model.IsConnected
        )
            return;
        var path = selected.Entry.Path;
        using var cancellation = new CancellationTokenSource();
        _associationRead = cancellation;
        try
        {
            var association = await ReadAssociation(Path.GetExtension(path), cancellation.Token);
            if (
                !cancellation.IsCancellationRequested
                && Model.IsConnected
                && ReferenceEquals(selected, Model.Library.Selected)
                && selected.Entry.Path == path
            )
                Model.Library.Associate(association);
        }
        catch (OperationCanceledException)
        {
            System.Diagnostics.Debug.WriteLine("Library file association read cancelled.");
        }
        catch (Exception error)
        {
            System.Diagnostics.Debug.WriteLine("File association: " + error.GetType().Name);
        }
        finally
        {
            if (ReferenceEquals(_associationRead, cancellation))
                _associationRead = null;
        }
    }

    // Reads the torrents that list the selected file, which Show in Torrents in
    // the Library menu needs. Only an open inspector reads them otherwise.
    private async void ReadOrigins()
    {
        _originsRead?.Cancel();
        if (
            Model.Page != WindowPage.Library
            || Model.Library.Selected is not { } selected
            || Model.Library.HasOrigins(selected.Entry.EntryId)
        )
            return;
        using var cancellation = new CancellationTokenSource();
        _originsRead = cancellation;
        try
        {
            var origins = await Model.Library.ReadOrigins(selected.Entry.EntryId, cancellation.Token);
            if (!cancellation.IsCancellationRequested)
                Model.Library.ApplyOrigins(selected.Entry.EntryId, origins);
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            Model.Library.ReportCommand(error);
        }
        finally
        {
            if (ReferenceEquals(_originsRead, cancellation))
                _originsRead = null;
        }
    }

    private MenuFlyout LibraryContextMenu() =>
        MenuItems.Flyout(LibraryContextEntries, () => Model.Text);

    private IReadOnlyList<MenuEntry> LibraryContextEntries() =>
        (MenuEntry[])[
            new MenuHeading(
                Model.Library.Selected?.Title
                    ?? Model.Text.Format(
                        "window",
                        "selected",
                        Model.Library.Selection.Items.Count
                    ),
                Syno.Segoe.ListChecks
            ),
            .. LibraryMenu(),
        ];

    private IEnumerable<MenuEntry> LibraryMenu() =>
        (MenuEntry[])[
            Command("open", Model.Library.Open, Syno.Segoe.Play),
            Command("open_folder", Model.Library.OpenFolder, Syno.Segoe.FolderOpen),
            Command("properties", Model.Library.Properties, Syno.Segoe.Info),
            OriginActions.Create(Model.Library),
            .. MetadataActions.Menu(Model.Library, Model.DownloadSubtitles),
            .. (Discovers ? [LeaveOutMenu()] : Array.Empty<MenuEntry>()),
        ];

    private IEnumerable<MenuEntry> LibraryViewMenu()
    {
        yield return new MenuSeparator();
        foreach (var configuration in Enum.GetValues<LibraryConfiguration>())
            yield return new MenuChoice(
                Model.Text.Get(configuration),
                LibraryBrowser.Glyph(configuration),
                Model.Library.Configuration == configuration,
                new RelayCommand(() => Model.Library.Configuration = configuration, () => true)
            )
            {
                AccessKey = Model.Text.MenuKey(configuration.ToString().ToLowerInvariant()),
                Group = "LibraryConfiguration",
            };
    }

    private Task ShowKey(ProviderOption option, bool enableAutomaticDownload = false)
    {
        var library = Model.Library;
        return ShowAccount(
            new AccountDialog(
                Model.Text,
                option.Name,
                option.Access,
                option.HasBuiltInKey,
                library.Key(option.ProviderId),
                async input =>
                {
                    await library.SaveKey(option.ProviderId, input);
                    if (enableAutomaticDownload)
                    {
                        await library.EnableAutomaticDownload(option.ProviderId);
                    }
                }
            )
        );
    }

    private async Task FetchBatch(ProviderOption source)
    {
        try
        {
            var entries = Model
                .Library.Selection.Items.Cast<LibraryRow>()
                .Select(row => row.Entry)
                .ToArray();
            var plan = await Model.Library.Plan(entries, source, CancellationToken.None);
            var videos = entries
                .Where(entry => entry.Kind == FileKind.Video)
                .DistinctBy(entry => entry.EntryId)
                .Count();
            var content = new Library.BatchDialog(Model.Library, source, plan, videos);
            await Interact(async interaction =>
            {
                var dialog = new Dialog { Content = content };
                await ShowEditor(interaction, dialog, content, content.RefreshText);
                return true;
            });
        }
        catch (Exception error)
        {
            Model.Notifications.Report(error);
        }
    }

    private async Task FetchMetadata(MetadataDialog content)
    {
        SettingTarget? settings = null;
        await Interact(async interaction =>
        {
            interaction.Restore = () => FetchMetadata(content);
            var dialog = new Dialog { Content = content };
            dialog.Opened += async (_, _) =>
            {
                if (!content.Draft.HasDraft)
                    await content.Draft.Find();
            };
            void OpenSettings(object? sender, SettingTarget target)
            {
                settings = target;
                dialog.Hide();
            }
            content.SettingsRequested += OpenSettings;
            try
            {
                await ShowEditor(
                    interaction,
                    dialog,
                    content.Draft,
                    content.RefreshText,
                    async () =>
                    {
                        if (!await content.Draft.Submit())
                            return false;
                        Model.Notifications.Announce(Model.Text.Get("library", "metadata_saved"));
                        return true;
                    }
                );
            }
            finally
            {
                content.SettingsRequested -= OpenSettings;
            }
            return true;
        });
        // Settings opens after the dialog has closed, because navigation is
        // refused while a dialog is open.
        if (settings is { } target)
            await ShowSettings(target);
    }

    private void RefreshLibraryFilters()
    {
        LibraryFilters.IsEnabled = Model.Library.FacetsConfiguration == Model.Library.Configuration;
        if (!Model.IsFilterOpen || !LibraryFilters.IsEnabled)
            return;
        if (LibraryFilters.Content is not StackPanel panel)
        {
            panel = new StackPanel { Spacing = Fluent.Size120 };
            LibraryFilters.Content = panel;
        }
        var rows = panel.Children.OfType<Grid>().ToDictionary(row => (string)row.Tag);
        var headings = panel
            .Children.OfType<TextBlock>()
            .ToDictionary(heading => (string)heading.Tag);
        _refreshingFilters = true;
        try
        {
            var position = 0;
            string? previousGroup = null;
            foreach (var section in Model.Library.Facets.GroupBy(facet => facet.Section))
            {
                var group = section.Key switch
                {
                    "resolution" or "subtitles" => "playback_filters",
                    "metadata" => "organisation_filters",
                    "kind" or "size" or "modified" => "file_filters",
                    _ => "content_filters",
                };
                if (group != previousGroup)
                {
                    if (!headings.TryGetValue(group, out var title))
                        title = new TextBlock
                        {
                            Tag = group,
                            Style = (Style)
                                Application.Current.Resources["TinyTorrentGroupTitleTextStyle"],
                        };
                    title.Text = Model.Text.Get("library", group);
                    title.Margin = new Thickness(0, position == 0 ? 0 : 8, 0, 0);
                    Place(title);
                    previousGroup = group;
                }
                if (!rows.TryGetValue(section.Key, out var row))
                {
                    var icon = new FontIcon
                    {
                        FontFamily = Segoe.Font,
                        Glyph = section.Key switch
                        {
                            "type" => Segoe.Clapperboard,
                            "genres" => Segoe.Tags,
                            "year" or "modified" => Segoe.Calendar,
                            "series" => Segoe.Tv,
                            "season" => Segoe.ListOrdered,
                            "artist" => Segoe.Users,
                            "album" => Segoe.Disc,
                            "size" => Segoe.HardDrive,
                            "resolution" => Segoe.Monitor,
                            "subtitles" => Segoe.Captions,
                            "metadata" => Segoe.FileSearch,
                            _ => Segoe.File,
                        },
                        Style = (Style)Application.Current.Resources["TinyTorrentStatusIconStyle"],
                    };
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(
                        icon,
                        Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw
                    );
                    var label = new TextBlock
                    {
                        Style = (Style)Application.Current.Resources["TinyTorrentBodyTextStyle"],
                    };
                    Trimming.SetShowsToolTip(label, true);
                    var selector = new ComboBox
                    {
                        Tag = section.Key,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        MinWidth = 0,
                    };
                    row = new Grid
                    {
                        Tag = section.Key,
                        ColumnSpacing = Fluent.Size80,
                        ColumnDefinitions =
                        {
                            new ColumnDefinition { Width = GridLength.Auto },
                            new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                            new ColumnDefinition { Width = new GridLength(1.5, GridUnitType.Star) },
                        },
                        Children = { icon, label, selector },
                    };
                    Grid.SetColumn(label, 1);
                    Grid.SetColumn(selector, 2);
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(
                        selector,
                        "LibraryFilter-" + section.Key
                    );
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetLabeledBy(selector, label);
                    selector.Items.Add(new ComboBoxItem());
                    selector.SelectionChanged += (_, _) =>
                    {
                        if (!_refreshingFilters && LibraryFilters.IsEnabled)
                            Model.Library.Filter(
                                section.Key,
                                (selector.SelectedItem as ComboBoxItem)?.Tag as string
                            );
                    };
                }
                var choices = (ComboBox)row.Children[2];
                var heading = (TextBlock)row.Children[1];
                heading.Text = Model.Text.Get("library", section.Key);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(choices, heading.Text);
                var existing = choices
                    .Items.OfType<ComboBoxItem>()
                    .Where(item => item.Tag is string)
                    .ToDictionary(item => (string)item.Tag);
                var all = (ComboBoxItem)choices.Items[0];
                all.Content = Model.Text.Get("filters", "all");
                var items = new List<ComboBoxItem> { all };
                var selected = all;
                foreach (var facet in section)
                {
                    if (!existing.TryGetValue(facet.Value, out var item))
                        item = new ComboBoxItem { Tag = facet.Value };
                    var label =
                        facet.Section == "series"
                            ? facet.Label ?? Model.Text.Get("library", "series")
                            : Model.Library.FilterText(facet.Section, facet.Value);
                    item.Content = Model.Text.Format("filters", "count", label, facet.Count);
                    items.Add(item);
                    if (Model.Library.Filters.GetValueOrDefault(section.Key) == facet.Value)
                        selected = item;
                }
                // WinUI throws ArgumentException when an item it still has
                // selected is removed, which happens when a filter is cleared
                // outside this box and its value has no files left.
                if (!choices.Items.SequenceEqual(items))
                    choices.SelectedItem = null;
                for (var index = 0; index < items.Count; index++)
                {
                    if (
                        index < choices.Items.Count
                        && ReferenceEquals(choices.Items[index], items[index])
                    )
                        continue;
                    if (items[index].Tag is string value && existing.ContainsKey(value))
                        choices.Items.Remove(items[index]);
                    choices.Items.Insert(index, items[index]);
                }
                while (choices.Items.Count > items.Count)
                    choices.Items.RemoveAt(choices.Items.Count - 1);
                choices.SelectedItem = selected;
                var tip =
                    section.Key == "subtitles"
                        ? Model.Text.Get("library", "subtitle_filter_tip")
                        : selected.Content;
                // The box shows its choice; only the subtitles filter has more to say.
                ToolTipService.SetToolTip(choices, section.Key == "subtitles" ? tip : null);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(
                    choices,
                    tip?.ToString() ?? string.Empty
                );
                Place(row);
            }
            while (panel.Children.Count > position)
                panel.Children.RemoveAt(panel.Children.Count - 1);

            void Place(UIElement element)
            {
                if (
                    position >= panel.Children.Count
                    || !ReferenceEquals(panel.Children[position], element)
                )
                {
                    panel.Children.Remove(element);
                    panel.Children.Insert(position, element);
                }
                position++;
            }
        }
        finally
        {
            _refreshingFilters = false;
        }
    }
}
