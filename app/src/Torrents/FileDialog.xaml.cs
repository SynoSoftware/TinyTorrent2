using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Syno.TinyTorrent.Shell;

namespace Syno.TinyTorrent.Torrents;

// Shows Move files, Remove torrents or the question about lost files: the
// parts they share bind Draft, and each dialog's own parts bind its draft and
// show only for it.
public sealed partial class FileDialog : UserControl
{
    public MainViewModel Model { get; }
    public FileDraft Draft { get; }
    public MoveDraft? Move => Draft as MoveDraft;
    public RemovalDraft? Removal => Draft as RemovalDraft;
    public MissingDraft? Missing => Draft as MissingDraft;
    public bool ShowsMove => Move is not null;
    public bool ShowsRemoval => Removal is not null;
    public bool ShowsMissing => Missing is not null;
    public bool ShowsMissingFolder => ShowsMissing && !Draft.ShowsList;

    // The gap between the list and the card under it.
    public Thickness CardMargin => new(0, Draft.ShowsList ? 12 : 0, 0, 0);
    public event EventHandler? DestinationRequested;

    public FileDialog(MainViewModel model, FileDraft draft)
    {
        Model = model;
        Draft = draft;
        InitializeComponent();
        RefreshText();
    }

    // A long list of the torrents that share the files scrolls, and ends in
    // the middle of a row. A short window leaves the room to the moved ones.
    internal bool IsShort
    {
        set => SharedList.MaxHeight = value ? 48 : 112;
    }

    // A group's torrents stand under their heading's text, not under its icon.
    public static Thickness Indent(string heading) => new(heading.Length > 0 ? 28 : 0, 0, 0, 0);

    internal void RefreshText() => Bindings.Update();

    // The person corrects a refused folder next.
    internal void FocusError()
    {
        if (Move is { DestinationError.Length: > 0 })
        {
            Destination.Focus(FocusState.Programmatic);
        }
    }

    private void OnDestination(object sender, RoutedEventArgs args) =>
        DestinationRequested?.Invoke(this, EventArgs.Empty);

    private async void OnRefresh(object sender, RoutedEventArgs args) =>
        await Draft.RefreshScope();
}

// The row of the torrent list: a torrent, or its question about lost files.
public sealed partial class FileRowTemplates : DataTemplateSelector
{
    public DataTemplate? Torrent { get; set; }
    public DataTemplate? Question { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) =>
        item is ShownQuestion ? Question : Torrent;

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) =>
        SelectTemplateCore(item);
}
