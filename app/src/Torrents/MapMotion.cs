using System.Diagnostics;
using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Dispatching;
using Syno.TinyTorrent.Shared;
using Windows.UI;
using static Syno.TinyTorrent.Torrents.MapModel;
using static Syno.TinyTorrent.Torrents.MapPicture;

namespace Syno.TinyTorrent.Torrents;

/// <summary>
/// The peer map on screen: the latest picture of the map with the moving dots
/// over it. <see cref="MapPainter"/> prepares and rasterizes the map on its own
/// thread; Win2D's game loop presents completed pictures and advances dots
/// without waiting for that worker or the UI.
/// </summary>
/// <remarks>
/// The map draws in this layer rather than on a canvas under it, because a
/// WinUI 3 swap chain covers what lies under it: through its transparent
/// pixels only the window's backdrop shows.
/// </remarks>
internal sealed class MapMotion : IDisposable
{
    /// <summary>
    /// The step of the map's motion: the render worker waits at least one frame
    /// between pictures, and the game loop stays awake through a wait of up to two.
    /// </summary>
    internal static readonly TimeSpan Frame = TimeSpan.FromMilliseconds(33);

    /// <summary>The smallest dot size, which the legend shows before the first traffic.</summary>
    internal const long SmallestDot = 1024;

    private readonly MapPainter _painter;

    private readonly DispatcherQueue _dispatcher;
    // UI thread only.
    private readonly DispatcherQueueTimer _wake;

    // Shared by the UI thread and the game loop, as immutable values that are replaced whole. The
    // UI thread writes the input, view and surface. During a followed drag the game loop writes
    // the view, under _gate and only while that drag still holds. _gate is taken before the
    // painter's own gate and never inside it.
    private readonly object _gate = new();
    private Input? _input;
    private MapView? _view;
    private MapPainter.Surface? _surface;
    // Replaced whole, and only under _gate. Only the game loop calls its
    // pointer and changes the viewport of the instance it read.
    private Drag? _drag;
    // Written by the game loop.
    private Displayed? _displayed;
    private volatile bool _idle = true;
    private volatile bool _disposed;
    private long _revision;
    private int _newSurface;

    // The game loop owns simulation and publishes detached display state.
    private readonly MapDots _dots = new(SmallestDot);
    private MapPainter.Completed? _shown;
    private Scene? _scene;
    private Traffic? _applied;
    private (Traffic? Traffic, MapView? View, bool Visible) _visibility;
    private int _drawn;
    private (long? Bytes, double Total) _reported;
#if CAPTURE
    private int _frames;
    private int _pictures;
    private long _cycles;
    private MapView? _drawnView;
    private MapPainter.Completed? _drawnPicture;

    internal MapView? DrawnView => Volatile.Read(ref _drawnView);
    internal int DrawnRoutes => Volatile.Read(ref _drawnPicture)?.Scene?.Traffic.Routes.Count ?? 0;
    internal int DrawnVisibleRoutes { get; private set; }
    internal int KnownLocations => Volatile.Read(ref _drawnPicture)?.Input?.Model.Destinations.Count ?? 0;
    internal int DrawnLocations { get; private set; }
    internal (int Count, DestinationKey? Route, bool Upload, long Start, double Progress) DrawnDots { get; private set; }

    internal bool ShowsConnections(object subject, int peers)
    {
        var picture = Volatile.Read(ref _drawnPicture);
        return picture?.Input?.Model is { } model && ReferenceEquals(model.Subject, subject)
            && model.Countries.Values.Sum(group => group.Count) == peers
            && picture?.Scene?.Traffic.Routes.Count > 0;
    }

    /// <summary>The subject and peer count of the picture drawn last, read on the game loop thread.</summary>
    internal (object Subject, int Peers)? DrawnSubject => Volatile.Read(ref _drawnPicture)?.Input?.Model is { } model
        ? (model.Subject, model.Countries.Values.Sum(group => group.Count)) : null;

