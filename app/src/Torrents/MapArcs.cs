using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.Geometry;
using Syno.TinyTorrent.Controls;
using Syno.TinyTorrent.Shared;
using Windows.Foundation;
using Windows.UI;
using static Syno.TinyTorrent.Torrents.MapModel;
using static Syno.TinyTorrent.Torrents.MapRenderer;

namespace Syno.TinyTorrent.Torrents;

/// <summary>
/// Draws the map's arcs, one from the person's location to each destination that shows one, with
/// their shared glow. It keeps a route for every destination and the native resources of its arc.
/// </summary>
internal sealed class MapArcs(MapCanvas canvas, MapBudget budget, MapFade fade)
{
    private readonly MapCanvas _canvas = canvas;
    private readonly MapBudget _budget = budget;
    private readonly MapFade _fade = fade;
    private readonly List<Route> _routes = [];
    // Arrange's lookup of the previous routes by key when the destinations changed. It is
    // kept between updates to reuse its capacity.
    private readonly Dictionary<DestinationKey, Route> _previousRoutes = [];
    // Routes whose place the subject lacks, and the arcs of places that left the shown routes,
    // newest first. They keep their arc and core brush for when the place shows again, up to the
    // arc limit, and the longest-unused leaves first; their strokes are released (Depart). Every
    // input of those resources is the origin, the meridian, the device and the DPI, and the scale
    // each resource checks itself, so a change of origin or meridian, and Release, release the
    // cache.
    private readonly LinkedList<Route> _departed = [];
    private readonly Dictionary<DestinationKey, LinkedListNode<Route>> _departedByKey = [];
    // The destinations whose routes draw an arc: the active ones with the highest rates, up to
    // the limit. Each route holds its model's destination, so they are compared by reference.
    private readonly HashSet<Destination> _shown = new(ReferenceEqualityComparer.Instance);
    private int _limit;
    private GeoPoint? _origin;
    // Each route's strength as last drawn, which starts its next fade.
    private readonly Dictionary<DestinationKey, float> _displayed = [];
    // Arrange's last arrangement, and its buffer for the next one.
    private List<Arranged> _arranged = [];
    private List<Arranged> _arranging = [];
    // Counts the changes of the arrangement and of the origin, for the glow.
    private int _arrangement;
    // Counts the changes to the strengths, arcs and stroke widths that the glow records.
    private int _strokes;
    // Arcs a picture drew at an earlier width or scale; see MayRestyle.
    private readonly Queue<Paint> _unstyled = new();
    // Arc gathers an arc's segments here and gives the route a copy.
    private readonly List<Vector2> _segments = [];
    private CanvasRadialGradientBrush? _originMask;
    private double _originStrength;
    // The glow's landing brushes, one per colour. The glow sets an arc's
    // centre, radius, opacity and scale before it draws the arc, and a command
    // list keeps a brush by value, so every arc of a colour shares one brush.
    private readonly Dictionary<Color, CanvasRadialGradientBrush> _halos = [];
    private CanvasCommandList? _glowLines;
    private GaussianBlurEffect? _glowBlur;
    private GlowInputs? _glowInputs;
#if CAPTURE
    internal Action<CancellationToken>? RoutePrepared { get; set; }
#endif

    /// <summary>The origin mask's radius in DIPs.</summary>
    internal const float OriginRadius = 40;

    /// <summary>The origin mask's strength at its centre, lower when many arcs meet there.</summary>
    internal double OriginOpacity { get; private set; } = 1;

    /// <summary>
    /// The origin mask's strength at a fraction of its radius from the user's
    /// location, for both the arcs and the dots.
    /// </summary>
    internal static double OriginFade(double fraction, double opacity)
    {
        var amount = Math.Clamp(fraction, 0, 1);
        return opacity + (1 - opacity) * amount * amount * (3 - 2 * amount);
    }

    /// <summary>An arc's strength at a screen distance in DIPs from its destination, for both the arcs and the dots.</summary>
    internal static double Landing(double distance) => .3 + .7 * Math.Min(1, distance / 30);

