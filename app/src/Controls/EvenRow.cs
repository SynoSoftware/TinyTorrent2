using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Syno.TinyTorrent.Controls;

// Shares its whole width equally between its visible children. Grid's star
// columns cannot do this, because a collapsed child leaves its column empty.
public sealed partial class EvenRow : Panel
{
    // Read during layout only; set it in markup.
    public double Spacing { get; set; }

    protected override Size MeasureOverride(Size availableSize)
    {
        var children = Visible();
        var width = Share(availableSize.Width, children.Length);
        foreach (var child in children)
        {
            child.Measure(new Size(width, availableSize.Height));
        }
        return new Size(
            children.Sum(child => child.DesiredSize.Width) + Spacing * Math.Max(0, children.Length - 1),
            children.Select(child => child.DesiredSize.Height).DefaultIfEmpty().Max()
        );
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var children = Visible();
        var width = Share(finalSize.Width, children.Length);
        for (var index = 0; index < children.Length; index++)
        {
            children[index].Arrange(new Rect(index * (width + Spacing), 0, width, finalSize.Height));
        }
        return finalSize;
    }

    private UIElement[] Visible() =>
        Children.Where(child => child.Visibility == Visibility.Visible).ToArray();

    private double Share(double width, int count) =>
        count == 0 ? 0 : Math.Max(0, (width - Spacing * (count - 1)) / count);
}