    /// <summary>
    /// The CPU cycles the game loop thread had used at its latest update,
    /// which counts the previous frame's present.
    /// </summary>
    internal long Cycles => Volatile.Read(ref _cycles);

    /// <summary>The frames the game loop has drawn with dots in flight.</summary>
    internal int Frames => Volatile.Read(ref _frames);

    /// <summary>The frames the game loop has drawn with a new picture of the map.</summary>
    internal int Pictures => Volatile.Read(ref _pictures);

    /// <summary>Whether the game loop is paused, waiting for the next dot.</summary>
    internal bool Paused => Control.Paused;

    /// <summary>The scene and dots, read across threads for a capture report only.</summary>
    internal string State =>
        $"scene={_scene is not null} routes={_scene?.Traffic.Routes.Count}"
        + $" bytes={_dots.Bytes} total={_dots.Total} flying={_dots.Flying.Count} paused={Control.Paused}";
#endif

    internal MapMotion(DispatcherQueue dispatcher, Dictionary<string, Geography.Country> world)
    {
        _dispatcher = dispatcher;
        _wake = dispatcher.CreateTimer();
        _wake.IsRepeating = false;
        _wake.Tick += (_, _) => Wake();
        Control = new CanvasAnimatedControl
        {
            ClearColor = Microsoft.UI.Colors.Transparent,
            IsHitTestVisible = false,
            // A new picture shows at the next display refresh, so panning and
            // zooming keep the display's rate.
            IsFixedTimeStep = false,
            Opacity = 0,
        };
        // Raised for each new device or DPI, which makes a new surface.
        Control.CreateResources += (_, _) =>
        {
            _dispatcher.TryEnqueue(NewSurface);
        };
        Control.Update += OnUpdate;
        Control.Draw += OnDraw;
        Control.GameLoopStopped += OnStopped;
        _painter = new(dispatcher, world, Wake);
    }

    /// <summary>The control that shows the map, to place where the map goes.</summary>
    internal CanvasAnimatedControl Control { get; }

    /// <summary>
    /// Raised on the UI thread with the bytes one dot stands for, null before
    /// the first traffic, and the total rate of the routes that carry dots.
    /// </summary>
    internal event Action<long?, double>? Measured;

    /// <summary>Raised on the UI thread when the displayed places, their highlight or the surface change.</summary>
    internal event Action? DisplayChanged;

    internal Task Ready => _painter.Ready;
    internal Task Released => _painter.Released;
    internal Displayed? Display => !_disposed && Volatile.Read(ref _displayed) is { } displayed
        && ReferenceEquals(displayed.Surface, Volatile.Read(ref _surface)) ? displayed : null;

    internal sealed record Displayed(MapRenderer.Inspection Inspection, MapView View, object Surface);

    internal sealed record Input
    {
        internal required Presentation Model { get; init; }
        internal required MapRenderer.Palette Palette { get; init; }
        internal required MapModel.Selection Selection { get; init; }
        internal IReadOnlySet<PeerPlace>? Chosen { get; init; }
        internal DestinationKey? Pointed { get; init; }
        internal required Color Background { get; init; }
        internal MapAnimation Animation { get; init; }
        internal MapDotTotal DotTotal { get; init; }
        internal int ArcLimit { get; init; }
        internal bool Animates { get; init; }
        internal bool HighContrast { get; init; }
    }

    /// <summary>A drag the game loop follows: the map point it keeps under the pointer, on its own copy of the view.</summary>
    private sealed record Drag(Vector2 Grip, Func<Vector2?> Pointer, MapViewport Viewport);

#if CAPTURE
    internal event Action<double>? FrameMeasured
    {
        add => _painter.FrameMeasured += value;
        remove => _painter.FrameMeasured -= value;
    }

    internal event Action<string, double>? WorkMeasured
    {
        add => _painter.WorkMeasured += value;
        remove => _painter.WorkMeasured -= value;
    }

    internal Action<CancellationToken>? DrawingStarted
    {
        get => _painter.DrawingStarted;
        set => _painter.DrawingStarted = value;
    }

