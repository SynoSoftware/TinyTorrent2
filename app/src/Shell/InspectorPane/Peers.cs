using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Syno.TinyTorrent.Controls;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Torrents;
using Windows.Foundation;

namespace Syno.TinyTorrent.Shell;

public sealed partial class InspectorPane
{
    private PeerMap? _peerMap;
    private readonly TurnCallback _mapRefresh;
    private readonly TurnCallback _peerRows;
    private bool _arrangingPeers;
    private bool _peersStacked;

    // What the peer layout was last arranged for, so a refresh that changes
    // none of it sets nothing.
    private (PeerView View, bool Stacked, bool ShowsMap, double Extent)? _peerArrangement;
    private readonly Button _peerMore;

    // The peer facts each sortable column's key reads, so the table re-reads
    // only the keys of peers whose sorted value changed.
    private readonly Dictionary<Syno.TableView.Column, Peer.Properties> _peerSortFacts = [];

    // The peer subject whose rows the table holds.
    private object? _peerRowsSubject;

    // The entries the open peer menu shows. Its choices keep it open, and it keeps
    // these entries until it closes, because WinUI places a menu that grows or
    // shrinks again, which moves it away from the pointer.
    private (bool Map, bool Download)? _peerMenuShape;

    private void SortPeers<TKey>(
        Syno.TableView.Schema<Peer> schema,
        Syno.TableView.Column column,
        Func<Peer, TKey> key,
        Peer.Properties facts
    )
    {
        schema.SortKey(column, key);
        _peerSortFacts.Add(column, facts);
    }

    private void SetupPeers()
    {
        _peerMore.Flyout = MenuItems.Flyout(PeerMenu, () => Model.Text);
        _peerMore.Flyout.Closed += (_, _) => _peerMenuShape = null;
        PeerContent.ContextRequested += OnPeerContext;
        Peers.ItemContextRequested += (_, args) =>
            ShowPeerMenu(
                args.Target.TransformToVisual(PeerContent)
                    .TransformPoint(args.Position ?? new Point(0, args.Target.ActualHeight))
            );
        Peers.SelectionChanged += (_, selection) =>
            _peerMap?.Select(selection.Items);
        PeerSplit.ValueChanged += (_, value) =>
        {
            if (_arrangingPeers)
                return;
            var length = (_peersStacked ? PeerContent.ActualHeight : PeerContent.ActualWidth) - 16;
            if (length <= 0)
                return;
            var fraction = Math.Clamp(value / length, .15, .85);
            var view = _layout.View;
            if (_peersStacked)
                view = view with { Stacked = fraction };
            else
                view = view with { Side = fraction };
            _layout = _layout with { View = view };
            ArrangePeers();
        };
        PeerSplit.ValueCommitted += (_, _) => ViewChanged?.Invoke(this, EventArgs.Empty);
        RefreshPeerActions();
        ArrangePeers(fit: true);
        _mapRefresh.Request();
    }

    // Right-click anywhere in Peers that does not open a menu of its own, such as the
    // table's column headers, opens the peer-view menu.
    private void OnPeerContext(UIElement sender, ContextRequestedEventArgs args)
    {
        args.Handled = true;
        ShowPeerMenu(
            args.TryGetPosition(PeerContent, out var point)
                ? point
                : args.OriginalSource is UIElement focused
                    ? focused.TransformToVisual(PeerContent).TransformPoint(default)
                    : default
        );
    }

    // Shown from PeerContent, which every layout keeps: a menu shown from the map would
    // close when Table only removes the map, although its choices keep it open.
    private void ShowPeerMenu(Point point) =>
        _peerMore.Flyout.ShowAt(PeerContent, new FlyoutShowOptions { Position = point });

