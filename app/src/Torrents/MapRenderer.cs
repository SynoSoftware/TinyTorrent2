using System.Numerics;
using Microsoft.Graphics.Canvas;
using Syno.TinyTorrent.Controls;
using Syno.TinyTorrent.Shared;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.ViewManagement;
using static Syno.TinyTorrent.Torrents.MapModel;

namespace Syno.TinyTorrent.Torrents;

/// <summary>
/// Draws one picture of the map: <see cref="MapLand"/>, then <see cref="MapArcs"/>, within one
/// <see cref="MapBudget"/> and at one step of the <see cref="MapFade"/>. It also hands the moving
/// dots their scene and the pointer its targets.
/// </summary>
internal sealed class MapRenderer : IDisposable
{
    internal const int DefaultLimit = 200;
    private static readonly AccessibilitySettings SystemAccessibility = new();
    private readonly MapCanvas _canvas;
    private readonly MapBudget _budget;
    private readonly MapFade _fade = new();
    private readonly MapLand _land;
    private readonly MapArcs _arcs;
    private Presentation _model;
    private bool _prepared;
    private MapMotion.Traffic? _traffic;
    // What the arcs were last drawn with, which the dots and the targets follow.
    private (Color Download, Color Upload) _dotColours;
    private MapHighlight _highlight = MapHighlight.None;

    /// <param name="invalidate">Asks for the map to be drawn again.</param>
    internal MapRenderer(
        CanvasDevice device,
        float dpi,
        Action invalidate,
        MapModel.Presentation model,
        MapViewport viewport,
        Dictionary<string, Geography.Country> world
    )
    {
        _model = model;
        _canvas = new(device, dpi, viewport);
        _budget = new(invalidate);
        _land = new(_canvas, _budget, world);
        _arcs = new(_canvas, _budget, _fade);
    }

#if CAPTURE
    internal Action<string, double>? WorkMeasured { set => _canvas.WorkMeasured = value; }

    internal Action<CancellationToken>? RoutePrepared { set => _arcs.RoutePrepared = value; }

    internal bool IsFading => _fade.IsRunning;
#endif

    /// <summary>Whether Windows lets the map animate: animations on and High Contrast off.</summary>
    internal static bool SystemAnimates => Motion.IsEnabled && !SystemAccessibility.HighContrast;
    internal static bool SystemHighContrast => SystemAccessibility.HighContrast;

    internal bool Animates { get; set; }
    internal bool HighContrast { get; set; }
    internal MapAnimation Animation { get; set; } = MapAnimation.Normal;
    internal MapDotTotal DotTotal { get; set; } = MapDotTotal.Normal;
    internal int ArcLimit { get; set; } = DefaultLimit;

    /// <summary>
    /// Whether the map animates: activity fades and dots move. Without it the
    /// arcs and the Speed numbers still show speed.
    /// </summary>
    private bool Animated => Animates && Animation != MapAnimation.Off;

    /// <summary>What the moving dots draw from, or null without an origin or animation.</summary>
    internal MapMotion.Scene? Scene { get; private set; }

    /// <summary>The time until the map must be looked at again, for a fade step or the view's rest, or null.</summary>
    internal TimeSpan? Delay
    {
        get
        {
            var wait = _fade.NextStep;
            if (_budget.RestWait is { } rest)
                wait = wait is { } step && step < rest ? step : rest;
            return wait is { } value ? value < MapMotion.Frame ? MapMotion.Frame : value : null;
        }
    }

    internal void UseView(MapViewport viewport)
    {
        viewport.Meridian = _canvas.View.Meridian;
        if (viewport.Transform != _canvas.View.Transform)
            _budget.MoveView();
        _canvas.View = viewport;
    }

    /// <summary>
    /// Leaves the view's drawing to its rest, for a caller whose latest picture, drawn at
    /// <paramref name="scale"/>, covers the view. Returns false, and leaves nothing, when the
    /// view does not move or that scale no longer looks the same.
    /// </summary>
    internal bool Postpone(Vector2 scale)
    {
        if (!_budget.IsMoving || !_canvas.IsCurrent(scale))
        {
            return false;
        }

        _budget.WaitsForRest = true;
        return true;
    }

    internal void UseModel(MapModel.Presentation model) => _model = model;

    /// <returns>Whether the map must be drawn again, for a fade step or for the work its motion left to the view's rest.</returns>
    internal bool Advance()
    {
        var rested = _budget.WaitsForRest && !_budget.IsMoving;
        return _fade.Advance() || rested;
    }

