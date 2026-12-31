using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Syno.TinyTorrent.Controls;
using Syno.TinyTorrent.Shared;

namespace Syno.TinyTorrent.Library;

/// <summary>The Inspector's File page: the file on disk, its torrents and its app.</summary>
internal sealed partial class FileDetails : Details
{
    private readonly StackPanel _origins = new();
    private readonly Field _type;
    private readonly Image _icon = new() { Width = 20, Height = 20 };
    private readonly TextBlock _name = Value(string.Empty);
    private readonly Field _application;
    private IReadOnlyList<Origin> _shownOrigins = [];

    internal FileDetails(Browser browser, LibraryRow row)
        : base(browser, row)
    {
        Card.Header = Text.Get("inspector", "properties");
        Card.Glyph = Segoe.Info;
        var left = new StackPanel();
        if (row.Name.Length > 0)
        {
            var name = Value(row.Name);
            name.FlowDirection = FlowDirection.LeftToRight;
            left.Children.Add(Labelled("name", Segoe.File, name));
        }
        if (row.Folder.Length > 0)
        {
            var folder = Labelled(
                "folder",
                Segoe.Folder,
                new PathLine
                {
                    Folder = row.Folder,
                    TextStyle = (Style)Application.Current.Resources["InspectorValueStyle"],
                    FlowDirection = FlowDirection.LeftToRight,
                }
            );
            folder.Action = GuardedButton(
                Segoe.FolderOpen,
                Text.Get("commands", "open_folder"),
                browser.OpenFolder
            );
            left.Children.Add(folder);
        }
        left.Children.Add(_origins);

        var right = new StackPanel();
        AddValue(right, "size", row.Size, Segoe.HardDrive);
        _type = Labelled("file_type", row.KindGlyph, Value(string.Empty));
        right.Children.Add(_type);
        var associated = new Grid { ColumnSpacing = Fluent.Size80 };
        associated.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        associated.ColumnDefinitions.Add(new ColumnDefinition());
        associated.Children.Add(_icon);
        Grid.SetColumn(_name, 1);
        associated.Children.Add(_name);
        _application = Labelled("opens_with", Segoe.Play, associated);
        right.Children.Add(_application);
        AddValue(right, "created", row.Created, Segoe.Calendar);
        AddValue(right, "modified", row.Modified, Segoe.Clock);

        Card.Content = new FieldColumns { Primary = left, Secondary = right };
        Refresh();
    }

    internal override void Refresh()
    {
        RefreshOrigins();
        SetValue(_type, Browser.FileType);
        _name.Text =
            Browser.Application.Length > 0 ? Browser.Application
            : Browser.FileType.Length > 0 ? Text.Get("library", "no_application")
            : string.Empty;
        _application.Visibility =
            _name.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _icon.Source = Browser.ApplicationIcon;
        _icon.Visibility = _icon.Source is null ? Visibility.Collapsed : Visibility.Visible;
        RefreshCommands();
    }

    private void RefreshOrigins()
    {
        if (_shownOrigins.SequenceEqual(Browser.Origins))
        {
            return;
        }
        foreach (var field in _origins.Children.OfType<Field>())
        {
            if (field.Action is Button button)
            {
                Remove(button);
            }
        }
        _origins.Children.Clear();
        _shownOrigins = Browser.Origins.ToArray();
        foreach (var origin in _shownOrigins)
        {
            _origins.Children.Add(
                new Field
                {
                    Label = Text.Get("menus", "torrent"),
                    Glyph = Act.ShowTorrents.Glyph,
                    Content = Value(origin.Name),
                    Action = GuardedButton(
                        Act.ShowTorrents.Glyph,
                        Text.Get("library", "show_torrents"),
                        OriginActions.Command(Browser, origin)
                    ),
                }
            );
        }
    }
}
