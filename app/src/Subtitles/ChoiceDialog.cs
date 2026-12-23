using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Syno.TinyTorrent.Subtitles;

// The controls that edit a ChoiceDraft and show its search.
internal sealed class ChoiceDialog : UserControl
{
    private readonly ComboBox _language;
    private readonly ListView _results = new()
    {
        ItemTemplate = (DataTemplate)
            Application.Current.Resources["TinyTorrentSubtitleChoiceTemplate"],
        MaxHeight = 300,
        SelectionMode = ListViewSelectionMode.Single,
    };
    private readonly TextBlock _state = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _description = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ProgressBar _progress = new();
    private readonly InfoBar _error = new()
    {
        Severity = InfoBarSeverity.Error,
        IsClosable = false,
    };

    internal ChoiceDraft Draft { get; }

    internal ChoiceDialog(ChoiceDraft draft)
    {
        Draft = draft;
        _language = new ComboBox
        {
            ItemsSource = draft
                .Languages.Select(tag => new ComboBoxItem
                {
                    Tag = tag,
                    Content = draft.Text.LanguageName(tag),
                })
                .ToArray(),
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            // One wanted language needs no choice.
            Visibility = draft.Languages.Length > 1 ? Visibility.Visible : Visibility.Collapsed,
        };
        AutomationProperties.SetAutomationId(_language, "SubtitleChoiceLanguage");
        AutomationProperties.SetAutomationId(_results, "SubtitleChoices");
        AutomationProperties.SetLiveSetting(_state, AutomationLiveSetting.Polite);
        _state.Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"];
        Content = new StackPanel
        {
            Spacing = 12,
            Children = { _language, _state, _description, _progress, _results, _error },
        };
        _language.SelectionChanged += async (_, _) =>
        {
            if (_language.SelectedItem is ComboBoxItem { Tag: string language })
                await Draft.Choose(language);
        };
        _results.SelectionChanged += (_, _) =>
            Draft.Choice = _results.SelectedItem as SubtitleCandidate;
        Draft.PropertyChanged += OnDraftChanged;
    }

    private void OnDraftChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (string.IsNullOrEmpty(args.PropertyName))
            RefreshText();
    }

    internal void RefreshText()
    {
        var text = Draft.Text;
        foreach (var item in _language.Items.OfType<ComboBoxItem>())
            item.Content = text.LanguageName((string)item.Tag);
        _language.Header = text.Get("subtitles", "language");
        AutomationProperties.SetName(_language, text.Get("subtitles", "language"));
        AutomationProperties.SetName(_results, text.Get("subtitles", "candidates"));
        _state.Text = Draft.Status;
        _state.Visibility = _state.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _description.Text = Draft.Description;
        _description.Visibility =
            _description.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _progress.IsIndeterminate = Draft.IsBusy;
        _progress.Visibility = Draft.IsBusy ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(_progress, _state.Text);
        _results.ItemsSource = Draft.Candidates;
        _results.Visibility = Draft.HasResults ? Visibility.Visible : Visibility.Collapsed;
        _results.IsEnabled = Draft.CanChoose;
        _language.IsEnabled = Draft.CanChooseLanguage;
        _error.Message = Draft.Message;
        _error.IsOpen = Draft.Message.Length > 0;
        _error.Visibility = Draft.Message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