    public void Dispose() => ReleaseGeometry();

    private void ReleaseGeometry()
    {
        _prepared = false;
        _land.Release();
        _arcs.Release();
        _traffic = null;
    }

    /// <returns>Whether the map changed, so it must be drawn again.</returns>
    internal bool Prepare(CancellationToken cancellation = default)
    {
        var changed = PrepareRoutes();
        PrepareArcs(cancellation);
        // A redraw hands the dots their scene; without one they take the new
        // rates here.
        if (!changed)
            ShowDots();
        return changed;
    }

    /// <summary>
    /// The part of <see cref="Prepare"/> that the land needs: the shading, the routes, the ones that
    /// show an arc and the activity fade. <see cref="PrepareArcs"/> builds the arcs.
    /// </summary>
    /// <returns>Whether the map changed, so it must be drawn again.</returns>
    internal bool PrepareRoutes()
    {
        var pending = _fade.NextStep;
        var prepared = _prepared;
        if (_model.Meridian != _canvas.View.Meridian)
        {
            ReleaseGeometry();
            _canvas.View.Meridian = _model.Meridian;
        }
        var arranged = _land.Arrange(_model);
        arranged |= _arcs.Arrange(_model, ArcLimit);
        var change = Math.Max(_land.Change, _arcs.Change);
        // Strength sets colours with at most 255 levels. Below one level the
        // drawn strengths stay, so small changes add up until one shows.
        if (change < 1f / 255)
        {
            _land.KeepStrengths();
            _arcs.KeepStrengths();
            change = 0;
        }
        _fade.Start(change, Animated, pending);
        if (change > 0)
            _arcs.RenewStrengths();
        _prepared = true;
        // A fade redraws at its own steps, starting from the drawn strengths.
        return !prepared || arranged || change > 0 && (!_fade.IsRunning || _fade.Shown > 0);
    }

    /// <summary>Builds the arcs that <see cref="PrepareRoutes"/> chose to show, and their traffic.</summary>
    internal void PrepareArcs(CancellationToken cancellation)
    {
        _arcs.Build(cancellation);
        _traffic = !Animated ? null : new MapMotion.Traffic(
            _arcs.Lanes(),
            _canvas.View.FrameSize.Width * _canvas.View.FrameSize.Height,
            _model.Ceiling,
            Animation switch
            {
                MapAnimation.Slow => .25,
                MapAnimation.Fast => 1,
                _ => .5,
            },
            DotTotal switch
            {
                MapDotTotal.Low => .5,
                MapDotTotal.High => 4,
                _ => 1,
            });
    }

    /// <summary>Whether the map is prepared and has a size to draw at.</summary>
    internal bool CanDraw => _prepared && _canvas.View.ViewScale > 0;

    /// <returns>Whether it drew the map, which it does once prepared and sized.</returns>
    internal bool Draw(CanvasDrawingSession land, CanvasDrawingSession arcs, Palette palette, MapHighlight highlight, CancellationToken cancellation = default)
    {
        if (!CanDraw)
            return false;
        DrawScene(land, arcs, palette, highlight, cancellation);
        ShowColours(palette, highlight);
        return true;
    }

    /// <summary>
    /// The first of a new subject's two drawings: land, country shading and borders. Call it
    /// after <see cref="PrepareRoutes"/>, once <see cref="CanDraw"/>.
    /// </summary>
    internal void DrawLand(CanvasDrawingSession land, Palette palette, MapHighlight highlight, CancellationToken cancellation) =>
        DrawScene(land, null, palette, highlight, cancellation);

    /// <summary>The second drawing: the glow and cores of the arcs <see cref="PrepareArcs"/> built.</summary>
    internal void DrawArcs(CanvasDrawingSession arcs, Palette palette, MapHighlight highlight, CancellationToken cancellation)
    {
        DrawScene(null, arcs, palette, highlight, cancellation);
        ShowColours(palette, highlight);
    }

    private void ShowColours(Palette palette, MapHighlight highlight)
    {
        _dotColours = (palette.Download, palette.Upload);
        _highlight = highlight;
        ShowDots();
    }

    // A change of colours redraws the map, so the dots take their scene from
    // the same frame; Prepare hands them new traffic when the map itself does
    // not change.
    private void ShowDots() =>
        Scene =
            _traffic is { } traffic && _model.Origin is { } origin
                ? new MapMotion.Scene(traffic, origin, _arcs.OriginOpacity, _dotColours.Download, _dotColours.Upload)
                    { Highlight = _highlight }
                : null;

