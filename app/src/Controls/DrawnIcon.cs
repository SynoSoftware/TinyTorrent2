namespace Syno.TinyTorrent.Controls;

/// <summary>
/// The icons Segoe does not have, each as path data in the size of an inline
/// icon, which <see cref="ActionButton"/> draws in place of a character.
/// </summary>
internal static class DrawnIcon
{
    // Lucide's redo-dot: an arrow that jumps over a dot. The parts are filled
    // outlines, because a PathIcon fills its path and draws no stroke, and
    // overlap under the nonzero rule that F1 sets.
    internal const string RedoDot =
        "F1 M0,8.82 A8,8 0 0 1 13.34,2.86 L12.47,3.83 A6.69,6.69 0 0 0 1.31,8.82 A0.65,0.65 0 0 1 0,8.82 Z"
        + " M13.33,2.86 L15.78,5.07 A0.65,0.65 0 0 1 14.91,6.04 L12.46,3.83 A0.65,0.65 0 0 1 13.33,2.86 Z"
        + " M16,0.65 L16,5.55 A0.65,0.65 0 0 1 14.69,5.55 L14.69,0.65 A0.65,0.65 0 0 1 16,0.65 Z"
        + " M10.45,4.9 L15.35,4.9 A0.65,0.65 0 0 1 15.35,6.2 L10.45,6.2 A0.65,0.65 0 0 1 10.45,4.9 Z"
        + " M6.37,8.82 A1.63,1.63 0 0 1 9.63,8.82 A1.63,1.63 0 0 1 6.37,8.82 Z";

    internal static bool Contains(string glyph) => glyph == RedoDot;
}
