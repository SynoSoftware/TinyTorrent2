using Syno.TinyTorrent.Controls;

namespace Syno.TinyTorrent.Shared;

/// <summary>
/// What a button does, as the person reads it: one word and one icon. Every
/// labelled button takes its act from here, so the same act reads the same
/// everywhere. The tooltip is not part of an act, because what the word leaves
/// out differs in each place.
/// </summary>
/// <param name="Key">The word's key in the catalogues' <c>acts</c> group.</param>
/// <param name="Glyph">The icon, as <see cref="ActionButton.Glyph"/> takes it.</param>
/// <remarks>
/// Two acts share an icon only when they do the same thing to the person's work.
/// The engine's popup draws some of these acts itself, with each word in the
/// engine's catalogues and each icon's code in <c>Toasts.cpp</c>, so a changed
/// act is changed there too.
/// </remarks>
public sealed record Act(string Key, string Glyph)
{
    // Both leave and change nothing.
    public static Act Cancel { get; } = new("cancel", Segoe.X);
    public static Act Close { get; } = new("close", Segoe.X);
    public static Act Exit { get; } = new("exit", Segoe.Power);

    // Each commits what its surface is for. Force does so past search protection.
    public static Act Save { get; } = new("save", Segoe.Check);
    public static Act Apply { get; } = new("apply", Segoe.Check);
    public static Act Force { get; } = new("force", Segoe.Check);

    public static Act Add { get; } = new("add", Segoe.CirclePlus);
    public static Act Adding { get; } = Add with { Key = "adding" };
    public static Act Merge { get; } = new("merge", Segoe.Merge);
    public static Act Edit { get; } = new("edit", Segoe.Pencil);
    public static Act Move { get; } = new("move", Segoe.FolderInput);
    public static Act Remove { get; } = new("remove", Segoe.Trash2);
    public static Act Delete { get; } = new("delete", Segoe.Trash2);

    // Discard throws away unfinished input or work; Undo takes back a change that was made.
    public static Act Discard { get; } = new("discard", Segoe.Eraser);
    public static Act Undo { get; } = new("undo", Segoe.Undo2);
    public static Act Reset { get; } = new("reset", Segoe.RotateCcw);

    // Both run again what failed or stopped.
    public static Act Retry { get; } = new("retry", Segoe.RotateCw);
    public static Act Restart { get; } = new("restart", Segoe.RotateCw);

    public static Act Redownload { get; } = new("redownload", Segoe.RefreshCcw);
    public static Act Skip { get; } = new("skip", DrawnIcon.RedoDot);
    public static Act Review { get; } = new("review", Segoe.Files);

    // Each brings something from the network to this PC.
    public static Act Download { get; } = new("download", Segoe.Download);
    public static Act Install { get; } = new("install", Segoe.Download);
    public static Act Update { get; } = new("update", Segoe.Download);
    public static Act Fetch { get; } = new("fetch", Segoe.Download);

    public static Act Search { get; } = new("search", Segoe.Search);
    public static Act Scan { get; } = new("scan", Segoe.FileSearch);
    public static Act Discover { get; } = new("discover", Segoe.Radar);
    public static Act Stop { get; } = new("stop", Segoe.Stop);
    public static Act Check { get; } = new("check", Segoe.Plug);
    public static Act Test { get; } = new("test", Segoe.Gauge);

    // Both let the torrents or tasks that wait go on.
    public static Act Resume { get; } = new("resume", Segoe.Play);
    public static Act Continue { get; } = new("continue", Segoe.Play);
    public static Act Snooze { get; } = new("snooze", Segoe.BellSnooze);
    public static Act Reannounce { get; } = new("reannounce", Segoe.RadioTower);
    public static Act Repair { get; } = new("repair", Segoe.Wrench);
    public static Act Switch { get; } = new("switch", Segoe.ArrowLeftRight);

    public static Act Browse { get; } = new("browse", Segoe.FolderSearch);
    public static Act Paste { get; } = new("paste", Segoe.ClipboardPaste);
    public static Act Preview { get; } = new("preview", Segoe.Eye);
    public static Act Select { get; } = new("select", Segoe.ListChecks);
    public static Act Settings { get; } = new("settings", Segoe.Settings);

    // Two words, because Open alone reads as opening the window, and Show alone
    // does not say what it shows.
    public static Act OpenFolder { get; } = new("open_folder", Segoe.FolderOpen);
    public static Act ShowTorrent { get; } = new("show_torrent", Segoe.List);
    public static Act ShowTorrents { get; } = new("show_torrents", Segoe.List);

    // Two words only where both stand together. Each icon is the one of what it clears.
    public static Act Clear { get; } = new("clear", Segoe.FunnelX);
    public static Act ClearFilters { get; } = new("clear_filters", Segoe.FunnelX);
    public static Act ClearSearch { get; } = new("clear_search", Segoe.X);

    /// <summary>The act as a button shows it, with the tooltip of this place.</summary>
    internal DialogButton Button(Strings text, string? toolTip = null) =>
        new(text.Word(this), Glyph, toolTip);
}