    /// <param name="land">The land target, or null when only the arcs draw.</param>
    /// <param name="arcs">The arcs target, or null when only the land draws.</param>
    /// <remarks>
    /// Each drawing has its own rebuild allowance, so a picture drawn in two parts never needs
    /// another pass that one drawing would not have needed. The land spends it first: routes
    /// change with the rates and at every rest, so a guide almost always waits for refinement, and
    /// land drawn after the guides would keep its coarser detail. The arcs come next, and the
    /// borders the land drew from another scale take what is left.
    /// </remarks>
    private void DrawScene(CanvasDrawingSession? land, CanvasDrawingSession? arcs, Palette palette, MapHighlight highlight, CancellationToken cancellation)
    {
#if CAPTURE
        _canvas.StartLap();
#endif
        // A new subject's land and arcs drawings each keep the work the other left.
        if (land is not null && arcs is not null)
            _budget.WaitsForRest = false;
        var shown = _canvas.Shown;
        var frame = new Frame(_model, palette, highlight)
        {
            HighContrast = HighContrast,
            Progress = _fade.Progress,
            Shown = shown,
            // The margin covers a border's width.
            Visible = shown.Grown(new Vector2(2) / _canvas.View.AxisScale),
            Cancellation = cancellation,
        };
        var first = false;
        if (land is not null)
        {
            first = _land.TraceMissing(cancellation);
#if CAPTURE
            if (_budget.Cause is { } cause)
                _canvas.WorkMeasured?.Invoke("again " + cause, 0);
#endif
            _budget.Reset();
        }
        _budget.Start();
        var bounds = _canvas.View.View.Bounds;
        using (land?.CreateLayer(1, bounds))
        using (arcs?.CreateLayer(1, bounds))
        {
#if CAPTURE
            _canvas.Lap("setup");
#endif
            if (land is not null)
                _land.Draw(land, frame, first);
            if (arcs is not null)
                _arcs.Draw(arcs, frame);
        }
#if CAPTURE
        _canvas.Lap("arcs");
#endif
        if (arcs is not null)
            _land.RebuildBorders(cancellation);
        _budget.Finish();
#if CAPTURE
        _canvas.Lap("marks and rebuild");
#endif
    }

    /// <summary>Whether border or arc strokes wait for <see cref="RebuildStrokes"/>.</summary>
    internal bool HasStaleStrokes => _land.HasStaleBorders || _arcs.HasStaleStrokes;

    /// <summary>Whether work waits for the view's rest.</summary>
    internal bool WaitsForRest => _budget.WaitsForRest;

    /// <summary>
    /// Replaces stale border and arc strokes within a fresh budget on frames that draw no picture.
    /// </summary>
    internal void RebuildStrokes(CancellationToken cancellation = default)
    {
        _budget.Start();
        try
        {
            _land.RebuildBorders(cancellation);
            _arcs.RebuildStrokes(cancellation);
        }
        catch (Exception error) when (_canvas.Device.IsDeviceLost(error.HResult))
        {
            // Drawing the next picture finds the device lost, and the map's
            // layer makes a new one.
            _land.ForgetStaleBorders();
            _arcs.ForgetUnstyled();
            _budget.Redraw();
        }
    }

    internal Inspection Inspect(Presentation presentation, MapView? view = null) =>
        Inspect(presentation, presentation.Destinations, view);

    /// <summary>
    /// The inspection of a picture that shows only <paramref name="places"/>, as a new
    /// subject's first picture does while it is published in phases.
    /// </summary>
    internal Inspection Inspect(Presentation presentation, IReadOnlyList<Destination> places, MapView? view)
    {
        var targets = _arcs.Targets(
            ReferenceEquals(places, presentation.Destinations)
                ? presentation.ByKey : places.ToDictionary(destination => destination.Key),
            out var connected);
        return new(view ?? _canvas.View.View, targets)
        {
            Highlight = _highlight,
            Origin = connected ? presentation.Origin : null,
            Subject = presentation.Subject,
            Cities = presentation.Cities,
            Destinations = places,
        };
    }

    internal readonly record struct Palette
    {
        internal Color Ink { get; init; }
        internal Color Land { get; init; }
        internal Color Edge { get; init; }
        internal Color Download { get; init; }
        internal Color Upload { get; init; }
    }

