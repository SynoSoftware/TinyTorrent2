using System.ComponentModel;
using DispatcherQueuePriority = Microsoft.UI.Dispatching.DispatcherQueuePriority;
using Microsoft.UI.System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Syno.TinyTorrent.Controls;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shell;
using Windows.System;
using Windows.UI.ViewManagement;
using ProviderOption = Syno.TinyTorrent.Library.ProviderOption;
using SubtitleSettings = Syno.TinyTorrent.Subtitles.Settings;

namespace Syno.TinyTorrent.Settings;

public sealed partial class SettingsPage : UserControl
{
    private bool _refreshing;
    private IReadOnlyList<ComboBoxItem>? _languageItems;
    // The text that names each language item. The box moves the selected
    // item's content into its own presenter, so the item's Content is null
    // while it is selected.
    private readonly List<TextBlock> _languageNames = [];
    private bool _showAdvanced;
    private bool _visible;
    private bool _canEdit;
    private ThemePicker? _themes;
    private WindowsIntegration? _integration;
    private Scheduler? _scheduler;
    private SpeedLimits? _speedLimits;
    private SpeedLimits? _scheduleLimits;
    private Syno.TinyTorrent.Subtitles.Automatic? _automatic;
    private readonly UISettings _display = new();
    private ThemeSettings? _themeSettings;
    private readonly Motion _motion = new();
    private readonly Motion _pages = new();
    private readonly Dictionary<NavigationViewItem, double> _positions = [];
    private NavigationViewItem? _category;
    private double _indexPosition;
    public Editor Model { get; }
    public MainViewModel Main { get; }
    public event EventHandler<Setting>? FolderRequested;
    public event EventHandler? ProxyRequested;
    internal event EventHandler<SubtitleSupplier>? SupplierRequested;
    internal event EventHandler<ProviderSetup>? KeyRequested;
    internal event EventHandler<DataDownload>? UpdateRequested;
    internal event EventHandler<DataDownload>? DeleteRequested;
    public event EventHandler? ConnectionRequested;
    internal event EventHandler? ResetRequested;
    internal event EventHandler? LayoutChanged;

