using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Syno.TinyTorrent.Shared;

namespace Syno.TinyTorrent.Subtitles;

// The controls that edit a ChoiceDraft and show its search.
public sealed partial class ChoiceDialog : UserControl
{
    internal ChoiceDraft Draft { get; }

    internal ChoiceDialog(ChoiceDraft draft)
    {
        Draft = draft;
        InitializeComponent();
        LanguageBox.ItemsSource = draft
            .Languages.Select(tag => new ComboBoxItem
            {
                Tag = tag,
                Content = draft.Text.LanguageName(tag),
            })
            .ToArray();
        LanguageBox.SelectedIndex = 0;
        var hasChoice = draft.Languages.Length > 1;
        LanguageBox.Visibility = hasChoice ? Visibility.Visible : Visibility.Collapsed;
        OnlyLanguage.Visibility = hasChoice ? Visibility.Collapsed : Visibility.Visible;
        Results.List.ItemTemplate = (DataTemplate)
            Application.Current.Resources["TinyTorrentSubtitleChoiceTemplate"];
        AutomationProperties.SetAutomationId(Results.List, "SubtitleChoices");
        LanguageBox.SelectionChanged += async (_, _) =>
        {
            if (LanguageBox.SelectedItem is ComboBoxItem { Tag: string language })
            {
                await Draft.Choose(language);
            }
        };
        Search.Click += async (_, _) => await Draft.Find(true);
        Results.List.SelectionChanged += (_, _) =>
            Draft.Choice = Results.List.SelectedItem as SubtitleCandidate;
        Draft.PropertyChanged += OnDraftChanged;
    }

    private void OnDraftChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (string.IsNullOrEmpty(args.PropertyName))
        {
            RefreshText();
        }
    }

    internal void RefreshText()
    {
        var text = Draft.Text;
        foreach (var item in LanguageBox.Items.OfType<ComboBoxItem>())
        {
            item.Content = text.LanguageName((string)item.Tag);
        }
        OnlyLanguage.Text = Draft.Languages is [var only] ? text.LanguageName(only) : string.Empty;
        LanguageRow.Header = text.Get("subtitles", "language");
        AutomationProperties.SetName(LanguageBox, LanguageRow.Header);
        AutomationProperties.SetName(Results.List, text.Get("subtitles", "candidates"));
        LanguageBox.IsEnabled = Draft.CanChooseLanguage;
        Search.Show(Act.Search, text);
        Search.IsEnabled = Draft.CanSearch;
        ToolTipService.SetToolTip(SearchHost, Draft.SearchTip);
        AutomationProperties.SetHelpText(Search, Draft.SearchTip);
        Results.Show(Draft.View, Draft.IsBusy);
    }
}
