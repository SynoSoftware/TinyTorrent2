using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Syno.TableView;

namespace Syno.TinyTorrent.Library;

public sealed partial class LibraryTable : UserControl
{
    private readonly Browser _model;
    private readonly EmptyState _empty;
    private Table? _table;
    internal Table? Table => _table;
    private LibraryConfiguration _configuration;
    private readonly Dictionary<LibraryConfiguration, double> _positions = [];
    internal Dictionary<LibraryConfiguration, ColumnLayout> Layouts { get; } = [];
    internal event EventHandler<ItemContextRequestedEventArgs>? ItemContextRequested;

    public static Style RatingStyle(Ratings ratings, RatingSource source)
    {
        var key = source.Sample(ratings) switch
        {
            RatingSample.Small => "TinyTorrentRatingSubduedStyle",
            RatingSample.Large => "TinyTorrentRatingPrimaryStyle",
            _ => "TinyTorrentSecondaryTextStyle",
        };
        return (Style)Application.Current.Resources[key];
    }

    public LibraryTable(Browser model)
    {
        _model = model;
        InitializeComponent();
        _empty = new EmptyState(model);
        Loaded += (_, _) =>
        {
            model.PropertyChanged += OnModel;
            Refresh();
        };
        Unloaded += (_, _) => model.PropertyChanged -= OnModel;
        Refresh();
    }

    internal void SaveLayout()
    {
        if (_table is not null)
        {
            Layouts[_configuration] = _table.Layout;
            _positions[_configuration] = _table.VerticalOffset;
        }
    }

    internal void RestoreLayouts(IReadOnlyDictionary<LibraryConfiguration, ColumnLayout> layouts)
    {
        foreach (var pair in layouts)
            Layouts[pair.Key] = pair.Value;
        if (_table is not null && Layouts.TryGetValue(_configuration, out var layout))
            _table.Layout = layout;
    }

    internal void FocusRows(FocusState state) => _table?.FocusRows(state);

    private void OnModel(object? sender, PropertyChangedEventArgs args)
    {
        if (
            args.PropertyName is nameof(Browser.Rows) or nameof(Browser.Configuration) or ""
            || args.PropertyName is nameof(Browser.EmptyText) or nameof(Browser.CanDiscover)
                && _model.Rows.Count == 0
        )
            Refresh();
        else if (
            args.PropertyName == nameof(Browser.Selection)
            && _table is { } table
            && ReferenceEquals(table.ItemsSource, _model.Rows)
        )
            table.Selection = _model.Selection;
    }

    private void Refresh()
    {
        var selection = _model.Selection;
        var created = _table is null || _configuration != _model.RowsConfiguration;
        if (created)
            Create();
        if (_table is not { } table)
            return;
        table.Strings = _model.Text.Table;
        table.IsEnabled = _model.RowsConfiguration == _model.Configuration;
        foreach (var column in table.Columns)
            column.DisplayName = _model.Text.Get(
                "library",
                column.Id == Definition.Title.Id ? "content_title" : column.Id!
            );
        if (table.IsEnabled && _model.Rows.Count == 0 && _model.EmptyText.Length > 0)
        {
            _empty.Refresh();
            table.EmptyContent = _empty;
        }
        else
            table.EmptyContent = null;
        if (ReferenceEquals(table.ItemsSource, _model.Rows))
            table.RefreshView();
        else
        {
            // The person's search applies at once; a background refresh waits for the settle.
            if (_model.RowsSearched && table.ItemsSource is IReadOnlyList<LibraryRow> shown)
                table.Release((object[])[.. shown.Except(_model.Rows), .. _model.Rows.Except(shown)]);
            table.ItemsSource = _model.Rows;
            // A row keeps its object across searches, so the table reads its
            // new sort key only when named.
            if (_model.UpdatedRows.Count > 0)
                table.RefreshView(_model.UpdatedRows);
        }
        table.Selection = selection;
        if (created)
        {
            Host.Children.Clear();
            Host.Children.Add(table);
            if (_positions.TryGetValue(_configuration, out var position))
                table.ScrollTo(position);
        }
    }

