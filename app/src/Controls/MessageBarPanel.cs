using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Syno.TinyTorrent.Controls;

// Lays out a message bar's icon, title, message and actions, in that order. The
// message stands under the title, and the icon and the actions are centred on
// both lines, so every bar reads the same way. Only when that leaves the text
// too little width do the actions take their own row.
public sealed partial class MessageBarPanel : Panel
{
    private const double Edge = 12;
    private static double IconGap => Fluent.Size80;
    private static double ActionGap => Fluent.Size160;

    // The narrowest text beside the actions; a shorter text needs only its own
    // width.
    private const double TextWidth = 320;

    private bool _isStacked;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children is not [var icon, var title, var message, var action])
        {
            return default;
        }
        var unlimited = new Size(double.PositiveInfinity, double.PositiveInfinity);
        foreach (var child in Children)
        {
            child.Measure(unlimited);
        }
        var start = icon.DesiredSize.Width + IconGap;
        var actions = action.DesiredSize.Width > 0 ? ActionGap + action.DesiredSize.Width : 0;
        var natural = Math.Max(title.DesiredSize.Width, message.DesiredSize.Width);
        var beside = availableSize.Width - start - actions - ActionGap;
        _isStacked = actions > 0 && beside < Math.Min(TextWidth, natural);
        var text = new Size(
            Math.Max(0, _isStacked ? beside + actions : beside),
            double.PositiveInfinity
        );
        title.Measure(text);
        message.Measure(text);
        var height = Edge + LinesHeight(icon, title, message) + Edge;
        return new Size(
            Math.Min(availableSize.Width, start + natural + actions + ActionGap),
            _isStacked
                ? height + action.DesiredSize.Height + Edge
                : Math.Max(height, action.DesiredSize.Height + Edge)
        );
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children is not [var icon, var title, var message, var action])
        {
            return finalSize;
        }
        var lines = _isStacked
            ? Edge + LinesHeight(icon, title, message) + Edge
            : finalSize.Height;
        icon.Arrange(new Rect(new Point(0, Middle(icon.DesiredSize.Height)), icon.DesiredSize));
        var start = icon.DesiredSize.Width + IconGap;
        var top = Middle(LineHeight(title) + LineHeight(message));
        title.Arrange(new Rect(new Point(start, top), title.DesiredSize));
        message.Arrange(new Rect(new Point(start, top + LineHeight(title)), message.DesiredSize));
        action.Arrange(
            new Rect(
                new Point(
                    finalSize.Width - ActionGap - action.DesiredSize.Width,
                    _isStacked ? lines : Middle(action.DesiredSize.Height)
                ),
                action.DesiredSize
            )
        );
        return finalSize;

        double Middle(double height) => (lines - height) / 2;
    }

    private static double LinesHeight(UIElement icon, UIElement title, UIElement message) =>
        Math.Max(icon.DesiredSize.Height, LineHeight(title) + LineHeight(message));

    // An empty text block still measures one line high, which would leave a gap
    // beside the only line of a bar without a title or a message.
    private static double LineHeight(UIElement line) =>
        line.DesiredSize.Width > 0 ? line.DesiredSize.Height : 0;
}
