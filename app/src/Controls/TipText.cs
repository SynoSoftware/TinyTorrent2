using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Syno.TinyTorrent.Controls;

/// <summary>
/// Draws the text of a tooltip. A line with a tab is a fact, its label before
/// the tab and its value after it, and the facts stand in two columns. A first
/// line without a tab names the facts under it and is bold. Text without facts
/// shows as it is.
/// </summary>
public sealed partial class TipText : Grid
{
    private const double FactGap = 16;
    private const double LineGap = 4;

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text),
        typeof(string),
        typeof(TipText),
        new PropertyMetadata(null, (tip, _) => ((TipText)tip).Refresh())
    );

    public TipText()
    {
        ColumnSpacing = FactGap;
        RowSpacing = LineGap;
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        // Takes the width that is left, so a value wider than the monitor
        // wraps there instead of being cut.
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
    }

    public string? Text
    {
        get => (string?)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>
    /// What Narrator reads for a text whose tooltip leaves out what the text
    /// shows: the text, then the tooltip.
    /// </summary>
    public static string AccessibleName(string text, string? tip) =>
        string.IsNullOrEmpty(tip) ? text : text + "\n" + tip;

    private void Refresh()
    {
        Children.Clear();
        RowDefinitions.Clear();
        var lines = (Text ?? string.Empty).ReplaceLineEndings("\n").Split('\n');
        var hasFacts = lines.Any(line => line.Contains('\t'));
        for (var row = 0; row < lines.Length; row++)
        {
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            if (lines[row].Split('\t', 2) is [var label, var value])
            {
                Add(label, "TinyTorrentTipLabelTextStyle", row, 0);
                Add(value, "TinyTorrentTipTextStyle", row, 1);
                continue;
            }
            var line = Add(
                lines[row],
                hasFacts && row == 0 ? "TinyTorrentTipNameTextStyle" : "TinyTorrentTipTextStyle",
                row,
                0
            );
            SetColumnSpan(line, 2);
        }
    }

    private TextBlock Add(string text, string style, int row, int column)
    {
        var block = new TextBlock { Text = text, Style = (Style)Application.Current.Resources[style] };
        SetRow(block, row);
        SetColumn(block, column);
        Children.Add(block);
        return block;
    }
}
