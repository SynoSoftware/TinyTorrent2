using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;

namespace Syno.TinyTorrent.Controls;

/// <summary>
/// Stacks toasts with the newest at the bottom. A toast that does not fit
/// above the newer ones waits, collapsed, and shows again when room frees.
/// The newest toast always shows, and so does the toast that holds the focus.
/// </summary>
public sealed partial class ToastPanel : Panel
{
    private static double Gap => Fluent.Size160;

    // The height each waiting toast had when it last showed, because a
    // collapsed element cannot be measured.
    private readonly Dictionary<UIElement, double> _waiting = [];

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var gone in _waiting.Keys.Except(Children).ToArray())
        {
            _waiting.Remove(gone);
        }
        var room = new Size(availableSize.Width, double.PositiveInfinity);
        // Collapsing the toast that holds the focus would move the focus to a
        // button of another toast, so the newer toasts leave room for it.
        var focus = XamlRoot is null ? null : FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
        var focused = Children.FirstOrDefault(toast => VisualTree.Contains(toast, focus));
        var reserved = 0.0;
        if (focused is not null)
        {
            focused.Measure(room);
            reserved = focused.DesiredSize.Height + Gap;
        }
        var width = 0.0;
        var height = 0.0;
        var isFull = false;
        bool Fits(double own) => height == 0 || height + Gap + own + reserved <= availableSize.Height;
        for (var index = Children.Count - 1; index >= 0; index--)
        {
            var toast = Children[index];
            if (toast == focused)
            {
                reserved = 0;
            }
            var waited = _waiting.TryGetValue(toast, out var own);
            if (waited && !isFull && Fits(own))
            {
                // Its text can have changed while it waited, and with it its height.
                toast.Visibility = Visibility.Visible;
                waited = false;
            }
            if (!waited)
            {
                toast.Measure(room);
                own = toast.DesiredSize.Height;
            }
            // An older toast never shows above a newer one that waits.
            isFull |= !Fits(own);
            if (isFull && toast != focused)
            {
                _waiting[toast] = own;
                toast.Visibility = Visibility.Collapsed;
                continue;
            }
            _waiting.Remove(toast);
            height = height == 0 ? own : height + Gap + own;
            width = Math.Max(width, toast.DesiredSize.Width);
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var top = 0.0;
        foreach (var toast in Children)
        {
            if (_waiting.ContainsKey(toast))
            {
                continue;
            }
            toast.Arrange(new Rect(0, top, finalSize.Width, toast.DesiredSize.Height));
            top += toast.DesiredSize.Height + Gap;
        }
        return finalSize;
    }
}
