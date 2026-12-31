using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Syno.TinyTorrent.Controls;

/// <summary>
/// A label with its value at the right end of the line, such as a check box's
/// text and the size it stands for. A label that does not fit is trimmed before
/// the value, and a tooltip shows all of it.
/// </summary>
public sealed partial class ValueLine : Grid
{
    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label),
        typeof(string),
        typeof(ValueLine),
        new PropertyMetadata(string.Empty, (line, args) => ((ValueLine)line)._label.Text = (string)args.NewValue)
    );
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value),
        typeof(string),
        typeof(ValueLine),
        new PropertyMetadata(string.Empty, (line, args) => ((ValueLine)line)._value.Text = (string)args.NewValue)
    );

    private readonly TextBlock _label = Styled("TinyTorrentBodyTextStyle");
    private readonly TextBlock _value = Styled("TinyTorrentSecondaryTextStyle");

    public ValueLine()
    {
        ColumnSpacing = Fluent.Size160;
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Trimming.SetShowsToolTip(_label, true);
        SetColumn(_value, 1);
        Children.Add(_label);
        Children.Add(_value);
    }

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }
    public string Value
    {
        get => (string)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    private static TextBlock Styled(string style) =>
        new() { Style = (Style)Application.Current.Resources[style] };
}
