using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Syno.TinyTorrent.Shared;

namespace Syno.TinyTorrent.Controls;

/// <summary>
/// The card of a dialog that searches and lets the person choose one result.
/// The choices, the wait and every failure use the same card, so nothing
/// around it moves.
/// </summary>
public sealed partial class ChoiceList : UserControl
{
    private readonly ActionButton _refusalFix = new();
    private ChoiceView? _view;

    /// <summary>The person asks for the fix that the shown failure offers.</summary>
    internal event EventHandler? FixRequested;

    public ChoiceList()
    {
        InitializeComponent();
        _refusalFix.Click += OnFix;
    }

    internal bool ShowsResults => _view is ChoiceView.Results;

    /// <param name="isWorking">A request runs, so the choices are disabled.</param>
    internal void Show(ChoiceView view, bool isWorking)
    {
        Progress.IsIndeterminate = isWorking;
        Progress.Visibility = isWorking ? Visibility.Visible : Visibility.Collapsed;
        List.IsEnabled = !isWorking;
        if (view == _view)
        {
            return;
        }
        var shown = _view as ChoiceView.Results;
        _view = view;
        var results = view as ChoiceView.Results;
        ResultsArea.Visibility = results is null ? Visibility.Collapsed : Visibility.Visible;
        NoteArea.Visibility = results is null ? Visibility.Visible : Visibility.Collapsed;
        // Setting the same choices again would clear the person's choice.
        if (!ReferenceEquals(results?.Items, shown?.Items))
        {
            List.ItemsSource = results?.Items;
        }
        if (results is not null)
        {
            ShowResults(results);
            // A save or a download changes only the heading above the choices.
            var changesHeading = shown is not null && shown.Heading != results.Heading;
            Announce(changesHeading || results.Summary.Length == 0 ? Heading : Summary);
        }
        else if (view is ChoiceView.Note note)
        {
            ShowNote(note);
        }
    }

    private void ShowResults(ChoiceView.Results results)
    {
        Heading.Text = results.Heading;
        Summary.Text = results.Summary;
        SummaryIcon.Glyph = results.SummaryGlyph;
        SummaryIcon.Visibility = Visibilities.HasText(results.SummaryGlyph);
        SummaryArea.Visibility = Visibilities.HasText(results.Summary);
        ToolTipService.SetToolTip(SummaryArea, results.SummaryTip);
        AutomationProperties.SetHelpText(Summary, results.SummaryTip ?? string.Empty);
        ShowRefusal(results.Refusal);
    }

    private void ShowRefusal(ChoiceView.Note? refusal)
    {
        Refusal.Title = refusal?.Text ?? string.Empty;
        Refusal.Message = refusal?.Detail ?? string.Empty;
        Refusal.Severity =
            refusal is { IsFailure: false } ? InfoBarSeverity.Warning : InfoBarSeverity.Error;
        Refusal.ActionButton = refusal?.Fix is { } fix ? Label(_refusalFix, fix) : null;
        Refusal.IsOpen = refusal is not null;
        Refusal.Visibility = refusal is null ? Visibility.Collapsed : Visibility.Visible;
        if (refusal is null || List.SelectedItem is not { } choice)
        {
            return;
        }
        // The bar takes its height from the list, which could hide the choice
        // that the bar is about.
        UpdateLayout();
        List.ScrollIntoView(choice);
    }

    private void ShowNote(ChoiceView.Note note)
    {
        NoteIcon.Glyph = note.Glyph;
        NoteIcon.Visibility = Visibilities.HasText(note.Glyph);
        NoteIcon.Style = (Style)
            Application.Current.Resources[
                note.IsFailure ? "TinyTorrentFailureIconStyle" : "TinyTorrentGroupIconStyle"
            ];
        NoteText.Text = note.Text;
        NoteText.Visibility = Visibilities.HasText(note.Text);
        NoteDetail.Text = note.Detail;
        NoteDetail.Visibility = Visibilities.HasText(note.Detail);
        NoteFix.Visibility = note.Fix is null ? Visibility.Collapsed : Visibility.Visible;
        if (note.Fix is { } fix)
        {
            Label(NoteFix, fix);
        }
        // A failure's reason and its next step stand in the detail.
        if (note.Text.Length > 0)
        {
            Announce(NoteText);
        }
        if (note.Detail.Length > 0)
        {
            Announce(NoteDetail);
        }
    }

    private static ActionButton Label(ActionButton button, DialogButton label)
    {
        button.Text = label.Text;
        button.Glyph = label.Glyph;
        ToolTipService.SetToolTip(button, label.ToolTip);
        return button;
    }

    private static void Announce(TextBlock text) =>
        FrameworkElementAutomationPeer
            .CreatePeerForElement(text)
            ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);

    private void OnFix(object sender, RoutedEventArgs args) =>
        FixRequested?.Invoke(this, EventArgs.Empty);
}
