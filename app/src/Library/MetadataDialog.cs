using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Syno.TinyTorrent.Controls;
using Syno.TinyTorrent.Shell;
using Windows.Globalization.NumberFormatting;

namespace Syno.TinyTorrent.Library;

// The controls that edit a MetadataDraft and show its search.
internal sealed class MetadataDialog : UserControl
{
    private readonly ComboBox _source;
    private readonly HyperlinkButton _settings = new();
    private readonly ActionButton _fetch = new()
    {
        Glyph = Segoe.Download,
        VerticalAlignment = VerticalAlignment.Bottom,
    };
    private readonly AutoSuggestBox _input;
    private readonly NumberBox _year;
    private readonly FontIcon _broadenedIcon = new()
    {
        FontFamily = Segoe.Font,
        Glyph = Segoe.Search,
        Style = (Style)Application.Current.Resources["TinyTorrentStatusIconStyle"],
        Visibility = Visibility.Collapsed,
    };
    private readonly ListView _results = new()
    {
        ItemTemplate = (DataTemplate)
            Application.Current.Resources["TinyTorrentVideoChoiceTemplate"],
        ItemContainerStyle = (Style)
            Application.Current.Resources["TinyTorrentVideoChoiceItemStyle"],
        MaxHeight = 300,
        SelectionMode = ListViewSelectionMode.Single,
    };
    private readonly InfoBar _error = new()
    {
        Severity = InfoBarSeverity.Error,
        IsClosable = false,
    };
    private readonly ProgressBar _progress = new() { Opacity = 0 };
    private readonly TextBlock _state = new()
    {
        Visibility = Visibility.Collapsed,
        Style = (Style)Application.Current.Resources["TinyTorrentBodyTextStyle"],
    };

    internal MetadataDraft Draft { get; }

    /// <summary>
    /// Raised when the person follows the error's Settings link. The owner
    /// closes the dialog and opens Settings at the target.
    /// </summary>
    internal event EventHandler<SettingTarget>? SettingsRequested;