    /// <summary>What one drawing shows, the same for its land and its arcs.</summary>
    internal readonly record struct Frame(Presentation Model, Palette Palette, MapHighlight Highlight)
    {
        internal bool HighContrast { get; init; }

        /// <summary>The progress of the activity fade.</summary>
        internal double Progress { get; init; }

        /// <summary>The part of the map in view.</summary>
        internal Extent Shown { get; init; }

        /// <summary><see cref="Shown"/> with the margin in which a shape can still reach the view.</summary>
        internal Extent Visible { get; init; }
        internal CancellationToken Cancellation { get; init; }
    }

    internal sealed class Inspection(MapView view, Inspection.Target[] targets)
    {
        internal MapHighlight Highlight { get; init; }
        internal GeoPoint? Origin { get; init; }
        internal object? Subject { get; init; }
        internal bool Cities { get; init; }
        internal IReadOnlyList<Destination> Destinations { get; init; } = [];
        internal sealed record Target(Destination Destination, Extent Reach, Vector2[] Segments);

        internal Destination? HitTest(Vector2 point, MapView? currentView = null)
        {
            var current = currentView ?? view;
            Destination? nearest = null;
            if (current.Size != view.Size || current.Meridian != view.Meridian || point.X < 0 || point.Y < 0
                || point.X > current.Size.Width || point.Y > current.Size.Height)
                return null;
            var distance = 12f;
            foreach (var target in targets)
            {
                var apart = Vector2.Distance(point, current.Screen(target.Destination.Point));
                if (apart < distance)
                {
                    nearest = target.Destination;
                    distance = apart;
                }
            }
            // Routes are traced once, within 180° of the origin.
            var mapped = current.ToMap(point);
            mapped.X = MapViewport.Wrap(mapped.X, 0);
            if (nearest is null)
            {
                var scale = current.AxisScale;
                var reach = new Vector2(8) / scale;
                foreach (var target in targets)
                {
                    if (!target.Reach.Grown(reach).Contains(mapped))
                        continue;
                    var scaled = mapped * scale;
                    for (var index = 0; index < target.Segments.Length; index += 2)
                    {
                        var from = target.Segments[index] * scale;
                        var line = target.Segments[index + 1] * scale - from;
                        if (DistanceSquared(scaled, from, line) > 16)
                        {
                            continue;
                        }
                        return target.Destination;
                    }
                }
            }
            return nearest;
        }

    }

    /// <summary>
    /// The squared distance from <paramref name="point"/> to the segment that runs from
    /// <paramref name="start"/> by <paramref name="line"/>, its end minus its start.
    /// </summary>
    internal static float DistanceSquared(Vector2 point, Vector2 start, Vector2 line)
    {
        var fraction = line.LengthSquared() > 0
            ? Math.Clamp(Vector2.Dot(point - start, line) / line.LengthSquared(), 0, 1)
            : 0;
        return Vector2.DistanceSquared(point, start + fraction * line);
    }

    /// <summary>An axis-aligned box in map coordinates.</summary>
    internal readonly record struct Extent(Vector2 Low, Vector2 High)
    {
        internal static Extent Empty => new(new Vector2(float.MaxValue), new Vector2(float.MinValue));

        internal static Extent Of(ReadOnlySpan<Vector2> points)
        {
            var extent = Empty;
            foreach (var point in points)
                extent = new(Vector2.Min(extent.Low, point), Vector2.Max(extent.High, point));
            return extent;
        }

        internal static Extent Of(Rect bounds) =>
            new(
                new Vector2((float)bounds.Left, (float)bounds.Top),
                new Vector2((float)bounds.Right, (float)bounds.Bottom)
            );

        internal Extent With(Extent other) =>
            new(Vector2.Min(Low, other.Low), Vector2.Max(High, other.High));

        internal Extent Moved(float longitude) =>
            new(Low + new Vector2(longitude, 0), High + new Vector2(longitude, 0));

        internal Extent Grown(Vector2 margin) => new(Low - margin, High + margin);

        /// <summary>The part of this box inside another; callers pass boxes that overlap.</summary>
        internal Extent Within(Extent other) =>
            new(Vector2.Max(Low, other.Low), Vector2.Min(High, other.High));

        internal bool Overlaps(Extent other) =>
            High.X >= other.Low.X
            && Low.X <= other.High.X
            && High.Y >= other.Low.Y
            && Low.Y <= other.High.Y;

        internal bool Contains(Vector2 point) =>
            point.X >= Low.X && point.X <= High.X && point.Y >= Low.Y && point.Y <= High.Y;

        internal bool Contains(Extent other) =>
            other.Low.X >= Low.X
            && other.High.X <= High.X
            && other.Low.Y >= Low.Y
            && other.High.Y <= High.Y;
    }
}
