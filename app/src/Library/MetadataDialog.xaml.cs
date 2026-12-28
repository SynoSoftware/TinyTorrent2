using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Syno.TinyTorrent.Shell;
using Windows.System;

namespace Syno.TinyTorrent.Library;

// The controls that edit a MetadataDraft and show its search.
public sealed partial class MetadataDialog : UserControl
{
    internal MetadataDraft Draft { get; }

    /// <summary>
    /// Raised when the person follows the error's Settings button. The owner
    /// closes the dialog and opens Settings at the target.
    /// </summary>
    internal event EventHandler<SettingTarget>? SettingsRequested;

    internal MetadataDialog(MetadataDraft draft)
    {
        Draft = draft;
        InitializeComponent();
        Source.ItemsSource = draft.Sources.Select(option => option.Name).ToArray();
        Source.SelectedIndex = draft.Source is { } source
            ? draft.Sources.ToList().IndexOf(source)
            : -1;
        Query.Text = draft.Query;
        Year.Text = draft.YearInput;
        Results.List.ItemTemplate = (DataTemplate)
            Application.Current.Resources["TinyTorrentVideoChoiceTemplate"];
        AutomationProperties.SetAutomationId(Results.List, "MetadataMatches");
        Source.SelectionChanged += async (_, _) =>
            await Draft.Choose(
                Source.SelectedIndex >= 0 ? Draft.Sources[Source.SelectedIndex] : null
            );
        Results.FixRequested += (_, _) =>
            SettingsRequested?.Invoke(this, new(SettingsCategory.Network));
        FetchButton.Click += async (_, _) => await Fetch();
        Query.QuerySubmitted += async (_, _) =>
        {
            if (FetchButton.IsEnabled)
            {
                await Fetch();
            }
        };
        Query.TextChanged += async (_, args) =>
        {
            if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
            {
                await Edit();
            }
        };
        Year.TextChanged += async (_, _) => await Edit();
        // Enter does here what it does in the title, so it never reaches the
        // dialog's Save.
        Year.KeyDown += async (_, args) =>
        {
            if (args.Key != VirtualKey.Enter)
            {
                return;
            }
            args.Handled = true;
            if (FetchButton.IsEnabled)
            {
                await Fetch();
            }
        };
        Results.List.SelectionChanged += (_, _) =>
            Draft.Choice = Results.List.SelectedItem as VideoChoice;
        Draft.PropertyChanged += OnDraftChanged;
    }

    // Matches that an edit made out of date go at once. A note stays until the
    // draft has read the new query's protection, so typing does not make it
    // flicker.
    private void OnDraftChanged(object? sender, PropertyChangedEventArgs args)
    {
        FetchButton.IsEnabled = Draft.CanFetch;
        if (string.IsNullOrEmpty(args.PropertyName))
        {
            RefreshText();
        }
        else if (args.PropertyName == nameof(MetadataDraft.Choices) && Results.ShowsResults)
        {
            Results.Show(Draft.View, Draft.IsWorking);
        }
    }

    private Task Edit() => Draft.Edit(Query.Text, Year.Text);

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
        Source.IsEnabled = Query.IsEnabled = Year.IsEnabled = !Draft.IsPending;
        SourceRow.Header = text.Get("library", "provider");
        AutomationProperties.SetName(Source, SourceRow.Header);
        QueryRow.Header = text.Get("library", "query");
        Query.PlaceholderText = text.Get("library", "search_title");
        AutomationProperties.SetName(Query, Query.PlaceholderText);
        YearRow.Header = text.Get("library", "year");
        YearRow.Error = Draft.YearError;
        AutomationProperties.SetName(Year, YearRow.Header);
        ToolTipService.SetToolTip(Year, text.Get("library", "year_tip"));
        AutomationProperties.SetHelpText(
            Year,
            Draft.YearError.Length > 0 ? Draft.YearError : text.Get("library", "year_tip")
        );
        AutomationProperties.SetName(Results.List, text.Get("library", "matches"));
        FetchButton.Show(Draft.FetchAct, text);
        FetchButton.IsEnabled = Draft.CanFetch;
        ToolTipService.SetToolTip(FetchHost, Draft.FetchTip);
        AutomationProperties.SetHelpText(FetchButton, Draft.FetchTip);
        Results.Show(Draft.View, Draft.IsWorking);
    }
}
