using System.Windows.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Syno.TinyTorrent.Controls;
using Syno.TinyTorrent.Shared;

namespace Syno.TinyTorrent.Library;

/// <summary>
/// The Inspector's card about one Library file. Each page derives from it,
/// builds its fields once, and changes them in <see cref="Refresh"/>, so a
/// text selection survives a refresh. Its commands and links stop when the
/// person selects another file.
/// </summary>
internal abstract partial class Details : UserControl, IDisposable
{
    private readonly List<Button> _actions = [];

    protected Details(Browser browser, LibraryRow row)
    {
        Browser = browser;
        Row = row;
        Content = Card;
    }

    protected Browser Browser { get; }
    protected LibraryRow Row { get; }
    protected Strings Text => Browser.Text;
    protected Controls.Section Card { get; } = new();

    /// <summary>Shows what Library knows about the file now.</summary>
    internal abstract void Refresh();

    /// <summary>Shows the state of the person's request for metadata.</summary>
    internal virtual void RefreshFetch() { }

    internal void RefreshCommands()
    {
        foreach (var action in _actions)
        {
            if (action.Command is GuardedCommand command)
            {
                command.Refresh();
            }
        }
    }

    public virtual void Dispose()
    {
        foreach (var action in _actions)
        {
            action.Command = null;
        }
        _actions.Clear();
    }

    protected static TextBlock Value(string value)
    {
        var block = new TextBlock
        {
            Text = value,
            Style = (Style)Application.Current.Resources["InspectorValueStyle"],
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Trimming.SetShowsToolTip(block, true);
        return block;
    }

    /// <summary>Shows the value in the field, or hides the field when it is empty.</summary>
    protected static void SetValue(Field field, string value)
    {
        ((TextBlock)field.Content).Text = value;
        field.Visibility = value.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    protected Field Labelled(string key, string glyph, UIElement content) =>
        new()
        {
            Label = Text.Get("library", key),
            Glyph = glyph,
            Content = content,
        };

    /// <summary>Adds a field for a value that does not change, unless it is empty.</summary>
    protected void AddValue(Panel parent, string key, string value, string glyph)
    {
        if (value.Length > 0)
        {
            parent.Children.Add(Labelled(key, glyph, Value(value)));
        }
    }

    protected Button GuardedButton(string glyph, string label, ICommand command)
    {
        var button = new Button
        {
            Command = new GuardedCommand(command, () => IsSelected),
            Style = (Style)Application.Current.Resources["TinyTorrentSubtleButtonStyle"],
            Content = new FontIcon
            {
                FontFamily = Segoe.Font,
                Glyph = glyph,
                FontSize = (double)Application.Current.Resources["TinyTorrentButtonIconSize"],
            },
        };
        IconButton.Name(button, label);
        _actions.Add(button);
        return button;
    }

    protected void Remove(Button action)
    {
        action.Command = null;
        _actions.Remove(action);
    }

    /// <summary>
    /// A link that filters the Library on <paramref name="value"/>, or runs
    /// <paramref name="apply"/> instead.
    /// </summary>
    protected Hyperlink FilterLink(string section, string value, System.Action? apply = null)
    {
        var link = new Hyperlink();
        link.Inlines.Add(new Run { Text = value });
        link.Click += (_, _) =>
        {
            if (!IsSelected)
            {
                return;
            }
            if (apply is null)
            {
                Browser.Filter(section, value);
            }
            else
            {
                apply();
            }
        };
        var tip = Text.Format("library", "filter_tip", Text.Get("library", section));
        ToolTipService.SetToolTip(link, tip);
        AutomationProperties.SetHelpText(link, tip);
        return link;
    }

    private bool IsSelected => ReferenceEquals(Browser.Selected, Row);
}
