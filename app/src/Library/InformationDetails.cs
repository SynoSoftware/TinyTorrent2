using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Syno.TinyTorrent.Controls;
using Windows.Foundation;
using Windows.UI.ViewManagement;

namespace Syno.TinyTorrent.Library;

/// <summary>The Inspector's Info page: what a video or a music file contains.</summary>
internal sealed partial class InformationDetails : Details
{
    private const double SectionMinimum = 1040;
    private readonly ScrollViewer _viewport;
    private readonly StackPanel _left = new() { Spacing = Fluent.Size200 };
    private readonly StackPanel _right = new();
    private readonly FieldColumns _fields;
    private readonly FieldColumns _sections;
    private readonly Description? _description;
    private readonly Field? _metadata;
    private readonly Field? _fetchMessage;
    private IReadOnlyList<Episode>? _shownEpisodes;
    private VideoChoice? _shownSeries;
    private readonly UISettings _uiSettings = new();
    private double _columnWidth = double.NaN;
    private double _columnScale = double.NaN;
    private double _columnHeight;

    /// <param name="viewport">The view that scrolls the page, whose height the cast fits.</param>
    internal InformationDetails(Browser browser, LibraryRow row, ScrollViewer viewport)
        : base(browser, row)
    {
        _viewport = viewport;
        Card.HeaderStyle = (Style)
            Application.Current.Resources["TinyTorrentSurfaceTitleTextStyle"];
        var kind = row.Entry.Kind == FileKind.Video ? row.Type : row.Kind;
        if (kind.Length > 0)
        {
            Card.HeaderDetail = new TextBlock
            {
                Text = kind,
                Style = (Style)Application.Current.Resources["TinyTorrentTitleDetailTextStyle"],
            };
        }
        _fields = new FieldColumns
        {
            Primary = _left,
            Spacing = Fluent.Size320,
            StackSpacing = Fluent.Size200,
            SecondaryWidth = new GridLength(384),
            SeparateSecondary = true,
        };
        _sections = new FieldColumns
        {
            WidthReference = _fields,
            MinimumWidth = SectionMinimum,
            Spacing = Fluent.Size320,
            StackSpacing = Fluent.Size200,
        };
        if (row.Entry.Kind == FileKind.Audio)
        {
            AddMusic();
        }
        else
        {
            if (!row.Entry.HasMetadata)
            {
                // The action sits at the heading's far right, not at the
                // edge of the left column, where it would float mid-pane.
                Card.Action = MetadataActions.Button(browser);
                _metadata = Labelled("metadata", Segoe.ScanSearch, Value(string.Empty));
                _left.Children.Add(_metadata);
            }
            AddRatings();
            if (row.Entry.HasMetadata)
            {
                _description = new Description(this);
            }
            _fetchMessage = Labelled("metadata", Segoe.ScanSearch, Value(string.Empty));
            _left.Children.Add(_fetchMessage);
        }
        if (row.Year.Length > 0)
        {
            _right.Children.Add(Labelled("year", Segoe.Calendar, LinkedValue("year", row.Year)));
        }
        AddGenres();
        if (_description is null)
        {
            _fields.SizeChanged += (_, args) =>
            {
                if (args.PreviousSize.Width != args.NewSize.Width)
                {
                    _sections.InvalidateMeasure();
                }
            };
        }
        else
        {
            _sections.WidthReference = null;
            _viewport.SizeChanged += OnViewportSizeChanged;
        }
        _left.Children.Add(_sections);
        Card.Content = _fields;
        Refresh();
    }

    internal override void Refresh()
    {
        RefreshHeading();
        if (_metadata is { } metadata)
        {
            SetValue(metadata, Browser.AutomaticWait ?? Text.Get("library", "no_metadata"));
        }
        if (_description is { } description)
        {
            description.Refresh();
            var synopsis = description.Synopsis.Visibility == Visibility.Visible
                ? description.Synopsis
                : null;
            var cast = description.Cast.Visibility == Visibility.Visible ? description.Cast : null;
            ShowSections(synopsis, cast);
        }
        // Facts wait hidden for the detail read, so the column shows only once
        // one of its fields has a value.
        var secondary = _right.Children.Any(child => child.Visibility == Visibility.Visible)
            ? _right
            : null;
        if (!ReferenceEquals(_fields.Secondary, secondary))
        {
            _fields.Secondary = secondary;
        }
        _columnWidth = double.NaN;
        RefreshFetch();
        RefreshCommands();
        InvalidateMeasure();
    }

    internal override void RefreshFetch()
    {
        if (_fetchMessage is { } field)
        {
            SetValue(field, Browser.FetchMessage);
        }
    }

    public override void Dispose()
    {
        _viewport.SizeChanged -= OnViewportSizeChanged;
        base.Dispose();
    }

