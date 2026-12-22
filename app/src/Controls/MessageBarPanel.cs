using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Syno.TinyTorrent.Controls;

// Lays out a message bar's title, message and actions, in that order: on one
// line while they fit, otherwise the message under the title with the actions
// beside both, so the bar needs no row for its actions. Only when that leaves
// the text too little width do the actions take their own row. The spacing is
// WinUI's InfoBar spacing.
public sealed partial class MessageBarPanel : Panel
{
    private const double TextTop = 14;
    private const double MessageGap = 12;
    private const double ActionGap = 16;
    private const double ActionTop = 8;
    private const double ActionRowTop = 12;

    // The narrowest text beside the actions; a shorter text needs only its own
    // width.
    private const double TextWidth = 320;

    private enum Arrangement
    {
        Line,
        Beside,
        Below,
    }

    private Arrangement _arrangement;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children is not [var title, var message, var action])
        {
            return default;
        }
        var unlimited = new Size(double.PositiveInfinity, double.PositiveInfinity);
        foreach (var child in Children)
        {
            child.Measure(unlimited);
        }
        var actions = action.DesiredSize.Width > 0 ? ActionGap + action.DesiredSize.Width : 0;
        var line =
            title.DesiredSize.Width + MessageGap + message.DesiredSize.Width + actions + ActionGap;
        if (line <= availableSize.Width)
        {
            _arrangement = Arrangement.Line;
            var height = Math.Max(
                TextTop + Math.Max(title.DesiredSize.Height, message.DesiredSize.Height),
                actions > 0 ? ActionTop + action.DesiredSize.Height : 0
            );
            return new Size(line, height);
        }
        var needed = Math.Min(TextWidth, Math.Max(title.DesiredSize.Width, message.DesiredSize.Width));
        var beside = availableSize.Width - ActionGap - actions;
        _arrangement = beside >= needed ? Arrangement.Beside : Arrangement.Below;
        var text = new Size(
            _arrangement == Arrangement.Beside ? beside : Math.Max(0, availableSize.Width - ActionGap),
            double.PositiveInfinity
        );
        title.Measure(text);
        message.Measure(text);
        var stacked = TextTop + TitleHeight(title) + message.DesiredSize.Height + TextTop;
        if (_arrangement == Arrangement.Below && actions > 0)
        {
            stacked += ActionRowTop + action.DesiredSize.Height;
        }
        return new Size(availableSize.Width, stacked);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children is not [var title, var message, var action])
        {
            return finalSize;
        }
        title.Arrange(new Rect(new Point(0, TextTop), title.DesiredSize));
        message.Arrange(
            new Rect(
                _arrangement == Arrangement.Line
                    ? new Point(title.DesiredSize.Width + MessageGap, TextTop)
                    : new Point(0, TextTop + TitleHeight(title)),
                message.DesiredSize
            )
        );
        var top = _arrangement switch
        {
            Arrangement.Line => ActionTop,
            Arrangement.Beside => (finalSize.Height - action.DesiredSize.Height) / 2,
            _ => finalSize.Height - TextTop - action.DesiredSize.Height,
        };
        var left = finalSize.Width - ActionGap - action.DesiredSize.Width;
        action.Arrange(new Rect(new Point(left, top), action.DesiredSize));
        return finalSize;
    }

    // An empty text block still measures one line high, which would leave a gap
    // above the message of a bar without a title.
    private static double TitleHeight(UIElement title) =>
        title.DesiredSize.Width > 0 ? title.DesiredSize.Height : 0;
}