    private void Create()
    {
        SaveLayout();
        if (_table is not null)
            _table.EmptyContent = null;
        _configuration = _model.RowsConfiguration;
        var table = new Table();
        AutomationProperties.SetAutomationId(table, "LibraryTable");
        var schema = table.Schema<LibraryRow>().Key(row => row.Entry.EntryId);
        foreach (var (definition, shown) in Columns(_configuration))
        {
            var column = new Column
            {
                Id = definition.Id,
                CellTemplate = (DataTemplate)Resources[definition.Template],
                CellAlignment = definition.Alignment,
                CanShrink = definition.CanShrink,
                CanHide = table.Columns.Count > 0,
                IsVisible = shown,
            };
            if (definition.Width is { } width)
            {
                column.Width = width;
            }
            table.Columns.Add(column);
            definition.Sort(schema, column);
        }
        table.SelectionChanged += (sender, selection) =>
        {
            if (ReferenceEquals(sender, _table))
                _model.Select(selection);
        };
        table.RealizedItemsChanged += (sender, rows) =>
        {
            if (ReferenceEquals(sender, _table))
                _model.SetDisplayed(
                    rows.Cast<LibraryRow>().Select(row => row.Entry.EntryId).ToHashSet()
                );
        };
        table.ItemInvoked += (_, _) => _model.Properties.Execute(null);
        table.ItemContextRequested += (_, args) => ItemContextRequested?.Invoke(this, args);
        var sorted =
            _configuration == LibraryConfiguration.Music ? Definition.Artist
            : _configuration == LibraryConfiguration.Videos ? Definition.Title
            : Definition.Name;
        table.Sort = new Sort(table.Columns.First(column => column.Id == sorted.Id));
        if (Layouts.TryGetValue(_configuration, out var layout))
            table.Layout = layout;
        _table = table;
    }

    // Each configuration's columns in their default order. The first one
    // cannot be hidden.
    private static (Definition Definition, bool Shown)[] Columns(
        LibraryConfiguration configuration
    ) =>
        configuration switch
        {
            LibraryConfiguration.Videos =>
            [
                (Definition.Title, true),
                (Definition.Type, true),
                (Definition.Year, true),
                (Definition.Duration, true),
                (Definition.Resolution, false),
                (Definition.Bitrate, false),
                (Definition.Subtitles, true),
                (Definition.Imdb, true),
                (Definition.Tmdb, true),
                (Definition.RottenTomatoes, true),
                (Definition.Popcornmeter, true),
                (Definition.Metacritic, false),
                (Definition.Genres, true),
                (Definition.Cast, false),
                (Definition.Size, false),
                (Definition.Name, false),
                (Definition.Folder, false),
                (Definition.Modified, false),
            ],
            LibraryConfiguration.Music =>
            [
                (Definition.Title, true),
                (Definition.Artist, true),
                (Definition.Album, true),
                (Definition.Track, true),
                (Definition.Duration, true),
                (Definition.Year, true),
                (Definition.Bitrate, false),
                (Definition.Genres, false),
                (Definition.Name, false),
                (Definition.Folder, false),
                (Definition.Size, false),
                (Definition.Modified, false),
            ],
            LibraryConfiguration.Files =>
            [
                (Definition.Name, true),
                (Definition.Folder, true),
                (Definition.Size, true),
                (Definition.Modified, true),
                (Definition.Kind, false),
                (Definition.Title, false),
                (Definition.Duration, false),
                (Definition.Resolution, false),
                (Definition.Bitrate, false),
            ],
            _ => throw new InvalidOperationException("Unknown Library configuration."),
        };