    /// <summary>
    /// Takes the model's destinations and their strengths, and chooses at most
    /// <paramref name="limit"/> of them to show an arc. <see cref="Build"/> builds the arcs.
    /// </summary>
    /// <returns>Whether what the routes draw changed apart from their strength.</returns>
    internal bool Arrange(Presentation model, int limit)
    {
        _limit = limit;
        var origin = model.Origin;
        // The model reuses each destination that did not change and usually
        // lists a new place after the others, as a subject's peers get their
        // locations, so the routes up to the first change keep their positions
        // and only the rest are matched by key.
        var kept = 0;
        var common = Math.Min(_routes.Count, model.Destinations.Count);
        while (kept < common && (ReferenceEquals(_routes[kept].Destination, model.Destinations[kept])
            || _routes[kept].Destination.Key == model.Destinations[kept].Key))
        {
            kept++;
        }
        _previousRoutes.Clear();
        for (var index = kept; index < _routes.Count; index++)
        {
            // Until a new subject's peers arrive, its map shows no destinations,
            // so the routes leave without a lookup that nothing would read.
            if (model.Destinations.Count == 0)
                Leave(_routes[index]);
            else
                _previousRoutes.Add(_routes[index].Destination.Key, _routes[index]);
        }
        _routes.RemoveRange(kept, _routes.Count - kept);
        _shown.Clear();
        if (origin is not null)
        {
            _shown.UnionWith(model.Destinations.Where(destination => destination.Totals.Active > 0)
                .OrderByDescending(destination => destination.Rate)
                .Take(limit));
        }
        for (var index = 0; index < model.Destinations.Count; index++)
        {
            var destination = model.Destinations[index];
            Route? route = index < kept ? _routes[index] : null;
            // A kept arc returns only to a route that draws it, so an arc that
            // stays unused keeps its age, and the limit releases it first.
            if (route is null && !_previousRoutes.Remove(destination.Key, out route)
                && !(_shown.Contains(destination) && TakeDeparted(destination.Key, out route)))
            {
                route = new Route(destination);
            }
            route.Destination = destination;
            route.Strength = MapFade.Strength(destination.Rate);
            route.Start = _displayed.GetValueOrDefault(destination.Key, route.Strength);
            if (index >= kept)
                _routes.Add(route);
        }
        foreach (var route in _previousRoutes.Values)
            Leave(route);
        _previousRoutes.Clear();
        var originChanged = origin != _origin;
        if (originChanged)
            ReleaseDeparted();
        foreach (var route in _routes)
        {
            if (originChanged)
            {
                route.Release();
            }
            else if (route.Arc is not null && !_shown.Contains(route.Destination))
            {
                var parked = new Route(route.Destination);
                route.MoveTo(parked);
                Depart(parked);
            }
        }
        _origin = origin;
        // A rate change alone keeps the glow until its strengths change.
        _arranging.Clear();
        foreach (var route in _routes)
            _arranging.Add(Arranged.Of(route.Destination, _shown.Contains(route.Destination)));
        var changed = originChanged || !_arranging.SequenceEqual(_arranged);
        (_arranged, _arranging) = (_arranging, _arranged);
        if (changed)
            _arrangement++;
        var target = Math.Clamp(.8 * Math.Sqrt(5.0 / _shown.Count), .1, .8);
        var amount = Math.Clamp((_shown.Count - 8) / 12.0, 0, 1);
        OriginOpacity = 1 - (1 - target) * amount * amount * (3 - 2 * amount);
        return changed;
    }

    /// <summary>The largest change of a strength that the arcs or an estimated country's destinations show.</summary>
    internal float Change
    {
        get
        {
            var change = 0f;
            foreach (var route in _routes)
            {
                if (_shown.Contains(route.Destination) || route.Destination.Totals is { Estimated: true, Active: > 0 })
                    change = Math.Max(change, Math.Abs(route.Strength - route.Start));
            }
            return change;
        }
    }

    /// <summary>Stays at the drawn strengths instead of the new ones.</summary>
    internal void KeepStrengths()
    {
        foreach (var route in _routes)
            route.Strength = route.Start;
    }

    /// <summary>Follows the fade that just started over the new strengths.</summary>
    internal void RenewStrengths()
    {
        // The fade gives the waiting arcs new widths at each step.
        if (_fade.IsRunning)
            ForgetUnstyled();
        _strokes++;
    }

    /// <summary>Builds the arcs that <see cref="Arrange"/> chose to show.</summary>
    internal void Build(CancellationToken cancellation)
    {
        foreach (var route in _routes)
        {
            cancellation.ThrowIfCancellationRequested();
            if (route.Arc is null && _origin is { } source && _shown.Contains(route.Destination))
            {
                if (TakeDeparted(route.Destination.Key, out var parked))
                {
                    parked.MoveTo(route);
                    continue;
                }
                route.Path = new GreatCircle(source, route.Destination.Point);
                route.Arc = Arc(route.Path, _canvas.View.Scale, out var degrees, out var segments);
                route.Segments = segments;
                route.Scale = _canvas.View.Scale;
                route.Degrees = degrees;
#if CAPTURE
                RoutePrepared?.Invoke(cancellation);
#endif
            }
        }
    }

    /// <summary>The routes that show an arc, for the dots that move along them.</summary>
    internal MapMotion.Route[] Lanes()
    {
        var count = 0;
        foreach (var route in _routes)
        {
            if (route.Arc is not null)
                count++;
        }
        var lanes = new MapMotion.Route[count];
        count = 0;
        foreach (var route in _routes)
        {
            if (route.Arc is not null)
            {
                lanes[count++] = new MapMotion.Route(
                    route.Destination.Key,
                    route.Path,
                    route.Destination.Point,
                    route.Destination.Down,
                    route.Destination.Up,
                    route.Degrees * _canvas.View.Scale)
                {
                    Bounds = route.Bounds,
                };
            }
        }
        return lanes;
    }

