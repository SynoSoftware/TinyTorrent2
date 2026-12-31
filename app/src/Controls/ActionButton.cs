using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Syno.TinyTorrent.Shared;

namespace Syno.TinyTorrent.Controls;

// A labelled button: the Segoe Glyph before the one-word Text, as the
// UI contract's button ruling requires of every labelled button.
public sealed partial class ActionButton : Button
{
    public static readonly DependencyProperty GlyphProperty = Register(nameof(Glyph));
    public static readonly DependencyProperty TextProperty = Register(nameof(Text));

    private readonly FontIcon _icon = new()
    {
        FontFamily = Segoe.Font,
        FontSize = (double)Application.Current.Resources["TinyTorrentInlineIconSize"],
        VerticalAlignment = VerticalAlignment.Center,
    };

    // Made when Glyph first names a DrawnIcon, because most buttons never do.
    private PathIcon? _drawing;
    private readonly TextBlock _text = new()
    {
        TextWrapping = TextWrapping.NoWrap,
        TextLineBounds = TextLineBounds.Tight,
        VerticalAlignment = VerticalAlignment.Center,
    };

    // Marks a button that opens a menu, as DropDownButton's chevron does.
    private readonly FontIcon _chevron = new()
    {
        FontFamily = Segoe.Font,
        FontSize = (double)Application.Current.Resources["TinyTorrentChevronIconSize"],
        Glyph = Segoe.ChevronDown,
        VerticalAlignment = VerticalAlignment.Center,
        Visibility = Visibility.Collapsed,
    };

    // A Segoe character, or a DrawnIcon.
    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }
    public string Text
    {
        get => (string?)GetValue(TextProperty) ?? string.Empty;
        set => SetValue(TextProperty, value);
    }

    public ActionButton()
    {
        Resources = new ResourceDictionary
        {
            Source = new Uri("ms-appx:///Controls/ButtonResources.xaml"),
        };
        AutomationProperties.SetAccessibilityView(
            _icon,
            Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw
        );
        AutomationProperties.SetAccessibilityView(
            _chevron,
            Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw
        );
        Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = Fluent.Size80,
            Children = { _icon, _text, _chevron },
        };
        RegisterPropertyChangedCallback(
            FlyoutProperty,
            (_, _) =>
                _chevron.Visibility = Flyout is null ? Visibility.Collapsed : Visibility.Visible
        );
    }

    internal void Show(Act act, Strings text)
    {
        Glyph = act.Glyph;
        Text = text.Word(act);
    }

    internal static void Align(IEnumerable<ActionButton> actions)
    {
        var buttons = actions.ToArray();
        if (buttons.Length == 0)
            return;
        foreach (var button in buttons)
            button.Width = double.NaN;
        foreach (var button in buttons)
            button.Measure(
                new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity)
            );
        var width = buttons.Max(button => button.DesiredSize.Width);
        foreach (var button in buttons)
            button.Width = width;
    }

    private static DependencyProperty Register(string name) =>
        DependencyProperty.Register(
            name,
            typeof(string),
            typeof(ActionButton),
            new PropertyMetadata(string.Empty, (button, _) => ((ActionButton)button).Update())
        );

    // A button whose content is not a string has no accessible name of its own,
    // so the word names it unless the caller has given a fuller name.
    private void Update()
    {
        var name = AutomationProperties.GetName(this);
        if (name.Length == 0 || name == _text.Text)
            AutomationProperties.SetName(this, Text);
        ShowIcon();
        _text.Text = Text;
    }

    private void ShowIcon()
    {
        var drawn = DrawnIcon.Contains(Glyph);
        _icon.Visibility = drawn ? Visibility.Collapsed : Visibility.Visible;
        if (_drawing is not null)
            _drawing.Visibility = drawn ? Visibility.Visible : Visibility.Collapsed;
        if (!drawn)
        {
            _icon.Glyph = Glyph;
            return;
        }
        if (_drawing is null)
        {
            _drawing = new PathIcon { VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetAccessibilityView(
                _drawing,
                Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw
            );
            ((StackPanel)Content).Children.Insert(0, _drawing);
        }
        _drawing.Data = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), Glyph);
    }
}
