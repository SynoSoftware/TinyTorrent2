using Microsoft.UI.Xaml.Controls;
using Syno.TinyTorrent.Controls;

namespace Syno.TinyTorrent.Shared;

/// <summary>
/// What a dialog shows around its content. The window reads it again when the
/// language changes, and an editor's after each change of its draft.
/// </summary>
/// <param name="Title">Empty when the content draws its own heading.</param>
/// <param name="Glyph">The Segoe icon before the title, or empty for none.</param>
/// <param name="Submit">The button that runs the dialog's act, or null while there is nothing to submit.</param>
public sealed record DialogLabels(string Title, string Glyph, DialogButton? Submit)
{
    // The name of the one item the dialog acts on, under the title. Empty for
    // several items and for a dialog whose title says it all.
    public string Subject { get; init; } = string.Empty;

    // A quieter fact on the same line, after the name or in its place: a
    // folder, a count or a size.
    public string SubjectDetail { get; init; } = string.Empty;

    // A second act beside Submit, which the dialog's opener connects. Null
    // hides its button.
    public DialogButton? Secondary { get; init; }

    // Null shows Cancel.
    public DialogButton? Close { get; init; }

    // The title states a failure, so the error icon takes Glyph's place.
    public bool IsFailure { get; init; }

    // False through a long act that nothing can stop, so Cancel does not look
    // usable. IsPending alone refuses the close during short work, because a
    // button that dims for a moment flashes.
    public bool IsCloseEnabled { get; init; } = true;

    // The fact at the left of the buttons, such as a count and total size.
    // Null leaves the footer that the dialog opened with.
    public string? Detail { get; init; }

    // Null for the act the person chose. A question about acts the person did
    // not choose names its default, as the interface contract's button rulings
    // require.
    public ContentDialogButton? Default { get; init; }
}

/// <summary>
/// One dialog button: its word, its icon, as <see cref="ActionButton.Glyph"/>
/// takes it, and the tooltip that says what the word does not.
/// </summary>
public sealed record DialogButton(string Text, string Glyph, string? ToolTip = null)
{
    internal static DialogButton Save(Strings text, string toolTip) =>
        new(text.Get("dialog", "save"), Segoe.Check, toolTip);

    internal static DialogButton Cancel(Strings text, string? toolTip = null) =>
        new(text.Get("dialog", "cancel"), Segoe.X, toolTip);

    internal static DialogButton Delete(Strings text, string toolTip) =>
        new(text.Get("file_action", "delete"), Segoe.Trash2, toolTip);

    internal static DialogButton Redownload(Strings text, string toolTip) =>
        new(text.Get("missing", "redownload"), Segoe.RefreshCcw, toolTip);

    internal static DialogButton Skip(Strings text, string toolTip) =>
        new(text.Get("missing", "skip"), DrawnIcon.RedoDot, toolTip);

    // Leaves a dialog where nothing is left to cancel.
    internal static DialogButton Close(Strings text) =>
        new(text.Get("commands", "close"), Segoe.X);
}