    /// <summary>The targets a pointer can hit for the destinations of <paramref name="places"/>.</summary>
    /// <param name="connected">Whether one of them shows an arc.</param>
    internal Inspection.Target[] Targets(IReadOnlyDictionary<DestinationKey, Destination> places, out bool connected)
    {
        var count = 0;
        connected = false;
        foreach (var route in _routes)
        {
            if (places.ContainsKey(route.Destination.Key))
            {
                count++;
                connected |= route.Arc is not null;
            }
        }
        var targets = new Inspection.Target[count];
        count = 0;
        foreach (var route in _routes)
        {
            if (places.TryGetValue(route.Destination.Key, out var destination))
                targets[count++] = route.Target(destination);
        }
        return targets;
    }

    internal void Draw(CanvasDrawingSession draw, Frame frame)
    {
        foreach (var route in _routes)
            _displayed[route.Destination.Key] = route.Start + (route.Strength - route.Start) * (float)frame.Progress;
        if (_origin is not { } origin || !_routes.Exists(route => route.Arc is not null))
            return;
        RefineGuides(frame);
        RestyleMarked(frame, origin);
        // Routes lie within 180° of the origin, which is the map's centre.
        Span<int> turns = stackalloc int[3];
        var count = 0;
        for (var turn = -1; turn <= 1; turn++)
        {
            if (-180 + 360 * turn < frame.Shown.High.X && 180 + 360 * turn > frame.Shown.Low.X)
                turns[count++] = turn;
        }
        turns = turns[..count];
        using (draw.CreateLayer(OriginMask(origin, frame.HighContrast)))
        {
            if (!frame.HighContrast)
                DrawGlow(draw, frame, turns, origin);
#if CAPTURE
            _canvas.Lap("glow");
#endif
            DrawCores(draw, frame, turns, origin);
            draw.Transform = Matrix3x2.Identity;
        }
    }

    private void RefineGuides(Frame frame)
    {
        foreach (var route in _routes)
        {
            frame.Cancellation.ThrowIfCancellationRequested();
            if (route.Arc is null || route.Scale >= _canvas.View.ViewScale || !Shows(route, frame.Visible))
                continue;
            // A zoom passes the next power of two within a fraction of a second, so a guide
            // refined while the view moves is soon refined again, and refining made those
            // drawings 3 to 4 times longer.
            if (_budget.IsMoving)
            {
                _budget.WaitsForRest = true;
                break;
            }
            if (!_budget.MayRebuild())
                break;
            // Retain finer guides when zooming out; only visible routes refine.
            var detail = MathF.Pow(2, MathF.Ceiling(MathF.Log2(_canvas.View.ViewScale)));
            var arc = Arc(route.Path, detail, out _, out var segments);
            route.Refine(arc, segments, detail);
            _strokes++;
        }
    }

    // The marked routes take the rebuild budget before the other arcs.
    private void RestyleMarked(Frame frame, GeoPoint origin)
    {
        foreach (var route in _routes)
        {
            if (!frame.Highlight.IsMarked(route.Destination))
                continue;
            frame.Cancellation.ThrowIfCancellationRequested();
            if (route.Arc is null || !Shows(route, frame.Visible))
                continue;
            var paint = PaintOf(route, origin);
            paint.Line(MarkedWidth);
            paint.Core(CoreColour(route, frame, true));
        }
    }

    private const float MarkedWidth = 2;

    // A chosen route draws in highlight ink, unless a selection mutes the others.
    private static Color CoreColour(Route route, Frame frame, bool marked) =>
        marked && !frame.Highlight.Mutes ? frame.Palette.Ink : TransferColour(route, frame);

    // The colour of the direction that carries more, muted outside a selection.
    private static Color TransferColour(Route route, Frame frame) => frame.Highlight.Colour(
        route.Destination.Downloads ? frame.Palette.Download : frame.Palette.Upload, route.Destination.Key);

    private bool Shows(Route route, Extent visible) =>
        Reaches(route, -1, visible) || Reaches(route, 0, visible) || Reaches(route, 1, visible);

    // A route lies within its path's bounds; the margin covers its glow.
    private bool Reaches(Route route, int turn, Extent visible) =>
        route.Reach.Grown(new Vector2(30) / _canvas.View.AxisScale).Moved(360 * turn).Overlaps(visible);

    private CanvasRadialGradientBrush OriginMask(GeoPoint origin, bool contrast)
    {
        var opacity = contrast ? 1 : OriginOpacity;
        if (_originMask is null || _originStrength != opacity)
        {
            // Masks use only alpha; theme text colours can be translucent.
            var opaque = Microsoft.UI.Colors.White;
            _originMask?.Dispose();
            _originMask = new CanvasRadialGradientBrush(
                _canvas.Device,
                [
                    .. new[] { 0, .25f, .5f, .75f, 1 }.Select(position => new CanvasGradientStop
                    {
                        Position = position,
                        Color = Colour.Alpha(opaque, OriginFade(position, opacity)),
                    }),
                ]
            )
            {
                RadiusX = OriginRadius,
                RadiusY = OriginRadius,
            };
            _originStrength = opacity;
        }
        _originMask.Center = _canvas.View.Screen(origin);
        _originMask.Opacity = contrast ? 1 : .8f;
        return _originMask;
    }