    internal Action<MapView>? PicturePublished
    {
        get => _painter.PicturePublished;
        set => _painter.PicturePublished = value;
    }

    internal MapRenderer? Renderer => _painter.Renderer;

    internal Task CaptureBarrier() => _painter.CaptureBarrier();

    internal void CaptureRedraw()
    {
        _painter.CaptureRedraw();
        Changed();
    }

    internal Task CaptureDraw(MapView view, Color background, Func<CanvasDrawingSession, bool> draw)
    {
        var drawn = _painter.CaptureDraw(_surface!, view, background, draw);
        Wake();
        return drawn;
    }
#endif

    internal void Navigate(MapView view)
    {
        if (_disposed)
        {
            return;
        }
        lock (_gate)
        {
            if (_drag is { } drag)
            {
                Volatile.Write(ref _drag, drag with { Viewport = MapViewport.From(view) });
                return;
            }
        }
        if (view == Volatile.Read(ref _view))
        {
            return;
        }
        Volatile.Write(ref _view, view);
        Changed();
    }

    /// <summary>
    /// Lets the game loop move the view for a drag, keeping the map point
    /// <paramref name="grip"/> under the position that <paramref name="pointer"/>
    /// returns once per frame. Called on the UI thread.
    /// </summary>
    /// <remarks>
    /// <paramref name="pointer"/> runs on the game loop's thread and returns
    /// the position in DIPs of the map control, or null once the button is up;
    /// the view then stays where it is. Until <see cref="Release"/>,
    /// <see cref="Navigate"/> keeps the view's centre and takes only its size,
    /// zoom and meridian, at the next frame.
    /// </remarks>
    /// <returns>False when the map is disposed or has no view yet; the caller then moves the view itself.</returns>
    internal bool Follow(Vector2 grip, Func<Vector2?> pointer)
    {
        lock (_gate)
        {
            if (_disposed || _view is not { } view)
            {
                return false;
            }
            Volatile.Write(ref _drag, new Drag(grip, pointer, MapViewport.From(view)));
        }
        Wake();
        return true;
    }

    /// <summary>
    /// Ends the drag that <see cref="Follow"/> started. Called on the UI
    /// thread; after it, <see cref="Navigate"/> sets the view again.
    /// </summary>
    /// <returns>The view the game loop reached, or null when no drag was followed.</returns>
    internal MapView? Release()
    {
        lock (_gate)
        {
            if (_drag is null)
            {
                return null;
            }
            Volatile.Write(ref _drag, null);
            return _view;
        }
    }

    /// <summary>
    /// Publishes detached facts and appearance without running native drawing
    /// on the caller's UI thread.
    /// </summary>
    internal void Show(Input input)
    {
        if (_disposed || input == Volatile.Read(ref _input) && _painter.HasRequest)
            return;
        Volatile.Write(ref _input, input);
        Changed();
    }

    private void Changed()
    {
        Submit();
        Wake();
    }

    // Also called on the game loop's thread, where Wake must not run, because
    // it uses the UI thread's timer and the control.
    private void Submit()
    {
        lock (_gate)
        {
            if (_input is { } input && _view is { } view && _surface is { } surface)
                _painter.Submit(input, view, surface);
        }
    }