    private void RefreshHeading()
    {
        if (
            _shownEpisodes is not null
            && _shownEpisodes.SequenceEqual(Browser.Episodes)
            && _shownSeries == Browser.Series
        )
        {
            return;
        }
        var episodes = Browser.Episodes.ToArray();
        _shownEpisodes = episodes;
        _shownSeries = Browser.Series;
        var title = string.Join(
            " · ",
            episodes.Select(episode => episode.Name).Where(name => name.Length > 0)
        );
        Card.Header = title.Length > 0 ? title : Row.Title;
        Card.Detail =
            episodes.Length > 0 && _shownSeries is { } series
                ? EpisodeContext(series, episodes)
                : null;
    }

    private TextBlock EpisodeContext(VideoChoice series, IReadOnlyList<Episode> episodes)
    {
        var context = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        context.Inlines.Add(
            FilterLink("series", series.Title, () => Browser.FilterSeries(series))
        );
        foreach (var season in episodes.GroupBy(episode => episode.Season))
        {
            context.Inlines.Add(new Run { Text = Store.Separator });
            context.Inlines.Add(
                FilterLink(
                    "season",
                    Text.Format("library", "season_number", season.Key),
                    () => Browser.FilterSeries(series, season.Key)
                )
            );
            context.Inlines.Add(
                new Run
                {
                    Text =
                        Store.Separator
                        + Text.Format(
                            "library",
                            season.Count() > 1 ? "episode_numbers" : "episode_number",
                            string.Join(", ", season.Select(episode => episode.Number))
                        ),
                }
            );
        }
        Trimming.SetToolTipText(
            context,
            series.Title
                + Store.Separator
                + string.Join(
                    Store.Separator,
                    episodes.Select(episode => $"S{episode.Season:00}E{episode.Number:00}")
                )
        );
        Trimming.SetShowsToolTip(context, true);
        return context;
    }

    private void AddMusic()
    {
        var artist = LinkedSection("artist", Row.Artist, Segoe.Users);
        var album = LinkedSection("album", Row.Album, Segoe.Disc);
        ShowSections(artist, album);
        AddValue(_right, "track", Row.Track, Segoe.ListMusic);
        AddValue(_right, "duration", Row.Duration, Segoe.Clock);
        if (
            artist is null
            && album is null
            && _right.Children.Count == 0
            && Row.Year.Length == 0
            && Row.Genres.Length == 0
        )
        {
            AddValue(_left, "tags", Text.Get("library", "no_tags"), Segoe.Music);
        }
    }

    // One section alone takes the first place. An element has one parent, so
    // both places are emptied before a section moves between them.
    private void ShowSections(Controls.Section? first, Controls.Section? second)
    {
        var primary = first ?? second;
        var secondary = first is null ? null : second;
        if (
            ReferenceEquals(_sections.Primary, primary)
            && ReferenceEquals(_sections.Secondary, secondary)
        )
        {
            return;
        }
        _sections.Primary = _sections.Secondary = null;
        _sections.Primary = primary;
        _sections.Secondary = secondary;
    }

    // Each site's score sits on its own scale, so the sites stay separate
    // values in one field rather than being combined.
    private void AddRatings()
    {
        var ratings = new WrapPanel { ColumnSpacing = Fluent.Size120, RowSpacing = Fluent.Size40 };
        foreach (var source in RatingSource.All)
        {
            var rating = Row.RatingText(source);
            if (rating.Length == 0)
            {
                continue;
            }
            var block = Listed(
                Value(
                    Text.Format("library", "site_rating", Text.Get("library", source.Id), rating)
                )
            );
            Trimming.SetShowsToolTip(block, false);
            ToolTipService.SetToolTip(block, Row.RatingTip(source));
            ratings.Children.Add(block);
        }
        AddList("ratings", Segoe.Star, ratings);
    }

    private void AddGenres()
    {
        var genres = new WrapPanel { ColumnSpacing = Fluent.Size120, RowSpacing = Fluent.Size40 };
        foreach (
            var genre in Row.Genres.Split(Store.Separator, StringSplitOptions.RemoveEmptyEntries)
        )
        {
            var link = Listed(LinkedValue("genres", genre));
            link.TextWrapping = TextWrapping.Wrap;
            link.TextTrimming = TextTrimming.None;
            genres.Children.Add(link);
        }
        AddList("genres", Segoe.Tag, genres);
    }

    private void AddList(string key, string glyph, WrapPanel values)
    {
        if (values.Children.Count > 0)
        {
            var field = Labelled(key, glyph, values);
            field.VerticalContentAlignment = VerticalAlignment.Top;
            _right.Children.Add(field);
        }
    }

    // Listed values keep the full line box, as a confirmation's fact lines
    // do, so the list's four-pixel gap separates whole lines. The tight
    // bounds of a single value leave stacked lines almost touching.
    private static TextBlock Listed(TextBlock block)
    {
        block.TextLineBounds = TextLineBounds.Full;
        return block;
    }

    private TextBlock LinkedValue(string key, string value)
    {
        var block = Value(value);
        block.Inlines.Clear();
        block.IsTextSelectionEnabled = false;
        block.Inlines.Add(FilterLink(key, value));
        return block;
    }

