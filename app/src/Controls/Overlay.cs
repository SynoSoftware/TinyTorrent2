using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Syno.TinyTorrent.Controls;

// Uses allocated bounds without letting layout-dependent content determine
// its own next allocation, as a progress indicator would during column fitting.
public sealed partial class Overlay : Panel
{
    // Both overrides read Children by index, because a foreach over them makes
    // a new WinRT iterator and its .NET wrapper in every layout pass.
    protected override Size MeasureOverride(Size availableSize)
    {
        var children = Children;
        for (int index = 0; index < children.Count; index++)
        {
            children[index].Measure(availableSize);
        }
        return new Size();
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var children = Children;
        for (int index = 0; index < children.Count; index++)
        {
            children[index].Arrange(new Rect(new Point(), finalSize));
        }
        return finalSize;
    }
}