    internal void CancelDrawing()
    {
        // Under the gate, so the game loop cannot submit the old input between the two.
        lock (_gate)
        {
            _painter.Cancel();
            Volatile.Write(ref _input, null);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        lock (_gate)
        {
            Volatile.Write(ref _drag, null);
        }
        CancelDrawing();
        _painter.Dispose();
        _wake.Stop();
        Control.Update -= OnUpdate;
        Control.Draw -= OnDraw;
        Control.RemoveFromVisualTree();
        if (_surface is null)
            _painter.StopLoop();
    }

    private void OnStopped(ICanvasAnimatedControl sender, object args)
    {
        // Win2D stops the game loop before raising Unloaded, so releasing the
        // shown reference lets the worker retire its native resources safely.
        if (_shown is { } shown)
            _painter.Return(shown.Picture);
        _shown = null;
        _scene = null;
        _painter.StopLoop();
    }

    // Until the game loop presents its first frame, a new surface can show
    // black, so the layer stays hidden until then.
    private void NewSurface()
    {
        if (_disposed)
            return;
        Control.Opacity = 0;
        Interlocked.Exchange(ref _newSurface, 1);
        Volatile.Write(ref _surface, new(Control.Device, Control.Dpi));
        Changed();
    }

    internal void Wake()
    {
        Interlocked.Increment(ref _revision);
        _wake.Stop();
        if (!_disposed)
            Control.Paused = false;
    }

    // A newer picture, traffic or surface invalidates the queued decision,
    // including one made while flying dots were outside the previous view.
    private void Sleep(long revision, TimeSpan? wait, long since)
    {
        if (
            _disposed
            || !_idle
            || _painter.HasPicture
            || revision != Volatile.Read(ref _revision)
        )
            return;
        Control.Paused = true;
        _wake.Stop();
        if (wait is not { } delay)
            return;
        var remaining = delay - Stopwatch.GetElapsedTime(since);
        _wake.Interval = remaining > TimeSpan.FromMilliseconds(1) ? remaining : TimeSpan.FromMilliseconds(1);
        _wake.Start();
    }

    private void OnUpdate(ICanvasAnimatedControl sender, CanvasAnimatedUpdateEventArgs args)
    {
        var revision = Volatile.Read(ref _revision);
#if CAPTURE
        Volatile.Write(ref _cycles, (long)CaptureCycles.Current());
#endif
        // An update follows the previous frame's present, so a frame drawn on
        // the current surface is on screen, and the picture it drew can be
        // drawn into again.
        if (Interlocked.Exchange(ref _newSurface, 0) == 1)
            _drawn = 0;
        else if (_drawn == 1)
        {
            _drawn = 2;
            _dispatcher.TryEnqueue(() =>
            {
                if (!_disposed)
                    Control.Opacity = 1;
            });
        }
        var device = sender.Device;
        var dpi = sender.Dpi;
        if (_painter.Take() is { } picture)
        {
            var input = Volatile.Read(ref _input);
            if (ReferenceEquals(picture.Device, device) && picture.Picture.Dpi == dpi && Matches(picture, input))
            {
                if (_shown?.Input?.Model.Subject != picture.Input?.Model.Subject)
                {
                    _dots.Clear();
                    _applied = null;
                }
                if (_shown is { } previous)
                    _painter.Return(previous.Picture);
                Volatile.Write(ref _shown, picture);
                _scene = picture.Scene;
#if CAPTURE
                Interlocked.Increment(ref _pictures);
#endif
            }
            else
                _painter.Return(picture.Picture);
        }
        var now = Stopwatch.GetTimestamp();
        var scene = Volatile.Read(ref _scene);
        if (scene is null)
        {
            _dots.Clear();
            _applied = null;
        }
        else
        {
            if (!ReferenceEquals(scene.Traffic, _applied))
                Apply(scene.Traffic, now);
            _dots.Advance(now);
        }
        Report();
        // Before the view is read, so this frame draws where the pointer is.
        Track();
        var view = CurrentView;
        if (!ReferenceEquals(_visibility.Traffic, scene?.Traffic) || _visibility.View != view)
            _visibility = (scene?.Traffic, view, scene is not null && view is { } current && HasRouteInView(scene.Traffic, current));
        var visible = _visibility.Visible;
        // A followed drag keeps the loop running: the UI thread that would
        // pause and wake it may be blocked.
        _idle = Volatile.Read(ref _drag) is null && (_dots.Flying.Count == 0 || !visible);
        if (!_idle || _drawn < 2)
            return;
        var wait = scene is null ? null : _dots.Wait(visible);
        if (wait is null || wait > 2 * Frame)
            QueueSleep(revision, wait, now);
    }

    // QueueSleep and QueueMeasured are apart from their callers because C#
    // allocates a lambda's captured values when their scope starts, and the
    // callers run at every frame.
    private void QueueSleep(long revision, TimeSpan? wait, long since) =>
        _dispatcher.TryEnqueue(() => Sleep(revision, wait, since));

    private static bool HasRouteInView(Traffic traffic, MapView view)
    {
        for (var index = 0; index < traffic.Routes.Count; index++)
        {
            var route = traffic.Routes[index];
            if (route.Length >= MapDots.ShortRoute && view.Shows(route.Bounds, 13))
            {
                return true;
            }
        }
        return false;
    }

    // Game loop thread.
    private void Track()
    {
        if (Volatile.Read(ref _drag) is not { } drag || drag.Viewport is not { Scale: > 0 } viewport
            || drag.Pointer() is not { } position)
        {
            return;
        }
        var (center, ratio) = (viewport.Center, viewport.Ratio);
        viewport.Hold(viewport.Zoom, drag.Grip, position);
        if (viewport.Center == center && viewport.Ratio == ratio)
        {
            return;
        }
        var view = viewport.View;
        lock (_gate)
        {
            // A Release or Navigate after this frame read the drag wins.
            if (!ReferenceEquals(_drag, drag) || view == _view)
            {
                return;
            }
            Volatile.Write(ref _view, view);
        }
        Submit();
    }

    private void Apply(Traffic traffic, long now)
    {
        _dots.Update(traffic.Dots, now);
        _applied = traffic;
    }

    private void Report()
    {
        var measured = (_dots.Bytes, _dots.Total);
        if (measured == _reported)
            return;
        _reported = measured;
        QueueMeasured(measured.Bytes, measured.Total);
    }

    private void QueueMeasured(long? bytes, double total) =>
        _dispatcher.TryEnqueue(() =>
        {
            if (!_disposed)
                Measured?.Invoke(bytes, total);
        });

    private void OnDraw(ICanvasAnimatedControl sender, CanvasAnimatedDrawEventArgs args)
    {
#if CAPTURE
        DrawnDots = default;
        DrawnLocations = 0;
#endif
        // A picture from a lost device waits for the one the new device draws.
        if (_shown is not { } picture || !ReferenceEquals(picture.Device, sender.Device))
            return;
        if (_drawn == 0)
            _drawn = 1;
        var draw = args.DrawingSession;
        var view = CurrentView ?? picture.View;
        draw.Clear(picture.Background);
        var source = picture.RasterView;
        Matrix3x2.Invert(source.Transform, out var inverse);
        var rectangle = source.Bounds;
        using (draw.CreateLayer(1, view.Bounds))
        {
            DrawLayer(picture.Bitmap);
            DrawMarks(draw, picture, view);
            // The worker may still be drawing the arcs of a land-only picture.
            if (picture.ArcsDrawn)
                DrawLayer(picture.Arcs);
        }
        DrawDots(draw, picture, view);
#if CAPTURE
        Volatile.Write(ref _drawnView, view);
        Volatile.Write(ref _drawnPicture, picture);
        DrawnVisibleRoutes = picture.Scene?.Traffic.Routes.Count(route => view.Shows(route.Bounds, 13)) ?? 0;
#endif
        var previous = Volatile.Read(ref _displayed);
        if (picture.Inspection is { } inspection)
        {
            var surface = picture.Surface;
            var displayed = previous is { } current && ReferenceEquals(current.Inspection, inspection) && current.View == view
                && ReferenceEquals(current.Surface, surface) ? current : new Displayed(inspection, view, surface);
            Volatile.Write(ref _displayed, displayed);
            // Every new picture brings a new inspection, also while the view only
            // moves, so the UI hears only when the places or their highlight change.
            if (previous is null || !ReferenceEquals(previous.Surface, surface)
                || !ReferenceEquals(previous.Inspection.Destinations, inspection.Destinations)
                || previous.Inspection.Highlight != inspection.Highlight)
                _dispatcher.TryEnqueue(() =>
                {
                    if (!_disposed)
                        DisplayChanged?.Invoke();
                });
        }
        else
            Volatile.Write(ref _displayed, null);

        void DrawLayer(CanvasRenderTarget bitmap)
        {
            for (var turn = -1; turn <= 1; turn++)
            {
                draw.Transform = inverse * Matrix3x2.CreateTranslation(360 * turn, 0) * view.Transform;
                draw.DrawImage(bitmap, new Vector2((float)rectangle.X, 0), rectangle);
            }
            draw.Transform = Matrix3x2.Identity;
        }
    }

    private void DrawDots(CanvasDrawingSession draw, MapPainter.Completed picture, MapView view)
    {
        if (Volatile.Read(ref _scene) is not { } scene || _dots.Flying.Count == 0)
            return;
#if CAPTURE
        Interlocked.Increment(ref _frames);
#endif
        var now = Stopwatch.GetTimestamp();
        var mark = picture.Picture.Mark;
        // Fades go into the tint and the angle into the transform, so every
        // dot stays in one batch.
        using var batch = draw.CreateSpriteBatch();
#if CAPTURE
        var visibleDots = 0;
        MapDots.Dot? firstDot = null;
#endif
        // A foreach over the interface would make an enumerator at every frame.
        for (var index = 0; index < _dots.Flying.Count; index++)
        {
            var dot = _dots.Flying[index];
            if (Place(scene, view, dot, now) is not { } placed)
                continue;
#if CAPTURE
            visibleDots++;
            firstDot ??= dot;
#endif
            var tint = dot.Upload ? scene.Upload : scene.Download;
            tint = scene.Highlight.Colour(tint, dot.Route);
            batch.Draw(
                mark,
                Matrix3x2.CreateTranslation(-Sprites.Head)
                    * Matrix3x2.CreateRotation(placed.Angle)
                    * Matrix3x2.CreateTranslation(placed.Point),
                new Vector4(tint.R, tint.G, tint.B, tint.A) / 255 * placed.Strength
            );
        }
#if CAPTURE
        if (firstDot is { } first)
            DrawnDots = (visibleDots, first.Route, first.Upload, first.Start, first.Progress(now));
#endif
    }

    private MapView? CurrentView => _shown is { } shown && Volatile.Read(ref _view) is { } view
        && view.Meridian == shown.View.Meridian ? view : _shown?.View;

    private bool Matches(MapPainter.Completed completed, Input? input) => Volatile.Read(ref _surface) is { } surface
        && ReferenceEquals(completed.Surface, surface)
        && (completed.Input is not { } previous || input is not null && previous.Model.Subject == input.Model.Subject
            && previous.Model.Cities == input.Model.Cities && previous.Model.Origin == input.Model.Origin
            && completed.View.Meridian == input.Model.Meridian);

    private void DrawMarks(CanvasDrawingSession draw, MapPainter.Completed picture, MapView view)
    {
        if (picture.Markers is not { } markers)
            return;
        if (markers.Origin is { } origin)
            draw.FillCircle(view.Screen(origin), 3, markers.Ink);
        var dot = markers.HighContrast ? picture.Picture.Dot : picture.Picture.Halo;
        var radius = markers.HighContrast ? Sprites.MarkerRadius : Sprites.HaloRadius;
        using (var batch = draw.CreateSpriteBatch())
        {
            foreach (var marker in markers.Locations)
            {
                var point = view.Screen(marker.Point);
                if (point.X < -16 || point.Y < -16 || point.X > view.Size.Width + 16 || point.Y > view.Size.Height + 16)
                    continue;
                var transform = Matrix3x2.CreateScale(marker.Scale) * Matrix3x2.CreateTranslation(point);
                batch.Draw(dot,
                    Matrix3x2.CreateTranslation(new Vector2(-radius - 1)) * transform, marker.Tint);
#if CAPTURE
                DrawnLocations++;
#endif
            }
        }
    }

    /// <summary>
    /// Where a dot shows, the angle it moves at and its strength, or null when
    /// it is off screen or faded out.
    /// </summary>
    private static (Vector2 Point, float Angle, float Strength)? Place(
        Scene scene,
        MapView view,
        MapDots.Dot dot,
        long now
    )
    {
        var progress = dot.Progress(now);
        if (progress >= 1)
            return null;
        var lane = scene.Traffic.Membership[dot.Route];
        // Upload dots move from the user's location toward the peer.
        var along = dot.Upload ? progress : 1 - progress;
        var here = lane.Path.At(along);
        var point = view.Screen(here);
        // The mark reaches its tail's length behind its head.
        if (
            point.X < -Sprites.Head.X
            || point.Y < -Sprites.Head.X
            || point.X > view.Size.Width + Sprites.Head.X
            || point.Y > view.Size.Height + Sprites.Head.X
        )
            return null;
        var home = Apart(view, here, scene.Origin);
        var peer = Apart(view, here, lane.Peer);
        var strength = Under(home) * Under(peer) * MapArcs.Landing(peer)
            * MapArcs.OriginFade(home / MapArcs.OriginRadius, scene.OriginOpacity);
        if (strength <= 0)
            return null;
        var ahead = Math.Clamp(along + (dot.Upload ? .01 : -.01), 0, 1);
        var direction = view.Coordinates(lane.Path.At(ahead)) - view.Coordinates(here);
        direction.X = MapViewport.Wrap(direction.X, 0);
        direction *= view.AxisScale;
        return (point, MathF.Atan2(direction.Y, direction.X), (float)strength);
    }

    /// <summary>The distance in DIPs on screen between two places, the short way round.</summary>
    private static float Apart(MapView view, GeoPoint from, GeoPoint to)
    {
        var step = view.Coordinates(to) - view.Coordinates(from);
        step.X = MapViewport.Wrap(step.X, 0);
        return (step * view.AxisScale).Length();
    }

    /// <summary>
    /// A dot's strength at a screen distance in DIPs from a marker at one of
    /// its route's ends, so it seems to pass under the marker.
    /// </summary>
    private static double Under(double distance) => Math.Clamp((distance - 3.5) / 6.5, 0, 1);

    /// <summary>What the dots draw: the traffic, where the user is and the transfer colours.</summary>
    /// <param name="OriginOpacity">The origin mask's strength at its centre.</param>
    internal sealed record Scene(
        Traffic Traffic,
        GeoPoint Origin,
        double OriginOpacity,
        Color Download,
        Color Upload
    )
    {
        internal MapHighlight Highlight { get; init; }
    }

    /// <summary>
    /// The routes that carry dots and what sizes them. A new instance means
    /// new rates; the same instance means only the colours changed.
    /// </summary>
    /// <param name="Area">The map's area in DIP².</param>
    /// <param name="Ceiling">The connection capacity in bytes per second.</param>
    /// <param name="Speed">How fast dots travel, as a multiple of the full speed, which Fast uses.</param>
    /// <param name="Total">How many dots fly at most, as a multiple of the normal maximum.</param>
    internal sealed record Traffic(IReadOnlyList<Route> Routes, double Area, double Ceiling, double Speed, double Total)
    {
        internal IReadOnlyDictionary<DestinationKey, Route> Membership { get; } = Routes.ToDictionary(route => route.Key);
        internal MapDots.Input Dots { get; } = new(
            Routes.Select(route => new MapDots.Traffic(route.Key, route.Down, route.Up, route.Length)),
            Area, Ceiling, Speed, Total);
    }

    /// <summary>A route's arc, its peer's end, its rates in bytes per second and its length in DIPs on the fitted overview.</summary>
    internal readonly record struct Route(
        DestinationKey Key,
        MapArcs.GreatCircle Path,
        GeoPoint Peer,
        double Down,
        double Up,
        double Length
    )
    {
        internal Extent Bounds { get; init; }
    }
}