    // The blurred glow is kept while its inputs stay the same.
    // Animation changes it at every step, not at every pass. A
    // glow that recorded a stroke from another scale is
    // recorded again when RebuildStrokes has replaced the
    // strokes, which _strokes counts. While the view
    // moves, the glow moves with the map and keeps its
    // strengths and strokes until the view rests, because
    // recording it at every step of a pan made each drawing
    // about 7 ms longer.
    private void DrawGlow(CanvasDrawingSession draw, Frame frame, ReadOnlySpan<int> turns, GeoPoint origin)
    {
        var view = _canvas.View.Transform;
        var inputs = new GlowInputs(view, _canvas.View.Size, frame.Palette.Download, frame.Palette.Upload,
            _arrangement, _strokes, frame.Highlight.Selected, frame.Progress);
        if (_budget.IsMoving && _glowBlur is { } moved && _glowInputs is { } recorded
            && recorded with { View = view, Strokes = _strokes, Progress = frame.Progress } == inputs)
        {
            if (recorded != inputs)
                _budget.WaitsForRest = true;
            if (Matrix3x2.Invert(recorded.View, out var inverse))
                draw.Transform = inverse * view;
            draw.DrawImage(moved);
            draw.Transform = Matrix3x2.Identity;
            return;
        }
        if (_glowBlur is null || _glowInputs != inputs)
        {
            _glowBlur = RecordGlow(frame, turns, origin);
            _glowInputs = inputs;
        }
        draw.DrawImage(_glowBlur);
    }

    private GaussianBlurEffect RecordGlow(Frame frame, ReadOnlySpan<int> turns, GeoPoint origin)
    {
        ReleaseGlow();
        var scale = _canvas.View.AxisScale;
        _glowLines = new CanvasCommandList(_canvas.Device);
        using (var halo = _glowLines.CreateDrawingSession())
        {
            foreach (var turn in turns)
            {
                var transform = _canvas.Turned(turn);
                Vector2? applied = null;
                foreach (var route in _routes)
                {
                    frame.Cancellation.ThrowIfCancellationRequested();
                    if (route.Arc is null || !Reaches(route, turn, frame.Visible))
                        continue;
                    var strength = _displayed[route.Destination.Key];
                    var stroke = PaintOf(route, origin).Glow(Step(2 + 3 * strength, 2));
                    var brush = Halo(TransferColour(route, frame));
                    brush.Transform = Matrix3x2.CreateScale(stroke.Scale);
                    brush.Center = _canvas.View.Coordinates(route.Destination.Point);
                    brush.RadiusX = 30 / scale.X;
                    brush.RadiusY = 30 / scale.Y;
                    brush.Opacity = .5f * .35f * strength * strength;
                    stroke.Apply(halo, transform, ref applied);
                    halo.DrawCachedGeometry(stroke.Geometry, brush);
                }
            }
        }
        return new GaussianBlurEffect
        {
            Source = new CropEffect
            {
                Source = _glowLines,
                SourceRectangle = new Rect(
                    -6,
                    -6,
                    _canvas.View.Size.Width + 12,
                    _canvas.View.Size.Height + 12
                ),
            },
            BlurAmount = 1.5f,
            CacheOutput = true,
        };
    }

    private void DrawCores(CanvasDrawingSession draw, Frame frame, ReadOnlySpan<int> turns, GeoPoint origin)
    {
        foreach (var turn in turns)
        {
            var transform = _canvas.Turned(turn);
            Vector2? applied = null;
            foreach (var route in _routes)
            {
                frame.Cancellation.ThrowIfCancellationRequested();
                if (route.Arc is null || !Reaches(route, turn, frame.Visible))
                    continue;
                var strength = _displayed[route.Destination.Key];
                var paint = PaintOf(route, origin);
                var marked = frame.Highlight.IsMarked(route.Destination);
                var line = paint.Line(marked ? MarkedWidth : Step(1 + strength, 4));
                if (frame.HighContrast)
                {
                    line.Apply(draw, transform, ref applied);
                    draw.DrawCachedGeometry(line.Geometry, frame.Palette.Ink);
                    continue;
                }
                var brush = paint.Core(CoreColour(route, frame, marked));
                brush.Opacity = .18f + .82f * strength;
                line.Apply(draw, transform, ref applied);
                draw.DrawCachedGeometry(line.Geometry, brush);
            }
        }
    }

    // Widths move in steps, so animated activity rebuilds an arc's
    // realization only when it reaches the next step.
    private static float Step(float width, float steps) => MathF.Round(width * steps) / steps;

    internal bool HasStaleStrokes => _unstyled.Count > 0;