    public SettingsPage(MainViewModel main)
    {
        _home = new TurnCallback(DispatcherQueue, DispatcherQueuePriority.Normal, RefreshHome);
        Main = main;
        Model = main.Settings;
        InitializeComponent();
        Svg.Fit(Logo);
        Categories.ItemInvoked += OnCategoryInvoked;
        // Keep the overhanging corner marks off the navigation pane and caption.
        Root.SizeChanged += Motion.Clip;
        BodyContent.SizeChanged += Motion.Clip;
        PageHost.SizeChanged += Motion.Clip;
        BodyContent.LayoutUpdated += (_, _) => PositionOutline();
        _outlineTimer.Tick += (_, _) => ClearOutline();
        _pages.Show(PageContent);
        GotFocus += OnFieldFocus;
        PreviewKeyDown += OnFieldKey;
        LostFocus += OnFieldDeparture;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        BindText();
        UpdateDisclosure();
        RefreshSubtitles();
        AlignCategory();
    }

    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        _canEdit = Model.CanEdit;
        Model.TextChanged += OnText;
        Model.PropertyChanged += OnModel;
        Model.Overview.PropertyChanged += OnOverview;
        Main.PropertyChanged += OnMain;
        Main.Library.PropertyChanged += OnProviders;
        _display.TextScaleFactorChanged += OnTextScale;
        _themeSettings = ThemeSettings.CreateForWindowId(
            XamlRoot.ContentIslandEnvironment.AppWindowId
        );
        _themeSettings.Changed += OnThemeChanged;
        RefreshIcons();
        RefreshText();
    }

    private void OnUnloaded(object sender, RoutedEventArgs args) => Release();

    private void Release()
    {
        _visible = false;
        _automatic?.SetVisible(false);
        (SubtitlesContent?.Content as SubtitleSettings)?.SetVisible(false);
        Model.HidePlugins();
        ClearOutline();
        _motion.Stop();
        _pages.Stop();
        Model.TextChanged -= OnText;
        Model.PropertyChanged -= OnModel;
        Model.Overview.PropertyChanged -= OnOverview;
        Main.PropertyChanged -= OnMain;
        Main.Library.PropertyChanged -= OnProviders;
        _display.TextScaleFactorChanged -= OnTextScale;
        if (_themeSettings is { } theme)
        {
            theme.Changed -= OnThemeChanged;
            _themeSettings = null;
        }
    }

    private void OnThemeChanged(ThemeSettings sender, object args) =>
        DispatcherQueue.TryEnqueue(RefreshIcons);

    private void RefreshIcons()
    {
        if (_themeSettings is not { } theme)
            return;
        var size = (double)Categories.Resources["NavigationViewItemOnLeftIconBoxHeight"];
        foreach (
            var (item, glyph, asset) in new[]
            {
                (HomeCategory, Segoe.House, "home"),
                (GeneralCategory, Segoe.Settings, "general"),
                (TransfersCategory, Segoe.ArrowDownUp, "transfers"),
                (LimitsCategory, Segoe.SlidersHorizontal, "limits"),
                (ScheduleCategory, Segoe.CalendarClock, "schedule"),
                (AppearanceCategory, Segoe.Palette, "appearance"),
                (NetworkCategory, Segoe.Network, "network"),
                (PluginsCategory, Segoe.Puzzle, "library"),
                (AdvancedCategory, Segoe.Wrench, "advanced"),
            }
        )
        {
            if (theme.HighContrast)
            {
                item.Icon = new FontIcon
                {
                    FontFamily = Segoe.Font,
                    Glyph = glyph,
                    FontSize = size,
                };
            }
            else
            {
                var icon = new ImageIcon
                {
                    Source = new SvgImageSource(new Uri($"ms-appx:///Assets/Settings/{asset}.svg")),
                    Width = size,
                    Height = size,
                };
                Svg.Fit(icon);
                item.Icon = icon;
            }
            AutomationProperties.SetAccessibilityView(item.Icon, AccessibilityView.Raw);
        }
    }

    private void OnText(object? sender, EventArgs args) => RefreshText();

    private void OnAutomaticDownload(object sender, RoutedEventArgs args)
    {
        var requirement = Main.Library.ChooseAutomaticDownload(AutomaticDownload.IsOn);
        if (requirement == ProviderRequirement.Key && Main.Library.ChosenProvider is { } option)
            KeyRequested?.Invoke(this, new(option, true));
    }

    private void OnProviderKey(object sender, RoutedEventArgs args)
    {
        if (Main.Library.Option is { Access: Access.Key } option)
            KeyRequested?.Invoke(this, new(option, false));
    }

    private void OnProviderInformation(object sender, RoutedEventArgs args)
    {
        if (Main.Library.Option is { } option)
            Disclosure
                .Create(
                    Model.Text,
                    option.Name,
                    Model.Text.Get(option.ProviderId, "consent"),
                    option.Privacy,
                    option.Terms
                )
                .ShowAt(ProviderInformation);
    }

    private void OnResetAll(object sender, RoutedEventArgs args) =>
        ResetRequested?.Invoke(this, EventArgs.Empty);

    private async void OnProtectionReset(object sender, RoutedEventArgs args) =>
        await Main.ResetProtection();

    private void OnMain(object? sender, PropertyChangedEventArgs args)
    {
        if (
            args.PropertyName is nameof(MainViewModel.Page) or nameof(MainViewModel.Subtitles) or ""
        )
        {
            RefreshSubtitles();
        }
    }

    private void OnOverview(object? sender, PropertyChangedEventArgs args) => QueueHome();

    private void OnProviders(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(Main.Library.Providers) or "")
        {
            ShowImdb();
        }
    }

    // The row has nothing to manage until Library attaches.
    private void ShowImdb() => ImdbRow?.Show(Main.Library.Download, Model.Text);

    private void OnTextScale(UISettings sender, object args) =>
        DispatcherQueue.TryEnqueue(AlignCategory);

    private void OnModel(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(Editor.SubtitleCoverage) or "")
        {
            RefreshSubtitleCoverage();
        }
        ObserveRegistration();
    }

    // Showing Settings reads nothing while the engine is not ready, so the
    // first read follows once it is. It follows the change and not each notice,
    // because a read that keeps failing would report itself every second.
    private void ObserveRegistration()
    {
        var ready = Model.CanEdit && !_canEdit;
        _canEdit = Model.CanEdit;
        if (ready && _visible && !Model.Registration.IsKnown)
            _ = Model.Registration.Observe();
    }

    // Built in code, because a template cannot give each item's container its
    // own AutomationId.
    public IReadOnlyList<ComboBoxItem> LanguageItems =>
        _languageItems ??=
        Strings.Languages.Select(language =>
        {
            var name = new TextBlock { Text = Model.Text.LanguageChoice(language) };
            _languageNames.Add(name);
            var flag = new TextBlock
            {
                Text = Flags.Glyph(Strings.FlagRegion(language)),
                FontFamily = Flags.Font,
            };
            AutomationProperties.SetAccessibilityView(flag, AccessibilityView.Raw);
            var item = new ComboBoxItem
            {
                Tag = language.Name,
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    Children = { flag, name },
                },
            };
            AutomationProperties.SetName(item, name.Text);
            AutomationProperties.SetAutomationId(
                item,
                language.Name switch
                {
                    "en" => "EnglishLanguage",
                    "es" => "SpanishLanguage",
                    _ => language.Name + "Language",
                }
            );
            return item;
        }).ToArray();

    // The language items name every other language in the window's language.
    private void ShowLanguageNames()
    {
        var items = LanguageItems;
        for (var i = 0; i < items.Count; i++)
        {
            var name = Model.Text.LanguageChoice(Strings.Languages[i]);
            _languageNames[i].Text = name;
            AutomationProperties.SetName(items[i], name);
        }
        // The bindings build the items before the Appearance panel loads the
        // box, which happens when the person first opens that panel.
        if (Languages is null)
            return;
        // The box keeps the text its item had when it was selected.
        var selected = Languages.SelectedItem;
        Languages.SelectedItem = null;
        Languages.SelectedItem = selected;
    }

    internal void RefreshText()
    {
        BindText();
        RefreshSubtitles();
        RefreshHome();
        AlignCategory();
    }

    private void BindText()
    {
        ShowImdb();
        CityRow?.RefreshText();
        Bindings.Update();
        ShowLanguageNames();
        RefreshAdvancedMode();
        // A ComboBox keeps the text its item had when it was selected, so each
        // choice is selected again after its item texts change.
        foreach (
            var choice in CategoryPanels
                .SelectMany(panel => Elements(panel))
                .OfType<SettingsRow>()
                .Where(row => row.Setting is not null)
                .SelectMany(row => new[] { row.Content, row.UnitSelector })
                .OfType<ComboBox>()
        )
        {
            var item = choice.SelectedItem;
            choice.SelectedItem = null;
            choice.SelectedItem = item;
        }
        RefreshFoldersLink();
        (SubtitlesContent?.Content as SubtitleSettings)?.RefreshText();
        _automatic?.Refresh();
    }

    private async void OnCategory(
        NavigationView sender,
        NavigationViewSelectionChangedEventArgs args
    )
    {
        if (_refreshing || args.SelectedItem is not NavigationViewItem item)
            return;
        var index = Array.IndexOf(CategoryItems, item);
        var target = new SettingTarget(index < 0 ? null : (SettingsCategory)index);
        if (Main.Navigation.Parent is null && item == (_category ?? HomeCategory))
            return;
        _refreshing = true;
        Categories.SelectedItem = Main.Navigation.Parent is { } parent
            ? CategoryItems[(int)parent]
            : _category ?? HomeCategory;
        _refreshing = false;
        if (await Main.Navigation.SelectCategory(target.Category))
            FocusTarget(target);
    }

    private async void OnCategoryInvoked(
        NavigationView sender,
        NavigationViewItemInvokedEventArgs args
    )
    {
        if (args.InvokedItemContainer == AdvancedMode)
        {
            ShowAdvanced(!_showAdvanced);
            return;
        }
        if (args.InvokedItemContainer == ReturnWorkspace)
        {
            Main.ReturnWorkspace.Execute(null);
            return;
        }
        if (
            Main.Navigation.Parent is { } parent
            && args.InvokedItemContainer == CategoryItems[(int)parent]
            && await Main.Navigation.SelectCategory(parent)
        )
            FocusTarget(new(parent));
    }

    // Shows a child page, such as Connection setup, with its parent category
    // selected in the sidebar, or the categories again when `page` is null.
    internal void ShowChild(UserControl? page, bool animate = true)
    {
        ClearOutline();
        if (page is not null)
            ChildContent.Content = page;
        FrameworkElement content = page is null ? PageContent : ChildContent;
        if (!ReferenceEquals(_pages.Current, content))
            _motion.Stop();
        if (animate)
            _pages.Show(content, forward: page is not null);
        else
            _pages.Replace(content);
        _refreshing = true;
        Categories.SelectedItem = Main.Navigation.Parent is { } parent && page is not null
            ? CategoryItems[(int)parent]
            : _category ?? HomeCategory;
        _refreshing = false;
        RefreshSubtitles();
    }

    private void ShowCategory(bool animate = true)
    {
        var next = ReferenceEquals(Categories.SelectedItem, HomeCategory)
            ? null
            : Categories.SelectedItem as NavigationViewItem;
        if (_category == next && CurrentPanel is not null)
        {
            RefreshSubtitles();
            RefreshHome();
            return;
        }
        var previousIndex = _category is null ? -1 : Categories.MenuItems.IndexOf(_category);
        if (_category is { } previous)
            _positions[previous] = Body.VerticalOffset;
        else
            _indexPosition = Body.VerticalOffset;
        _category = next;
        var nextIndex = _category is null ? -1 : Categories.MenuItems.IndexOf(_category);
        if (animate && !_pages.IsActive)
            _motion.Enter(PageContent, forward: nextIndex >= previousIndex, update: UpdateContent);
        else
        {
            _motion.Stop();
            UpdateContent();
        }

        void UpdateContent()
        {
            var content = LoadCategory(out var loaded);
            if (loaded)
            {
                BindText();
                UpdateDisclosure();
            }
            else
                RefreshHome();
            // Only the active category contributes to the restored scroll extent.
            foreach (var panel in CategoryPanels.Append(IndexContent).OfType<FrameworkElement>())
                panel.Visibility = ReferenceEquals(panel, content)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            RefreshSubtitles();
            UpdateLayout();
            AlignCategory();
            var position = _category is { } item
                ? _positions.GetValueOrDefault(item)
                : _indexPosition;
            Body.ChangeView(null, position, null, true);
        }
    }

    private IEnumerable<FrameworkElement> CategoryPanels =>
        new FrameworkElement?[]
        {
            General,
            Transfers,
            Network,
            Limits,
            Appearance,
            Advanced,
            Schedule,
            Plugins,
        }.OfType<FrameworkElement>();

    // The shown category's panel, or Home's, while it is loaded. A category
    // item's Tag is its panel's name.
    private FrameworkElement? CurrentPanel =>
        _category is null
            ? IndexContent
            : CategoryPanels.FirstOrDefault(panel => panel.Name == (string)_category.Tag);

    private FrameworkElement LoadCategory(out bool loaded)
    {
        var existing = CurrentPanel;
        loaded = existing is null;
        if (existing is not null)
        {
            return existing;
        }
        var name = _category is null ? nameof(IndexContent) : (string)_category.Tag;
        var content = (FrameworkElement)FindName(name);
        if (_category is null)
            InitializeHome();
        else if (_category == GeneralCategory)
            IntegrationContent.Content = _integration = new WindowsIntegration(Model);
        else if (_category == AppearanceCategory)
            ThemeContent.Content = _themes = new ThemePicker(Model);
        else if (_category == TransfersCategory)
            AddLink(
                QueueRows,
                "connections",
                () => Model.PeersSummary,
                new(SettingsCategory.Network, "peer_connections"),
                ""
            );
        else if (_category == LimitsCategory)
        {
            _speedLimits = new SpeedLimits(Main);
            _speedLimits.ConnectionRequested += OnConnection;
            SpeedContent.Content = _speedLimits;
            AddLink(
                RelatedLinks,
                "schedule",
                () => Main.ScheduleSummary,
                new(SettingsCategory.Schedule, "weekly_schedule"),
                Syno.Segoe.CalendarClock
            );
            AddLink(
                RelatedLinks,
                "queue",
                () => Model.QueueSummary,
                new(SettingsCategory.Transfers, "queue"),
                Syno.Segoe.ListOrdered
            );
        }
        else if (_category == ScheduleCategory)
        {
            ScheduleContent.Content = _scheduler = new Scheduler(
                Model.Schedule,
                new LimitSelector(Main)
            );
            _scheduleLimits = new SpeedLimits(Main, inline: true);
            _scheduleLimits.ConnectionRequested += OnConnection;
            ScheduleSpeedContent.Content = _scheduleLimits;
        }
        else if (_category == PluginsCategory)
        {
            foreach (var row in new[] { ImdbRow, CityRow })
            {
                row.DownloadRequested += (_, download) => _ = Main.DownloadData(download);
                row.UpdateRequested += (_, download) => UpdateRequested?.Invoke(this, download);
                row.DeleteRequested += (_, download) => DeleteRequested?.Invoke(this, download);
            }
            CityRow.Show(Main.Geolocation.Download, Model.Text);
            RefreshFoldersLink();
            var subtitles = new SubtitleSettings(
                Model.Text,
                Main.Features.EnsureSubtitles,
                ReportSubtitles
            );
            subtitles.SupplierRequested += (_, supplier) =>
                SupplierRequested?.Invoke(this, supplier);
            SubtitlesContent.Content = subtitles;
        }
        return content;
    }

    private void ReportSubtitles(Exception error, string title) =>
        Main.Notifications.Report(error, title, null, null);

    internal void ShowAdvanced(bool show)
    {
        if (_showAdvanced == show)
            return;
        _showAdvanced = show;
        if (!show)
            _ = Model.DepartFields();
        RefreshAdvancedMode();
        UpdateDisclosure();
        RefreshSubtitles();
        AlignCategory();
    }

    private void RefreshAdvancedMode()
    {
        AdvancedModeIcon.Glyph = _showAdvanced ? Segoe.SquareCheck : Segoe.Square;
        AutomationProperties.SetItemStatus(
            AdvancedMode,
            _showAdvanced ? Model.OnText : Model.OffText
        );
    }

    private void UpdateDisclosure()
    {
        AdvancedCategory.Visibility = _showAdvanced ? Visibility.Visible : Visibility.Collapsed;
        if (DatabaseSummary is not null)
        {
            DatabaseSummary.Visibility = _showAdvanced ? Visibility.Visible : Visibility.Collapsed;
            if (!_showAdvanced)
                DatabaseSummary.IsExpanded = false;
        }
        foreach (var panel in CategoryPanels)
        foreach (var element in Elements(panel))
            if (element is SettingsRow { IsAdvanced: true } or SettingsSection { IsAdvanced: true })
                element.Visibility = _showAdvanced ? Visibility.Visible : Visibility.Collapsed;
        if (!_showAdvanced && ReferenceEquals(Categories.SelectedItem, AdvancedCategory))
            _ = Main.Navigation.SelectCategory(Main.SettingsHome);
        RefreshHome();
    }

    private void AlignCategory()
    {
        LayoutChanged?.Invoke(this, EventArgs.Empty);
        if (_category is null || CurrentPanel is not { } panel)
        {
            return;
        }
        var sections = Elements(panel, visible: true)
            .OfType<SettingsSection>()
            .Select(section => Elements(section, visible: true).OfType<SettingsRow>().ToArray())
            .ToArray();
        // One unit width for the whole category, so boxes with units end at
        // one edge in every card.
        var width = 0d;
        foreach (
            var unit in sections
                .SelectMany(rows => rows)
                .Select(row => row.Unit)
                .Where(unit => unit.Length > 0)
                .Distinct()
        )
        {
            var label = new TextBlock
            {
                Text = unit,
                Style = (Style)Application.Current.Resources["TinyTorrentBodyTextStyle"],
            };
            label.Measure(
                new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity)
            );
            width = Math.Max(width, label.DesiredSize.Width);
        }
        foreach (var rows in sections)
        {
            var hasUnits = rows.Any(row => row.Unit.Length > 0);
            foreach (var row in rows)
                row.Align(hasUnits ? width : 0);
        }
    }

    private static IEnumerable<FrameworkElement> Elements(
        FrameworkElement element,
        bool visible = false
    )
    {
        if (visible && element.Visibility != Visibility.Visible)
            yield break;
        yield return element;
        var children = element switch
        {
            // A panel whose children are presenters, so the walk reads the
            // columns they present.
            FieldColumns columns => new[]
            {
                columns.Primary,
                columns.Secondary,
            }.OfType<FrameworkElement>(),
            Panel panel => panel.Children.OfType<FrameworkElement>(),
            Border border => new[] { border.Child }.OfType<FrameworkElement>(),
            SettingsRow row => new[]
            {
                row.Content,
                row.Detail,
                row.UnitSelector,
            }.OfType<FrameworkElement>(),
            ContentControl control => new[] { control.Content }.OfType<FrameworkElement>(),
            UserControl control => new[] { control.Content }.OfType<FrameworkElement>(),
            _ => [],
        };
        foreach (var child in children)
        foreach (var descendant in Elements(child, visible))
            yield return descendant;
    }

    private void OnConnection(object? sender, EventArgs args) =>
        ConnectionRequested?.Invoke(this, EventArgs.Empty);

    private SpeedLimits? CurrentProfiles =>
        _category == ScheduleCategory ? _scheduleLimits : _speedLimits;

    internal void FocusConnection() => CurrentProfiles?.FocusConnection();

    // In SettingsCategory order.
    private NavigationViewItem[] CategoryItems =>
        [
            GeneralCategory,
            TransfersCategory,
            NetworkCategory,
            LimitsCategory,
            AppearanceCategory,
            AdvancedCategory,
            ScheduleCategory,
            PluginsCategory,
        ];

    public static bool IsHome(SettingsCategory? category) => category is null;

    public static bool IsCategory(SettingsCategory? selected, SettingsCategory category) => selected == category;

    public static bool IsSelected(string selected, string value) => selected == value;

    internal SettingsCategory? Category
    {
        get
        {
            var index = Array.IndexOf(CategoryItems, Categories.SelectedItem);
            return index >= 0 ? (SettingsCategory)index : null;
        }
    }

    internal async Task Open(SettingTarget target)
    {
        if (await Main.Navigation.Navigate(target))
            FocusTarget(target);
    }

    internal void Navigate(SettingTarget target, bool animate = true)
    {
        ClearOutline();
        if (target.Category is not { } category)
        {
            _refreshing = true;
            Categories.SelectedItem = HomeCategory;
            _refreshing = false;
            ShowCategory(animate);
            return;
        }
        if (category == SettingsCategory.Advanced)
            ShowAdvanced(true);
        _refreshing = true;
        Categories.SelectedItem = CategoryItems[(int)category];
        _refreshing = false;
        ShowCategory(animate);
    }

    private void FocusTarget(SettingTarget target)
    {
        Reveal(target);
        DispatcherQueue.TryEnqueue(
            Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
            () =>
            {
                if (
                    Main.Navigation.Current != WindowPage.Settings
                    || Main.Navigation.Settings != target
                )
                    return;
                UpdateLayout();
                if (target.Category is null || target.Name is null)
                {
                    PageHeader.FocusHeading(FocusState.Programmatic);
                    return;
                }
                if (FindControl(target.Name) is { } control)
                    ShowDestination(control);
            }
        );
    }

    private void Reveal(SettingTarget target)
    {
        if (target.Name is not { } name || FindControl(name) is not { } control)
            return;
        var groups = CategoryPanels.SelectMany(panel => Elements(panel)).ToArray();
        foreach (var element in groups)
        {
            if (!Elements(element).Contains(control))
                continue;
            if (element is SettingsSection section)
            {
                if (section.IsAdvanced)
                    ShowAdvanced(true);
                section.IsExpanded = true;
            }
            else if (element is SettingsRow { IsAdvanced: true })
                ShowAdvanced(true);
            else if (element is Expander expander)
                expander.IsExpanded = true;
        }
    }

    private Control? FindControl(string settingName) =>
        settingName switch
        {
            "patterns" when !Model.Exclude.IsOn => FindControl("exclude"),
            "queue" => QueueSection,
            "weekly_schedule" => _scheduler?.Map,
            "add_period" when _scheduler?.Model.FollowsSchedule != true => _scheduler?.Selector,
            "add_period" => _scheduler?.Add,
            "seeding" => SeedingSection,
            "adding" => AddingSection,
            "download_locations" => DownloadsSection,
            "windows_integration" => _integration?.Section,
            "notifications" => NotificationsSection,
            "power" => PowerSection,
            "dialogs" => ConfirmationsSection,
            "startup_closing" => LifecycleSection,
            "watched_folder" => WatchedSection,
            "peer_connections" => PeersSection,
            "peer_discovery" => DiscoverySection,
            "incoming_connections" => IncomingSection,
            "connection_encryption" => EncryptionSection,
            "bandwidth_accounting" => AccountingSection,
            "start_signin" => _integration?.Field("start_signin"),
            "limit_mode" => _category == ScheduleCategory
                ? _scheduler?.Selector
                : _speedLimits?.Selector,
            "download_limit"
            or "upload_limit"
            or "alternative_download_limit"
            or "alternative_upload_limit" => CurrentProfiles?.Field(settingName),
            "open_defaults" => _integration?.Field("open_defaults"),
            "settings_index" => IndexSwitch,
            "network_interface" => Adapters,
            "proxy" => ProxyEdit,
            "connection_setup" => CurrentProfiles?.Field("connection_setup"),
            "encryption" => EncryptionChoices,
            "language" => Languages,
            "theme" => _themes?.Choices,
            "media_discovery" => MediaSwitch,
            "library_folders" => FoldersLink,
            "video_provider" => ProviderChoice,
            "video_information" => AutomaticDownload,
            "subtitle_automatic"
            or "subtitle_extras"
            or "subtitle_supplier"
            or "subtitle_languages"
            or "subtitle_batch"
            or "subtitle_scan" => (SubtitlesContent?.Content as SubtitleSettings)?.Field(
                settingName
            ),
            // The first control in the setting's row, which is its editor.
            _ => CategoryPanels
                .SelectMany(panel => Elements(panel))
                .OfType<SettingsRow>()
                .Where(row => row.Setting?.Name == settingName)
                .SelectMany(row => Elements(row).Skip(1))
                .OfType<Control>()
                .FirstOrDefault(),
        };

    private string SlowDescription(bool enabled, string key) =>
        Model.Text.Get("settings", enabled ? key : "enable_slow");

    private void OnIndexSwitch(object sender, RoutedEventArgs args) =>
        Main.ShowsSettingsIndex = IndexSwitch.IsOn;

    private async void OnEncryption(object sender, SelectionChangedEventArgs args)
    {
        if (EncryptionChoices.SelectedItem is FrameworkElement { Tag: string value })
            await Model.Encryption.Select(value);
    }

    private async void OnAdapter(object sender, SelectionChangedEventArgs args)
    {
        if (Adapters.SelectedItem is AdapterChoice choice)
            await Model.Adapter.Select(choice.AdapterId);
    }

    private void OnProvider(object sender, SelectionChangedEventArgs args) =>
        Main.Library.ChooseProvider(ProviderChoice.SelectedIndex);

    private void OnLanguage(object sender, SelectionChangedEventArgs args)
    {
        // The binding selects the chosen language, which is no new choice.
        if (Languages.SelectedValue is string language && language != Model.ChosenLanguage)
            Model.SelectLanguage(language);
    }

    private void OnFolder(object? sender, Setting setting) =>
        FolderRequested?.Invoke(this, setting);

    private void OnProxy(object sender, RoutedEventArgs args) =>
        ProxyRequested?.Invoke(this, EventArgs.Empty);

    private static SettingsRow? RowOf(DependencyObject element)
    {
        for (
            var current = element;
            current is not null;
            current = VisualTreeHelper.GetParent(current)
        )
            if (current is SettingsRow row)
                return row;
        return null;
    }

    // Text fields of every setting row, including the speed limit rows, save
    // through the handlers below. Composition starts only in a focused field,
    // so a field is watched from its first focus.
    private void OnFieldFocus(object sender, RoutedEventArgs args)
    {
        if (args.OriginalSource is TextBox editor && RowOf(editor)?.Setting is not null)
        {
            TextEditor.FollowComposition(editor);
        }
    }

    private async void OnFieldKey(object sender, KeyRoutedEventArgs args)
    {
        if (
            args.OriginalSource is not TextBox editor
            || TextEditor.IsComposing(editor)
            || RowOf(editor)?.Setting is not { } setting
        )
            return;
        if (args.Key == VirtualKey.Escape)
        {
            args.Handled = true;
            setting.Cancel();
            editor.Text = setting.Input;
        }
        else if (args.Key == VirtualKey.Enter && !editor.AcceptsReturn)
        {
            args.Handled = true;
            setting.Input = editor.Text;
            await setting.Commit();
        }
    }

    // Focus on the row's browse button or unit selector stays with the field.
    // Focus outside Settings leaves the draft for Settings to save on leaving.
    private void OnFieldDeparture(object sender, RoutedEventArgs args)
    {
        if (
            args.OriginalSource is not TextBox editor
            || TextEditor.IsComposing(editor)
            || RowOf(editor) is not { Setting: { } setting } row
        )
            return;
        var focused = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
        if (VisualTree.Contains(row, focused) || !VisualTree.Contains(this, focused))
        {
            return;
        }
        setting.Input = editor.Text;
        _ = setting.Depart();
    }
}

internal sealed record ProviderSetup(ProviderOption Provider, bool EnableAutomaticDownload);