    internal MetadataDialog(MetadataDraft draft)
    {
        Draft = draft;
        _source = new ComboBox
        {
            ItemsSource = draft.Sources.Select(option => option.Name).ToArray(),
            SelectedIndex = draft.Source is { } source ? draft.Sources.ToList().IndexOf(source) : -1,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        _input = new AutoSuggestBox { Text = draft.Query };
        _year = new NumberBox
        {
            Value = draft.Year ?? double.NaN,
            Minimum = 1000,
            Maximum = 9999,
            MinWidth = 88,
            NumberFormatter = new DecimalFormatter { FractionDigits = 0, IsGrouped = false },
        };
        _error.ActionButton = _settings;
        AutomationProperties.SetAutomationId(_source, "MetadataSource");
        AutomationProperties.SetAutomationId(_input, "MetadataSearch");
        AutomationProperties.SetAutomationId(_year, "MetadataYear");
        AutomationProperties.SetAutomationId(_fetch, "MetadataFetch");
        AutomationProperties.SetAutomationId(_results, "MetadataMatches");
        AutomationProperties.SetLiveSetting(_state, AutomationLiveSetting.Polite);
        AutomationProperties.SetAccessibilityView(_broadenedIcon, AccessibilityView.Raw);
        AutomationProperties.SetAccessibilityView(
            _progress,
            Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw
        );
        var query = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            Children = { _input, _year, _fetch },
        };
        Grid.SetColumn(_year, 1);
        Grid.SetColumn(_fetch, 2);
        var search = new StackPanel { Spacing = 4, Children = { query, _progress } };
        var status = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            Children = { _state, _broadenedIcon },
        };
        Grid.SetColumn(_broadenedIcon, 1);
        Content = new StackPanel
        {
            Spacing = 12,
            MinWidth = 460,
            Children = { _source, search, status, _results, _error },
        };
        _source.SelectionChanged += async (_, _) =>
            await Draft.Choose(
                _source.SelectedIndex >= 0 ? Draft.Sources[_source.SelectedIndex] : null
            );
        _settings.Click += (_, _) => SettingsRequested?.Invoke(this, new(SettingsCategory.Network));
        _fetch.Click += async (_, _) => await Fetch();
        _input.QuerySubmitted += async (_, _) =>
        {
            if (_fetch.IsEnabled)
                await Fetch();
        };
        _input.TextChanged += async (_, args) =>
        {
            if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
                await Edit();
        };
        _year.ValueChanged += async (_, _) => await Edit();
        _results.SelectionChanged += (_, _) => Draft.Choice = _results.SelectedItem as VideoChoice;
        Draft.PropertyChanged += OnDraftChanged;
    }

    private void OnDraftChanged(object? sender, PropertyChangedEventArgs args)
    {
        _results.ItemsSource = Draft.Choices;
        _fetch.IsEnabled = Draft.CanFetch;
        if (string.IsNullOrEmpty(args.PropertyName))
            RefreshText();
    }

    private Task Edit() =>
        Draft.Edit(
            _input.Text,
            double.IsNaN(_year.Value) ? null : (int)Math.Round(_year.Value)
        );

    // AutoSuggestBox reports typing after a short delay, so the draft takes
    // the text as it stands before it searches. The search stops the
    // protection read that the edit starts.
    private Task Fetch()
    {
        _ = Edit();
        return Draft.Find(true);
    }

    internal void RefreshText()
    {
        var text = Draft.Text;
        _source.IsEnabled = _input.IsEnabled = _year.IsEnabled = _results.IsEnabled =
            !Draft.IsPending;
        _source.Header = text.Get("library", "provider");
        AutomationProperties.SetName(_source, text.Get("library", "provider"));
        _settings.Content = text.Get("commands", "settings");
        _settings.Visibility = Draft.NeedsSettings ? Visibility.Visible : Visibility.Collapsed;
        _input.PlaceholderText = text.Get("library", "search_title");
        _input.Header = text.Get("library", "query");
        _year.Header = text.Get("library", "year");
        AutomationProperties.SetName(_year, text.Get("library", "year"));
        ToolTipService.SetToolTip(_year, text.Get("library", "year_tip"));
        AutomationProperties.SetHelpText(_year, text.Get("library", "year_tip"));
        AutomationProperties.SetName(_input, _input.PlaceholderText);
        AutomationProperties.SetName(_results, text.Get("library", "matches"));
        _error.Message = Draft.Message;
        _error.Severity = Draft.IsBlocked ? InfoBarSeverity.Warning : InfoBarSeverity.Error;
        _error.IsOpen = Draft.Message.Length > 0;
        _progress.IsIndeterminate = Draft.IsWorking;
        // Opacity, not Visibility, keeps the bar's space while idle, so the
        // list and buttons stay put when a request starts.
        _progress.Opacity = Draft.IsWorking ? 1 : 0;
        ShowStatus();
        _fetch.Text = Draft.FetchText;
        _fetch.IsEnabled = Draft.CanFetch;
        ToolTipService.SetToolTip(_fetch, Draft.FetchTip);
        AutomationProperties.SetHelpText(_fetch, Draft.FetchTip);
    }

    private void ShowStatus()
    {
        var status = Draft.Status;
        var broadenedTip = Draft.BroadenedTip;
        _broadenedIcon.Visibility = Draft.IsBroadened ? Visibility.Visible : Visibility.Collapsed;
        ToolTipService.SetToolTip(_broadenedIcon, broadenedTip);
        if (_state.Text != status)
        {
            _state.Text = status;
            _state.Visibility = status.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            FrameworkElementAutomationPeer
                .CreatePeerForElement(_state)
                ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
        // A broadened search explains itself; otherwise the line shows its own text.
        Trimming.SetShowsToolTip(_state, !Draft.IsBroadened);
        if (Draft.IsBroadened)
        {
            ToolTipService.SetToolTip(_state, broadenedTip);
        }
        AutomationProperties.SetHelpText(_state, Draft.IsBroadened ? broadenedTip : status);
    }
}