    /// <summary>
    /// Rebuilds the arcs a drawing left at an earlier width or scale, as far as the allowance goes.
    /// </summary>
    // A picture drawn for each few strokes rebuilt spent most of its time
    // drawing the arcs that had not changed, so the arcs are rebuilt here, and
    // drawn once when all are done.
    internal void RebuildStrokes(CancellationToken cancellation)
    {
        if (_unstyled.Count == 0)
            return;
        while (_unstyled.TryPeek(out var paint))
        {
            cancellation.ThrowIfCancellationRequested();
            if (!_budget.HasTime)
                return;
            paint.Restyle();
            _unstyled.Dequeue();
        }
        _strokes++;
#if CAPTURE
        _budget.Cause = "arcs";
#endif
        _budget.Redraw();
    }

    internal void ForgetUnstyled()
    {
        while (_unstyled.TryDequeue(out var paint))
            paint.Waits = false;
    }

    // A stroke width that a fade changed waits for the fade's next step,
    // which draws again with a new budget and changes many widths again.
    // Drawing again at once would draw the whole map at every frame of a fade
    // for the few strokes the budget allows in each drawing. After the fade
    // the arc waits for RebuildStrokes. An arc made for another scale waits there
    // during a fade too, because no step of the fade brings that scale back.
    // It does not ask for another drawing, as MapBudget.MayRebuild does: the arcs draw
    // last, so with many arcs the budget has ended before the later ones in
    // every drawing, and drawing again would never rebuild them.
    private bool MayRestyle(Paint paint, bool rescaled)
    {
        if (_budget.HasTime)
            return true;
        if ((rescaled || !_fade.IsRunning) && !paint.Waits)
        {
            paint.Waits = true;
            _unstyled.Enqueue(paint);
        }
        return false;
    }

    /// <summary>Releases the routes and the native resources; the drawn strengths stay for the next picture's fade.</summary>
    internal void Release()
    {
        ForgetUnstyled();
        foreach (var route in _routes)
            route.Release();
        _routes.Clear();
        ReleaseDeparted();
        _shown.Clear();
        _originMask?.Dispose();
        _originMask = null;
        ReleaseGlow();
        foreach (var halo in _halos.Values)
            halo.Dispose();
        _halos.Clear();
        _origin = null;
    }

    private void ReleaseGlow()
    {
        (_glowBlur?.Source as CropEffect)?.Dispose();
        _glowBlur?.Dispose();
        _glowBlur = null;
        _glowLines?.Dispose();
        _glowLines = null;
        _glowInputs = null;
    }

    // A route whose destination left the model departs, and its drawn strength
    // no longer starts a fade.
    private void Leave(Route route)
    {
        _displayed.Remove(route.Destination.Key);
        Depart(route);
    }

    /// <summary>Keeps a leaving route's arc and core brush for its place's return, or releases it when it has none.</summary>
    private void Depart(Route route)
    {
        if (route.Arc is null)
        {
            route.Release();
            return;
        }
        route.Paint?.ReleaseStrokes();
        _departedByKey[route.Destination.Key] = _departed.AddFirst(route);
        while (_departed.Count > _limit)
        {
            var oldest = _departed.Last!.Value;
            _departed.RemoveLast();
            _departedByKey.Remove(oldest.Destination.Key);
            oldest.Release();
        }
    }

    private bool TakeDeparted(DestinationKey key, [NotNullWhen(true)] out Route? route)
    {
        if (!_departedByKey.Remove(key, out var node))
        {
            route = null;
            return false;
        }
        _departed.Remove(node);
        route = node.Value;
        return true;
    }

    private void ReleaseDeparted()
    {
        foreach (var route in _departed)
        {
            route.Release();
        }
        _departed.Clear();
        _departedByKey.Clear();
    }

    /// <summary>The arc of a great circle on the map, and its length in map degrees.</summary>
    private CanvasGeometry Arc(GreatCircle circle, float scale, out float degrees, out Vector2[] segments)
    {
#if CAPTURE
        var started = Stopwatch.GetTimestamp();
#endif
        using var path = new CanvasPathBuilder(_canvas.Device);
        var view = _canvas.View;
        var count = Math.Max(8, (int)Math.Ceiling(circle.Angle * 48));
        var previous = view.Coordinates(circle.At(0));
        var lines = _segments;
        lines.Clear();
        var length = 0f;
        var tolerance = .25f / scale;
        path.BeginFigure(previous);
        for (var index = 1; index <= count; index++)
        {
            var point = view.Coordinates(circle.At((double)index / count));
            Trace((double)(index - 1) / count, previous, (double)index / count, point, 0);
        }
        path.EndFigure(CanvasFigureLoop.Open);
        degrees = length;
        segments = lines.ToArray();
        var geometry = CanvasGeometry.CreatePath(path);
#if CAPTURE
        _canvas.Measure("arc geometry", ref started);
#endif
        return geometry;

        void Trace(double start, Vector2 from, double end, Vector2 to, int depth)
        {
            var middle = (start + end) / 2;
            var point = view.Coordinates(circle.At(middle));
            var last = new Vector2(MapViewport.Wrap(to.X, from.X), to.Y);
            var chord = last - from;
            // Quarter points catch inflections; the depth limit bounds work at a pole.
            if (depth < 16 && (Error(point) > tolerance * tolerance
                || Error(view.Coordinates(circle.At((start + middle) / 2))) > tolerance * tolerance
                || Error(view.Coordinates(circle.At((middle + end) / 2))) > tolerance * tolerance))
            {
                Trace(start, from, middle, point, depth + 1);
                Trace(middle, point, end, to, depth + 1);
                return;
            }
            Append(to);

            float Error(Vector2 sample)
            {
                sample.X = MapViewport.Wrap(sample.X, (from.X + last.X) / 2);
                return DistanceSquared(sample, from, chord);
            }
        }

        void Append(Vector2 point)
        {
            var step = point - previous;
            step.X = MapViewport.Wrap(step.X, 0);
            length += step.Length();
            // Split at the map's edge instead of drawing a chord across the map.
            if (Math.Abs(point.X - previous.X) > 180)
            {
                const float width = 360;
                var unwrapped = point.X + (point.X > previous.X ? -width : width);
                var edge = previous.X > 0 ? width / 2 : -width / 2;
                var amount =
                    unwrapped == previous.X ? 0 : (edge - previous.X) / (unwrapped - previous.X);
                var crossing = new Vector2(edge, previous.Y + (point.Y - previous.Y) * amount);
                path.AddLine(crossing);
                lines.Add(previous);
                lines.Add(crossing);
                path.EndFigure(CanvasFigureLoop.Open);
                var opposite = new Vector2(-crossing.X, crossing.Y);
                path.BeginFigure(opposite);
                path.AddLine(point);
                lines.Add(opposite);
                lines.Add(point);
            }
            else
            {
                path.AddLine(point);
                lines.Add(previous);
                lines.Add(point);
            }
            previous = point;
        }
    }