    private List<MenuEntry> PeerMenu()
    {
        var text = Model.Text;
        var view = _layout.View;
        var installed = Model.HasCities;
        var shape = _peerMenuShape ??= (view.Layout != PeerLayout.Table, !installed);
        List<MenuEntry> menu =
        [
            new MenuHeading(text.Get("peer_map", "view"), Segoe.Columns2),
            Choice(
                "PeerLayout",
                "map",
                view.Layout == PeerLayout.Map,
                view with
                {
                    Layout = PeerLayout.Map,
                }
            ),
            Choice(
                "PeerLayout",
                "table",
                view.Layout == PeerLayout.Table,
                view with
                {
                    Layout = PeerLayout.Table,
                }
            ),
            Choice(
                "PeerLayout",
                "both",
                view.Layout == PeerLayout.Both,
                view with
                {
                    Layout = PeerLayout.Both,
                }
            ),
        ];
        // The other choices change only the map.
        if (!shape.Map)
            return menu;
        menu.AddRange(
        (MenuEntry[])[
            new MenuSeparator(),
            new MenuHeading(text.Get("peer_map", "geography"), Segoe.Globe2),
            Choice(
                "PeerGeography",
                "countries",
                !view.Cities || !installed,
                view with
                {
                    Cities = false,
                }
            ),
            Choice(
                "PeerGeography",
                "cities",
                view.Cities && installed,
                view with
                {
                    Cities = true,
                },
                installed
            ),
        ]);
        if (shape.Download)
            menu.Add(
                new MenuCommand(
                    text.Get("peer_map", "download"),
                    Segoe.Download,
                    Model.DownloadCities
                )
                {
                    KeepsMenuOpen = true,
                }
            );
        // Without Windows animations the map never animates, so its choices
        // would change nothing.
        var animates = MapRenderer.SystemAnimates;
        menu.AddRange(
        (MenuEntry[])[
            new MenuSeparator(),
            new MenuSubmenu(
                text.Get("peer_map", "arc_limit"),
                Segoe.Globe2,
                new[] { 25, 50, 100, MapRenderer.DefaultLimit, 500, 1000 }.Distinct().Order().Select(limit => new MenuChoice(
                    limit.ToString("N0"), null, view.ArcLimit == limit,
                    new RelayCommand(() => SetPeerView(view with { ArcLimit = limit }), () => true))
                {
                    Group = "PeerArcLimit",
                }).ToArray()
            ),
            new MenuSubmenu(
                text.Get("peer_map", "grouping"),
                Segoe.Merge,
                (MenuEntry[])[
                    Grouping("grouping_none", MapGrouping.None),
                    Grouping("grouping_small", MapGrouping.Small),
                    Grouping("grouping_medium", MapGrouping.Medium),
                    Grouping("grouping_large", MapGrouping.Large),
                ]
            ),
            new MenuSubmenu(
                text.Get("peer_map", "animation"),
                Segoe.Play,
                (MenuEntry[])[
                    Animation("animation_off", MapAnimation.Off),
                    Animation("animation_slow", MapAnimation.Slow),
                    Animation("animation_normal", MapAnimation.Normal),
                    Animation("animation_fast", MapAnimation.Fast),
                ]
            )
            {
                IsEnabled = animates,
            },
            new MenuSubmenu(
                text.Get("peer_map", "total_dots"),
                Segoe.Grid3x3,
                (MenuEntry[])[
                    DotTotal("dots_low", MapDotTotal.Low),
                    DotTotal("dots_normal", MapDotTotal.Normal),
                    DotTotal("dots_high", MapDotTotal.High),
                ]
            )
            {
                IsEnabled = animates && view.Animation != MapAnimation.Off,
            },
        ]);
        menu.Add(
            new MenuSubmenu(
                text.Get("peer_map", "speed_position"),
                Segoe.Move,
                (MenuEntry[])[
                    Choice(
                        "PeerSpeedCorner",
                        "top_left",
                        view.SpeedCorner == MapCorner.TopLeft,
                        view with { SpeedCorner = MapCorner.TopLeft }
                    ),
                    Choice(
                        "PeerSpeedCorner",
                        "bottom_left",
                        view.SpeedCorner == MapCorner.BottomLeft,
                        view with { SpeedCorner = MapCorner.BottomLeft }
                    ),
                    Choice(
                        "PeerSpeedCorner",
                        "bottom_right",
                        view.SpeedCorner == MapCorner.BottomRight,
                        view with { SpeedCorner = MapCorner.BottomRight }
                    ),
                ]
            )
        );
        return menu;

        MenuChoice Animation(string key, MapAnimation animation) =>
            Choice(
                "PeerAnimation",
                key,
                view.Animation == animation,
                view with
                {
                    Animation = animation,
                }
            );

        MenuChoice DotTotal(string key, MapDotTotal total) =>
            Choice("PeerDotTotal", key, view.DotTotal == total, view with { DotTotal = total });

        MenuChoice Grouping(string key, MapGrouping grouping) =>
            Choice(
                "PeerGrouping",
                key,
                view.Grouping == grouping,
                view with
                {
                    Grouping = grouping,
                }
            );

        MenuChoice Choice(
            string group,
            string key,
            bool selected,
            PeerView choice,
            bool enabled = true
        ) =>
            new(
                text.Get("peer_map", key),
                null,
                selected,
                new RelayCommand(() => SetPeerView(choice), () => enabled)
            )
            {
                Group = group,
            };
    }