    // One column that the views can show. Saved layouts name a column by its
    // ID, so an ID stays the same. Template names the cell's template in XAML,
    // and Sort gives the column its sort key.
    private sealed record Definition(
        string Id,
        string Template,
        Action<Schema<LibraryRow>, Column> Sort
    )
    {
        internal static Definition Title { get; } =
            Text("title", "Title", row => row.Title) with { Width = 300 };
        internal static Definition Name { get; } =
            Text("name", "Name", row => row.Name) with { Width = 300 };
        internal static Definition Folder { get; } =
            Text("folder", "Folder", row => row.Folder) with { Width = 300 };
        internal static Definition Genres { get; } = Text("genres", "Genres", row => row.Genres);
        internal static Definition Cast { get; } = Text("cast", "Cast", row => row.Cast);
        internal static Definition Album { get; } = Text("album", "Album", row => row.Album);
        internal static Definition Artist { get; } =
            new(
                "artist",
                "Artist",
                (schema, column) => schema.SortKey(column, row => row, ArtistOrder.Instance)
            );
        internal static Definition Type { get; } =
            Text("type", "Type", row => row.Type) with { CanShrink = false };
        internal static Definition Subtitles { get; } =
            Text("subtitles", "Subtitles", row => row.Subtitles) with { CanShrink = false };
        internal static Definition Kind { get; } =
            Text("kind", "Kind", row => row.Kind) with { CanShrink = false };
        internal static Definition Year { get; } = Value("year", "Year", row => row.Entry.Year);
        internal static Definition Track { get; } = Value("track", "Track", row => row.Entry.Track);
        internal static Definition Modified { get; } =
            Value("modified", "Modified", row => row.Entry.Modified);
        internal static Definition Resolution { get; } =
            Value(
                "resolution",
                "Resolution",
                row =>
                    row.Entry.Width is { } width && row.Entry.Height is { } height
                        ? (long?)width * height
                        : null
            );
        internal static Definition Duration { get; } =
            Value("duration", "Duration", row => row.Entry.Duration) with
            {
                Alignment = HorizontalAlignment.Right,
            };
        internal static Definition Bitrate { get; } =
            Value("bitrate", "Bitrate", row => row.Entry.Bitrate) with
            {
                Alignment = HorizontalAlignment.Right,
            };
        internal static Definition Size { get; } =
            Value("size", "Size", row => row.Entry.Size) with
            {
                Alignment = HorizontalAlignment.Right,
                Width = 110,
            };
        internal static Definition Imdb { get; } = Rating(RatingSource.Imdb, "ImdbRating", 110);
        internal static Definition Tmdb { get; } = Rating(RatingSource.Tmdb, "TmdbRating", 110);
        internal static Definition RottenTomatoes { get; } =
            Rating(RatingSource.RottenTomatoes, "RottenTomatoesRating", 140);
        internal static Definition Popcornmeter { get; } =
            Rating(RatingSource.Popcornmeter, "PopcornmeterRating", 120);
        internal static Definition Metacritic { get; } =
            Rating(RatingSource.Metacritic, "MetacriticRating", 110);

        // Null keeps the table's own default width.
        internal double? Width { get; private init; }
        internal bool CanShrink { get; private init; } = true;
        internal HorizontalAlignment Alignment { get; private init; } = HorizontalAlignment.Left;

        private static Definition Text(string id, string template, Func<LibraryRow, string> key) =>
            new(
                id,
                template,
                (schema, column) =>
                    schema.SortKey(column, key, StringComparer.CurrentCultureIgnoreCase)
            );

        private static Definition Value<T>(string id, string template, Func<LibraryRow, T> key) =>
            new(id, template, (schema, column) => schema.SortKey(column, key))
            {
                CanShrink = false,
            };

        private static Definition Rating(RatingSource source, string template, double width) =>
            Value(source.Id, template, row => source.Read(row.Entry.Ratings)?.Value) with
            {
                Alignment = HorizontalAlignment.Right,
                Width = width,
            };
    }

    private sealed class ArtistOrder : IComparer<LibraryRow>
    {
        internal static ArtistOrder Instance { get; } = new();

        public int Compare(LibraryRow? left, LibraryRow? right)
        {
            var artist = string.Compare(
                left?.Artist,
                right?.Artist,
                StringComparison.CurrentCultureIgnoreCase
            );
            if (artist != 0)
                return artist;
            var album = string.Compare(
                left?.Album,
                right?.Album,
                StringComparison.CurrentCultureIgnoreCase
            );
            return album != 0 ? album : Nullable.Compare(left?.Entry.Track, right?.Entry.Track);
        }
    }
}