    /// <summary>The shortest way over the globe from an origin to an end.</summary>
    internal readonly struct GreatCircle
    {
        private readonly Vector3 _from;
        private readonly Vector3 _tangent;

        internal GreatCircle(GeoPoint origin, GeoPoint end)
        {
            _from = Sphere(origin);
            var to = Sphere(end);
            Angle = Math.Acos(Math.Clamp(Vector3.Dot(_from, to), -1, 1));
            var tangent = to - _from * (float)Math.Cos(Angle);
            if (tangent.LengthSquared() < .00000001f)
                tangent = Vector3.Cross(_from, Math.Abs(_from.Z) < .9f ? Vector3.UnitZ : Vector3.UnitY);
            _tangent = Vector3.Normalize(tangent);
        }

        /// <summary>The angle between the ends, in radians.</summary>
        internal double Angle { get; }

        internal Rect Bounds(Rect sampled)
        {
            var low = sampled.Top;
            var high = sampled.Bottom;
            var polar = false;
            var phase = Math.Atan2(_tangent.Z, _from.Z);
            // Latitude extrema can fall between arc samples. Longitude is
            // monotonic between seams, except at a pole where it is undefined.
            for (var turn = -1; turn <= 1; turn++)
            {
                var angle = phase + turn * Math.PI;
                if (angle <= 0 || angle >= Angle)
                    continue;
                var latitude = At(angle / Angle).Latitude;
                low = Math.Min(low, -latitude);
                high = Math.Max(high, -latitude);
                polar |= Math.Abs(latitude) > 89.99;
            }
            return new Rect(polar ? -180 : sampled.Left, low, polar ? 360 : sampled.Width, high - low);
        }

        /// <summary>The point a fraction of the way from the origin to the end.</summary>
        internal GeoPoint At(double fraction)
        {
            var travelled = Angle * fraction;
            var direction = _from * (float)Math.Cos(travelled) + _tangent * (float)Math.Sin(travelled);
            return new GeoPoint(
                Math.Atan2(direction.Y, direction.X) * 180 / Math.PI,
                Math.Atan2(direction.Z, Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y))
                    * 180
                    / Math.PI
            );
        }