    private void SetPeerView(PeerView view)
    {
        if (_layout.View == view)
            return;
        LayoutChanged?.Invoke(this, EventArgs.Empty);
        _layout = _layout with { View = view };
        ArrangePeers(fit: true);
        _mapRefresh.Request();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshPeerActions()
    {
        var text = Model.Text;
        IconButton.Name(_peerMore, text.Get("peer_map", "options"));
        if (PeerSplit is not null)
            AutomationProperties.SetName(PeerSplit, text.Get("peer_map", "resize"));
        if (MapClose is not null)
        {
            IconButton.Name(MapClose, text.Get("peer_map", "close_map"));
            IconButton.Name(TableClose, text.Get("peer_map", "close_table"));
        }
    }

    private void CloseMap(object sender, RoutedEventArgs args)
    {
        SetPeerView(_layout.View with { Layout = PeerLayout.Table });
        TableClose.Focus(FocusState.Programmatic);
    }

    private void CloseTable(object sender, RoutedEventArgs args)
    {
        SetPeerView(_layout.View with { Layout = PeerLayout.Map });
        MapClose.Focus(FocusState.Programmatic);
    }

    private void OnPeerSize(object sender, SizeChangedEventArgs args) => ArrangePeers(fit: true);

    // A cell's tooltip reads its row as MainWindow.OnStatusTip explains.
    private void OnPeerDownTip(FrameworkElement sender, object args) =>
        ((ToolTip)sender).Content = (sender.DataContext as Peer)?.DownloadHint;

    private void OnPeerUpTip(FrameworkElement sender, object args) =>
        ((ToolTip)sender).Content = (sender.DataContext as Peer)?.UploadHint;

    private void OnPeerStateTip(FrameworkElement sender, object args) =>
        ((ToolTip)sender).Content = (sender.DataContext as Peer)?.StateHint;

    // A known client needs no explanation, so its tooltip still opens but draws
    // nothing. Loading runs in the layout before the first frame of each open, so
    // the opacity applies from that frame; a collapsed ToolTip would skip Loading.
    private void OnPeerClientTip(FrameworkElement sender, object args)
    {
        var tip = (ToolTip)sender;
        tip.Content = (sender.DataContext as Peer)?.UnknownClientHint;
        tip.Opacity = tip.Content is null ? 0 : 1;
    }

    private void OnPeerConnectionTip(FrameworkElement sender, object args) =>
        ((ToolTip)sender).Content = (sender.DataContext as Peer)?.ConnectionHint;

    private void ArrangePeers(bool fit = false)
    {
        if (PeerContent is null || _arrangingPeers)
            return;
        _arrangingPeers = true;
        try
        {
            var view = _layout.View;
            var combined = view.Layout == PeerLayout.Both;
            if (fit && combined)
            {
                var width = PeerContent.ActualWidth;
                var height = PeerContent.ActualHeight;
                var side = MapViewport.FitScale(
                    new Size(Math.Max(0, width - 16) * (1 - view.Side), height)
                );
                var below = MapViewport.FitScale(
                    new Size(width, Math.Max(0, height - 16) * (1 - view.Stacked))
                );
                if (side != below)
                    _peersStacked = below > side;
            }
            var stacked = combined && _peersStacked;
            var showsMap =
                view.Layout != PeerLayout.Table
                && Model.Section == InspectorSection.Peers
                && Model.IsVisible
                && Model.HasContent
                && _library is null;
            var extent = Math.Max(
                0,
                (stacked ? PeerContent.ActualHeight : PeerContent.ActualWidth) - 16
            );
            // StopTracking takes the map out without arranging.
            var drawn = showsMap
                ? _peerMap is not null && ReferenceEquals(PeerDrawing.Content, _peerMap)
                : PeerDrawing.Content is null;
            if (_peerArrangement == (view, stacked, showsMap, extent) && drawn)
            {
                return;
            }
            _peerArrangement = (view, stacked, showsMap, extent);
            if (Peers.Visibility == Visibility.Collapsed && view.Layout != PeerLayout.Map)
                Peers.RefreshView();
            Peers.Visibility =
                view.Layout == PeerLayout.Map ? Visibility.Collapsed : Visibility.Visible;
            TableCloseSurface.Visibility = Peers.Visibility;
            PeerSurface.Visibility = showsMap ? Visibility.Visible : Visibility.Collapsed;
            PeerRates.HorizontalAlignment = view.SpeedCorner == MapCorner.BottomRight
                ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            PeerTotals.HorizontalAlignment = PeerRates.HorizontalAlignment;
            PeerDetail.HorizontalAlignment = PeerRates.HorizontalAlignment;
            PeerRates.VerticalAlignment = view.SpeedCorner == MapCorner.TopLeft
                ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            PeerSplit.Visibility = combined ? Visibility.Visible : Visibility.Collapsed;
            Grid.SetRow(Peers, stacked ? 2 : 0);
            Grid.SetColumn(Peers, combined && !stacked ? 2 : 0);
            Grid.SetRow(TableCloseSurface, Grid.GetRow(Peers));
            Grid.SetColumn(TableCloseSurface, Grid.GetColumn(Peers));
            Grid.SetRow(PeerSplit, stacked ? 1 : 0);
            Grid.SetColumn(PeerSplit, stacked ? 0 : 1);
            PeerSplit.Orientation = stacked ? Orientation.Horizontal : Orientation.Vertical;
            var fraction = stacked ? view.Stacked : view.Side;
            for (var index = 0; index < 3; index++)
            {
                PeerContent.RowDefinitions[index].Height = Length(
                    index,
                    combined && stacked,
                    fraction
                );
                PeerContent.ColumnDefinitions[index].Width = Length(
                    index,
                    combined && !stacked,
                    fraction
                );
            }
            PeerSplit.SetBounds(extent * .15, extent * .85, extent * fraction);
            if (showsMap)
            {
                if (_peerMap is null)
                {
                    _peerMap = new PeerMap(Model.Map);
                    _peerMap.Select(Peers.Selection.Items);
                    _peerMap.PlacesChanged += (_, places) => ChoosePlaces(places);
                    _peerMap.DotBytesChanged += (_, _) => ShowSpeedLine();
                    _peerMap.DescribedChanged += (_, _) => ShowSpeedLine();
                }
                _peerMap.SetAnimation(view.Animation, view.DotTotal);
                _peerMap.SetArcLimit(view.ArcLimit);
                _peerMap.SetGrouping(view.Grouping);
                if (!ReferenceEquals(PeerDrawing.Content, _peerMap))
                    PeerDrawing.Content = _peerMap;
            }
            else
            {
                PeerDrawing.Content = null;
                if (view.Layout == PeerLayout.Table)
                {
                    // Without the map nothing shows or clears its chosen places.
                    _peerMap = null;
                    ChoosePlaces(null);
                }
            }
        }
        finally
        {
            _arrangingPeers = false;
        }

        static GridLength Length(int index, bool split, double fraction) =>
            index switch
            {
                0 => new GridLength(split ? 1 - fraction : 1, GridUnitType.Star),
                1 => new GridLength(split ? 16 : 0),
                _ => split ? new GridLength(fraction, GridUnitType.Star) : new GridLength(0),
            };
    }

    private void RefreshMap()
    {
        if (!ShowsMap)
        {
            return;
        }
        ShowTransfer();
        ShowSpeedLine();
        var cities = _layout.View.Cities && Model.HasCities;
        // Chosen places belong to one map detail.
        if (Model.Map.Cities != cities)
        {
            ChoosePlaces(null);
        }
        Model.UpdateMap(cities);
    }

    private bool ShowsMap =>
        IsLoaded
        && _peerMap is not null
        && _library is null
        && Model.Section == InspectorSection.Peers
        && Model.IsVisible
        && !Model.IsReplacing
        && ReferenceEquals(PeerDrawing.Content, _peerMap);

    private void ShowTransfer()
    {
        PeerTransfer.Text = Model.Text;
        PeerTransfer.Download = Model.DownloadText;
        PeerTransfer.Upload = Model.UploadText;
        PeerTransfer.Description = Model.Text.Format("peer_map", "speed_hint", Model.DownloadText, Model.UploadText);
    }

    // The person's place choice changes which peers show, and that does not
    // wait for the table's settle.
    private void ChoosePlaces(IReadOnlySet<PeerPlace>? places)
    {
        Model.Places = places;
    }

    private void OnPeersWithdrawn(object? sender, EventArgs args) => Peers?.Withdraw();

    // The table's one delivery: its rows, a new list only after a join, a
    // leave or a chosen place, and the peers whose sorted value changed. It
    // comes after the input that changed them, without refreshing the rest of
    // the pane. A skipped delivery leaves the changed peers for the next one; a
    // map-only or unsorted table reads every sort key when it shows or sorts.
    private void DeliverPeerRows()
    {
        if (
            !IsLoaded
            || Peers is null
            || _library is not null
            || Model.Section != InspectorSection.Peers
            || !Model.IsVisible
            || Model.IsReplacing
            || Model.FindsShownPeers
        )
        {
            return;
        }
        Peers.ItemsSource = Model.ShownPeers;
        var sorted = _layout.View.Layout != PeerLayout.Map && Peers.Sort is { } sort
            ? _peerSortFacts[sort.Column]
            : Peer.Properties.None;
        var changed = Model.TakeChangedRows(sorted);
        // The table keeps the sort keys of rows that stay in its source, and
        // a new subject drops the changes the table had not taken, so the
        // rows of a new subject have every key read again.
        if (!ReferenceEquals(_peerRowsSubject, Model.PeerSubject))
        {
            _peerRowsSubject = Model.PeerSubject;
            if (sorted != Peer.Properties.None)
            {
                Peers.RefreshView();
            }
        }
        else if (changed.Count > 0)
        {
            Peers.RefreshView(changed);
        }
    }

    // The line under the speed totals shows the place the map describes, and
    // otherwise the dot legend.
    private void ShowSpeedLine()
    {
        var text = Model.Text;
        var place = _peerMap?.Described;
        PlaceSpeed.Visibility = place is null ? Visibility.Collapsed : Visibility.Visible;
        if (place is not null)
        {
            var totals = place.Totals;
            PlaceName.Text = place.Name;
            PlaceConnectionCount.Text = text.FormatCount("peer_map", "connections", totals.Connections);
            PlaceConnections.Visibility = totals.Connections > 0 ? Visibility.Visible : Visibility.Collapsed;
            PlaceDownloadRate.Text = TransferPair.Amount(text, "download", text.Rate(totals.Down));
            PlaceDownload.Visibility = totals.Down > 0 ? Visibility.Visible : Visibility.Collapsed;
            PlaceUploadRate.Text = TransferPair.Amount(text, "upload", text.Rate(totals.Up));
            PlaceUpload.Visibility = totals.Up > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        var dot = place is null ? _peerMap?.DotBytes : null;
        DotScale.Visibility = dot is null ? Visibility.Collapsed : Visibility.Visible;
        if (dot is not { } bytes)
            return;
        var amount = text.Bytes(bytes);
        DotAmount.Text = text.Format("peer_map", "dot", amount);
        var hint = text.Get("peer_map", "dot_hint");
        // A new tooltip value replaces the ToolTip object, so an unchanged hint is not set again.
        if (!Equals(ToolTipService.GetToolTip(DotScale), hint))
        {
            ToolTipService.SetToolTip(DotScale, hint);
            AutomationProperties.SetHelpText(DotScale, hint);
        }
    }
}