    private Controls.Section? LinkedSection(string key, string value, string glyph)
    {
        if (value.Length == 0)
        {
            return null;
        }
        var block = LinkedValue(key, value);
        block.Style = (Style)Application.Current.Resources["TinyTorrentBodyTextStyle"];
        block.TextWrapping = TextWrapping.Wrap;
        block.TextTrimming = TextTrimming.None;
        return new Controls.Section
        {
            Header = Text.Get("library", key),
            Glyph = glyph,
            Content = block,
        };
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (_description is not { } description)
        {
            return base.MeasureOverride(availableSize);
        }
        var hasWidth = FieldColumns.Fits(availableSize.Width, SectionMinimum);
        var scale = _uiSettings.TextScaleFactor;
        Size size;
        if (hasWidth && (_columnWidth != availableSize.Width || _columnScale != scale))
        {
            SetCastColumns(description.Names, true);
            size = base.MeasureOverride(availableSize);
            // Cache by width and text scale so a stacked fallback does not
            // remeasure both arrangements on every layout pass.
            _columnWidth = availableSize.Width;
            _columnScale = scale;
            _columnHeight = _sections.DesiredSize.Height;
        }
        else
        {
            size = base.MeasureOverride(availableSize);
        }
        var overhead = Card.DesiredSize.Height - _fields.DesiredSize.Height;
        foreach (var child in _left.Children)
        {
            if (ReferenceEquals(child, _sections))
            {
                break;
            }
            if (child.Visibility != Visibility.Collapsed)
            {
                overhead += child.DesiredSize.Height + _left.Spacing;
            }
        }
        var columns = hasWidth && _columnHeight <= Math.Max(0, _viewport.ActualHeight - overhead);
        if (SetCastColumns(description.Names, columns))
        {
            size = base.MeasureOverride(availableSize);
        }
        return size;
    }

    private bool SetCastColumns(WrapPanel names, bool columns)
    {
        var minimum = columns ? 0 : double.PositiveInfinity;
        if (_sections.MinimumWidth == minimum)
        {
            return false;
        }
        _sections.MinimumWidth = minimum;
        names.Orientation = columns ? Orientation.Vertical : Orientation.Horizontal;
        names.InvalidateMeasure();
        _sections.InvalidateMeasure();
        return true;
    }

    private void OnViewportSizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (args.PreviousSize.Height != args.NewSize.Height)
        {
            InvalidateMeasure();
        }
    }

    /// <summary>
    /// What a video's metadata adds to the page. The Inspector reads these
    /// facts after it opens, so each one waits hidden until it has a value.
    /// </summary>
    private sealed class Description
    {
        private readonly InformationDetails _page;
        private readonly TextBlock _synopsis = new()
        {
            Style = (Style)Application.Current.Resources["TinyTorrentBodyTextStyle"],
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
        };
        private readonly Field _boxOffice;
        private readonly Field _certification;
        private readonly Field _directors;
        private string _shownCast = string.Empty;

        internal Description(InformationDetails page)
        {
            _page = page;
            Synopsis = new Controls.Section
            {
                Header = page.Text.Get("library", "synopsis"),
                Glyph = Segoe.AlignLeft,
                Content = _synopsis,
            };
            Cast = new Controls.Section
            {
                Header = page.Text.Get("library", "cast"),
                Glyph = Segoe.Users,
                Content = Names,
            };
            _boxOffice = AddFact("box_office", Segoe.Ticket);
            _certification = AddFact("certification", Segoe.ShieldCheck);
            _directors = AddFact("directors_one", Segoe.Clapperboard);
        }

        internal Controls.Section Synopsis { get; }
        internal Controls.Section Cast { get; }

        /// <summary>The names in <see cref="Cast"/>, which the page arranges by its room.</summary>
        internal WrapPanel Names { get; } =
            new()
            {
                Orientation = Orientation.Vertical,
                ColumnSpacing = Fluent.Size120,
                RowSpacing = Fluent.Size40,
            };

        internal void Refresh()
        {
            var browser = _page.Browser;
            if (_synopsis.Text != browser.Synopsis)
            {
                _synopsis.Text = browser.Synopsis;
            }
            Synopsis.Visibility =
                browser.Synopsis.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            Cast.Visibility = browser.Cast.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_shownCast != browser.Cast)
            {
                _shownCast = browser.Cast;
                Names.Children.Clear();
                foreach (var name in Split(browser.Cast))
                {
                    Names.Children.Add(Listed(Value(name)));
                }
            }
            SetValue(_boxOffice, browser.BoxOffice);
            SetValue(_certification, browser.Certification);
            SetValue(_directors, browser.Directors);
            _directors.Label = _page.Text.FormatCount(
                "library",
                "directors",
                Split(browser.Directors).Length
            );
        }

        private Field AddFact(string key, string glyph)
        {
            var field = _page.Labelled(key, glyph, Value(string.Empty));
            field.Visibility = Visibility.Collapsed;
            _page._right.Children.Add(field);
            return field;
        }

        private static string[] Split(string names) =>
            names.Split(Store.Separator, StringSplitOptions.RemoveEmptyEntries);
    }
}