        private static Vector3 Sphere(GeoPoint point)
        {
            var longitude = point.Longitude * Math.PI / 180;
            var latitude = point.Latitude * Math.PI / 180;
            return new(
                (float)(Math.Cos(latitude) * Math.Cos(longitude)),
                (float)(Math.Cos(latitude) * Math.Sin(longitude)),
                (float)Math.Sin(latitude)
            );
        }
    }

    /// <summary>
    /// What the map draws of a destination apart from its strength: whether it
    /// has an arc, its role kinds, whether it is active, and whether it
    /// downloads more than it uploads, which sets its arc and glow colour.
    /// </summary>
    private readonly record struct Arranged(
        DestinationKey Key,
        bool Arc,
        bool Seeds,
        bool Leechers,
        bool Unknown,
        bool Active,
        bool Downloads
    )
    {
        internal static Arranged Of(Destination destination, bool arc) =>
            new(
                destination.Key,
                arc,
                destination.Totals.Seeds > 0,
                destination.Totals.Leechers > 0,
                destination.Totals.Unknown > 0,
                destination.Totals.Active > 0,
                destination.Downloads
            );
    }

    /// <summary>What the route glow depends on.</summary>
    private readonly record struct GlowInputs(
        Matrix3x2 View,
        Size Size,
        Color Down,
        Color Up,
        int Arrangement,
        int Strokes,
        IReadOnlySet<DestinationKey>? Selected,
        double Progress
    );

    private sealed class Route(Destination destination)
    {
        internal Destination Destination { get; set; } = destination;
        internal float Start { get; set; }
        internal Vector2[] Segments { get; set; } = [];
        internal float Strength { get; set; }
        internal CanvasGeometry? Arc
        {
            get => _arc;
            set
            {
                _arc = value;
                if (value is null)
                {
                    Reach = default;
                    return;
                }
                var sampled = Extent.Of(value.ComputeBounds());
                var bounds = Path.Bounds(new Rect(sampled.Low.X, sampled.Low.Y,
                    sampled.High.X - sampled.Low.X, sampled.High.Y - sampled.Low.Y));
                Reach = new Extent(new Vector2((float)bounds.Left, (float)bounds.Top),
                    new Vector2((float)bounds.Right, (float)bounds.Bottom));
            }
        }

        private CanvasGeometry? _arc;

        /// <summary>Conservative bounds of the analytical path in map coordinates.</summary>
        internal Extent Reach { get; private set; }
        internal Rect Bounds => new(Reach.Low.X, Reach.Low.Y,
            Reach.High.X - Reach.Low.X, Reach.High.Y - Reach.Low.Y);
        internal float Scale { get; set; }

        /// <summary>The way <see cref="Arc"/> traces, which its dots follow.</summary>
        internal GreatCircle Path { get; set; }

        /// <summary>
        /// The overview length in map degrees, retained across guide refinements
        /// so zooming never changes a dot's trip time.
        /// </summary>
        internal float Degrees { get; set; }

        /// <summary>The brushes for <see cref="Arc"/>; a refined guide keeps them (<see cref="Refine"/>).</summary>
        internal Paint? Paint { get; set; }

        /// <summary>Replaces the guide with a finer one of the same path.</summary>
        internal void Refine(CanvasGeometry arc, Vector2[] segments, float detail)
        {
            _arc?.Dispose();
            Arc = arc;
            Segments = segments;
            Scale = detail;
            Paint?.Trace(arc);
        }

        private Inspection.Target? _target;

        /// <summary>
        /// The route's target in an inspection. Every picture is inspected, so
        /// the target is made again only when its place or its path changed.
        /// </summary>
        internal Inspection.Target Target(Destination destination)
        {
            if (
                _target is not { } target
                || !ReferenceEquals(target.Destination, destination)
                || target.Reach != Reach
                || !ReferenceEquals(target.Segments, Segments)
            )
            {
                _target = new Inspection.Target(destination, Reach, Segments);
            }
            return _target;
        }

        /// <summary>Moves the arc and its brushes to <paramref name="other"/>, leaving this route without them.</summary>
        internal void MoveTo(Route other)
        {
            other.Path = Path;
            other._arc = _arc;
            other.Reach = Reach;
            other.Segments = Segments;
            other.Scale = Scale;
            other.Degrees = Degrees;
            other.Paint = Paint;
            Arc = null;
            Segments = [];
            Paint = null;
        }

        internal void Release()
        {
            Arc?.Dispose();
            Paint?.Dispose();
            Arc = null;
            Segments = [];
            Paint = null;
        }
    }

    private CanvasRadialGradientBrush Halo(Color colour)
    {
        if (!_halos.TryGetValue(colour, out var halo))
        {
            halo = new CanvasRadialGradientBrush(
                _canvas.Device,
                [
                    new CanvasGradientStop { Position = 0, Color = Colour.Alpha(colour, .3) },
                    new CanvasGradientStop { Position = 1, Color = colour },
                ]
            );
            _halos[colour] = halo;
        }
        return halo;
    }

    private Paint PaintOf(Route route, GeoPoint origin) =>
        route.Paint ??= new Paint(this, route, origin);

    // Gradient brushes and realizations are expensive to create, and each one
    // adds native memory pressure that can force a full garbage collection.
    // Each arc therefore keeps its core brush and strokes, and a frame only
    // sets their size and opacity. A route that leaves the subject or the
    // shown routes keeps its core brush in _departed, so it is not built again
    // when its place returns; the strokes, which hold most of the native
    // memory, are made again. They follow the map's scale under its rebuild
    // limit.
    // The arc stays owned by its route; its endpoints are geographic
    // coordinates.
    private sealed class Paint(
        MapArcs map,
        Route route,
        GeoPoint origin
    ) : IDisposable
    {
        private CanvasGeometry _arc = route.Arc!;
        private readonly Vector2 _start = map._canvas.View.Coordinates(origin);
        private readonly Vector2 _end = map._canvas.View.Coordinates(route.Destination.Point);
        private CanvasRadialGradientBrush? _core;
        private Color _coreColour;
        private Vector2 _coreScale;
        private Matrix3x2 _coreTransform;
        private MapStroke? _glow;
        private MapStroke? _line;
        private float _glowWidth;
        private float _lineWidth;
        // The widths the latest drawing asked for.
        private float _glowWanted;
        private float _lineWanted;
        private bool _disposed;

        /// <summary>Whether the map's queue of arcs left at an earlier width or scale holds this one.</summary>
        internal bool Waits { get; set; }

        internal MapStroke Glow(float width) => Realize(ref _glow, ref _glowWidth, ref _glowWanted, width);

        internal MapStroke Line(float width) => Realize(ref _line, ref _lineWidth, ref _lineWanted, width);

        /// <summary>
        /// Releases the strokes, which hold most of an arc's native memory, and keeps the core
        /// brush, which takes the longest to create and depends only on the end points, colour
        /// and scale. The next drawing makes the strokes again.
        /// </summary>
        internal void ReleaseStrokes()
        {
            _glow?.Geometry.Dispose();
            _line?.Geometry.Dispose();
            _glow = null;
            _line = null;
        }

        /// <summary>Follows a refined guide of the same route; see <see cref="ReleaseStrokes"/>.</summary>
        internal void Trace(CanvasGeometry arc)
        {
            ReleaseStrokes();
            _arc = arc;
        }

        /// <summary>
        /// Rebuilds the strokes and the core brush a drawing left at an earlier width or scale,
        /// whatever the budget, which the caller keeps to.
        /// </summary>
        internal void Restyle()
        {
            Waits = false;
            // An arc without its line has left the picture since it was queued, and it is
            // rebuilt when it draws again.
            if (_disposed || _line is null)
            {
                return;
            }

            Rebuild(ref _line, ref _lineWidth, _lineWanted);
            if (_glow is not null)
            {
                Rebuild(ref _glow, ref _glowWidth, _glowWanted);
            }

            if (_core is not null && !map._canvas.IsCurrent(_coreScale))
            {
                CreateCore(_coreColour);
            }
        }

        private MapStroke Realize(
            ref MapStroke? stroke,
            ref float made,
            ref float wanted,
            float width
        )
        {
            wanted = width;
            if (stroke is { } cached)
            {
                var current = map._canvas.IsCurrent(cached.Scale);
                if (current && made == width || !map.MayRestyle(this, rescaled: !current))
                    return cached;
            }
            return Rebuild(ref stroke, ref made, width);
        }

        private MapStroke Rebuild(ref MapStroke? stroke, ref float made, float width)
        {
            if (stroke is { } cached && made == width && map._canvas.IsCurrent(cached.Scale))
                return cached;
            stroke?.Geometry.Dispose();
            stroke = map._canvas.CreateStroke(_arc, width);
            made = width;
            return stroke.Value;
        }

        // One radial brush around the destination carries both the brightness
        // along the route and the landing fade, so an arc needs no layer of its
        // own. The fade is measured on screen, so a scale change rebuilds it.
        // Selection colours apply immediately; scale refinement can wait for
        // the rebuild allowance.
        internal CanvasRadialGradientBrush Core(Color colour)
        {
            if (
                _core is null
                || _coreColour != colour
                || (!map._canvas.IsCurrent(_coreScale) && map.MayRestyle(this, rescaled: true))
            )
            {
                CreateCore(colour);
            }

            var transform = Matrix3x2.CreateScale(_line?.Scale ?? Vector2.One);
            if (_coreTransform != transform)
            {
                _core.Transform = transform;
                _coreTransform = transform;
            }
            return _core;
        }

        [MemberNotNull(nameof(_core))]
        private void CreateCore(Color colour)
        {
            var scale = map._canvas.View.AxisScale;
            var length = Math.Max(1, ((_end - _start) * scale).Length());
            _core?.Dispose();
            _core = new CanvasRadialGradientBrush(map._canvas.Device, CoreStops(colour, length))
            {
                Center = _end,
                RadiusX = length / scale.X,
                RadiusY = length / scale.Y,
            };
            _coreColour = colour;
            _coreScale = scale;
            _coreTransform = Matrix3x2.Identity;
        }

        private static CanvasGradientStop[] CoreStops(Color colour, float length)
        {
            var landed = 30 / length;
            Span<float> positions = stackalloc float[]
            {
                0,
                landed / 4,
                landed / 2,
                landed * 3 / 4,
                landed,
                .2f,
                .65f,
                1,
            };
            positions.Sort();
            var count = positions.Length;
            while (positions[count - 1] > 1)
            {
                count--;
            }
            var stops = new CanvasGradientStop[count];
            for (var index = 0; index < count; index++)
            {
                var position = positions[index];
                stops[index] = new CanvasGradientStop
                {
                    Position = position,
                    Color = Colour.Alpha(colour, Route(1 - position) * Landing(position * length)),
                };
            }
            return stops;
        }

        /// <summary>Brightness at a fraction of the way from origin to destination.</summary>
        private static double Route(double along) =>
            along < .35 ? .55 + .45 * along / .35
            : along < .8 ? 1 - .1 * (along - .35) / .45
            : .9 - .25 * (along - .8) / .2;

        public void Dispose()
        {
            _disposed = true;
            _core?.Dispose();
            _glow?.Geometry.Dispose();
            _line?.Geometry.Dispose();
        }
    }
}
