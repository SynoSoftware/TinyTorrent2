using System.Diagnostics;
using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Syno.TinyTorrent.Controls;
using Syno.TinyTorrent.Shared;
using static Syno.TinyTorrent.Torrents.MapModel;
using static Syno.TinyTorrent.Torrents.MapRenderer;

namespace Syno.TinyTorrent.Torrents;

/// <summary>
/// Draws the map's land: each country's fill with its activity shading, then the borders. It
/// traces the outlines and keeps the native geometry made from them.
/// </summary>
internal sealed class MapLand(MapCanvas canvas, MapBudget budget, Dictionary<string, Geography.Country> world)
{
    private readonly MapCanvas _canvas = canvas;
    private readonly MapBudget _budget = budget;
    private readonly Dictionary<string, Geography.Country> _world = world;
    private readonly Dictionary<string, Outline> _outlines = [];
    private readonly Dictionary<string, IEnumerator<Outline?>> _traces = [];
    private readonly Dictionary<string, Fill> _fills = [];
    // Border pieces the latest picture drew from another scale.
    private readonly Queue<Piece> _staleBorders = new();
    private Extent _window;
    private float _windowDetail;
    private float _detail;
    // Each country's activity strength where the fade starts, where it ends, and as last drawn.
    private readonly Dictionary<string, float> _starts = [];
    private readonly Dictionary<string, float> _targets = [];
    private readonly Dictionary<string, float> _drawn = [];
    // What the shading of each estimated country depends on apart from its strength, and the
    // buffer for the next one.
    private List<(string Code, bool Active)> _arranged = [];
    private List<(string Code, bool Active)> _arranging = [];

    /// <summary>Takes the countries' new strengths, which their shading fades to.</summary>
    /// <returns>Whether the shading changed apart from its strength.</returns>
    internal bool Arrange(Presentation model)
    {
        _starts.Clear();
        _targets.Clear();
        _arranging.Clear();
        foreach (var group in model.Countries.Values)
        {
            var strength = MapFade.Strength(group.Down + group.Up);
            _targets[group.Code] = strength;
            _starts[group.Code] = _drawn.GetValueOrDefault(group.Code, strength);
            if (group.Estimated)
                _arranging.Add((group.Code, group.Active > 0));
        }
        foreach (var code in _drawn.Keys)
        {
            if (!model.Countries.ContainsKey(code))
                _drawn.Remove(code);
        }
        var changed = !_arranging.SequenceEqual(_arranged);
        (_arranged, _arranging) = (_arranging, _arranged);
        return changed;
    }

    /// <summary>The largest change of a strength that the shading shows.</summary>
    internal float Change
    {
        get
        {
            var change = 0f;
            foreach (var (code, active) in _arranged)
            {
                if (active)
                    change = Math.Max(change, Math.Abs(_targets[code] - _starts[code]));
            }
            return change;
        }
    }

    /// <summary>Stays at the drawn strengths instead of the new ones.</summary>
    internal void KeepStrengths()
    {
        foreach (var (code, start) in _starts)
            _targets[code] = start;
    }

    /// <summary>
    /// Traces every country that has no outline yet, without the rebuild allowance, so the
    /// first picture of a map shows all of its land before any arc. Sliced over the allowance,
    /// the land would take many drawings, each showing arcs over missing countries. This runs
    /// once per map; a cancellation keeps the outlines already traced.
    /// </summary>
    /// <returns>Whether it traced a country, as the first drawing of a map's land does.</returns>
    internal bool TraceMissing(CancellationToken cancellation)
    {
        UpdateDetail();
        _budget.Lift();
        var found = false;
        foreach (var country in _world.Values)
        {
            cancellation.ThrowIfCancellationRequested();
            if (country.Rings.Length == 0 || _outlines.ContainsKey(country.Code))
                continue;
            if (Trace(country) is { } traced)
            {
                _outlines[country.Code] = traced;
                found = true;
            }
        }
        return found;
    }

    /// <param name="first">What <see cref="TraceMissing"/>, which runs before each drawing, returned.</param>
    internal void Draw(CanvasDrawingSession draw, Frame frame, bool first)
    {
        _staleBorders.Clear();
        MoveWindow(frame.Visible);
        // The drawn strengths start the next fade.
        foreach (var (code, _) in _arranged)
            _drawn[code] = _starts[code] + (_targets[code] - _starts[code]) * (float)frame.Progress;
        DrawFills(draw, frame);
#if CAPTURE
        _canvas.Lap("fills");
#endif
        DrawBorders(draw, frame, first);
        draw.Transform = Matrix3x2.Identity;
#if CAPTURE
        _canvas.Lap("borders");
#endif
    }

    // A ring moved to within a turn of the centre can reach past 180°,
    // so each country tests every turn. It traces and realizes, and so
    // spends rebuild budget, only where it shows.
    private void DrawFills(CanvasDrawingSession draw, Frame frame)
    {
        var land = frame.Palette.Land;
        // Adjacent antialiased fills add their edge coverage without a seam.
        var blend = draw.Blend;
        draw.Blend = CanvasBlend.Add;
        for (var turn = -1; turn <= 1; turn++)
        {
            draw.Transform = _canvas.Turned(turn);
            foreach (var (code, traced) in _outlines)
            {
                frame.Cancellation.ThrowIfCancellationRequested();
                if (!traced.Extent.Moved(360 * turn).Overlaps(frame.Visible))
                    continue;
                // A zoom reaches a new detail every few frames, so an outline traced
                // while the view moves is soon replaced. As with guides, it is traced
                // once, at the view's rest.
                var stale = traced.Detail != _detail;
                if (stale && _budget.IsMoving)
                    _budget.WaitsForRest = true;
                var outline = !stale || _budget.IsMoving || !_budget.MayRebuild() ? traced : Retrace(code, traced);
                var fill = land;
                if (frame.Model.Countries.TryGetValue(code, out var group) && group.Estimated)
                    fill = Colour.Mix(land, frame.Palette.Download, group.Active > 0 ? .1 + .35 * _drawn[code] : .08);
                if (Filled(code, outline, turn, frame.Visible) is { } cached)
                    draw.DrawCachedGeometry(cached, fill);
            }
        }
        draw.Blend = blend;
    }

    private void DrawBorders(CanvasDrawingSession draw, Frame frame, bool first)
    {
        var ink = frame.Palette.Ink;
        var border = Colour.Alpha(frame.Palette.Edge, .5 / BorderWidth);
        for (var turn = -1; turn <= 1; turn++)
        {
            var transform = _canvas.Turned(turn);
            Vector2? applied = null;
            foreach (var outline in _outlines.Values)
            {
                if (!outline.Extent.Moved(360 * turn).Overlaps(frame.Visible))
                    continue;
                foreach (var piece in outline.Pieces)
                {
                    frame.Cancellation.ThrowIfCancellationRequested();
                    if (!piece.Extent.Moved(360 * turn).Overlaps(frame.Visible))
                        continue;
                    if (Stroked(piece, first) is not { } stroke)
                        continue;
                    if (!_canvas.IsCurrent(stroke.Scale, BorderTolerance))
                        _staleBorders.Enqueue(piece);
                    stroke.Apply(draw, transform, ref applied);
                    var widened = _canvas.View.AxisScale / stroke.Scale;
                    draw.DrawCachedGeometry(stroke.Geometry,
                        frame.HighContrast ? ink : Colour.Alpha(border, 2 / (widened.X + widened.Y)));
                }
            }
        }
    }

    private void UpdateDetail()
    {
        // Half-DIP simplification changes in powers of two; DrawFills retraces only
        // visible countries, within its rebuild allowance.
        if (_canvas.View.ViewScale <= 0)
            return;
        var detail = MathF.Pow(2, MathF.Round(MathF.Log2(.5f / _canvas.View.ViewScale)));
        if (detail == _detail)
            return;
        foreach (var trace in _traces.Values)
            trace.Dispose();
        _traces.Clear();
        _detail = detail;
    }

    // Returns null when the allowance ended first; the next call continues the trace.
    private Outline? Trace(Geography.Country country)
    {
#if CAPTURE
        var started = Stopwatch.GetTimestamp();
#endif
        if (!_traces.TryGetValue(country.Code, out var work))
            _traces[country.Code] = work = TraceOutline(country).GetEnumerator();
        Outline? completed = null;
        while (_budget.MayRebuild() && work.MoveNext())
        {
            if (work.Current is not { } outline)
                continue;
            completed = outline;
            work.Dispose();
            _traces.Remove(country.Code);
            break;
        }
#if CAPTURE
        _canvas.Measure("trace slice", ref started);
#endif
        return completed;
    }

    // A ring never jumps across 180°, so it moves whole to within a turn of
    // the centre. Draw shows any part past a map edge through a copy of the
    // country on the other side. Only points at or above _detail are traced;
    // a ring left with fewer than three is too small to see. The border holds
    // only the sections this country draws, so each line is stroked once.
    private IEnumerable<Outline?> TraceOutline(Geography.Country country)
    {
        List<Vector2[]> rings = [];
        List<Piece> pieces = [];
        List<Vector2[]> lines = [];
        var gathered = 0;
        var extent = Extent.Empty;
        List<Vector2> ring = [];
        List<Vector2> line = [];
        var scanned = 0;
        var published = false;
        var meridian = _canvas.View.Meridian;
        try
        {
            foreach (var parts in country.Rings)
            {
                yield return null;
                ring.Clear();
                foreach (var part in parts)
                    foreach (var _ in Collect(part, ring, false))
                        yield return null;
                var low = float.MaxValue;
                var high = float.MinValue;
                for (var index = 0; index < ring.Count; index++)
                {
                    var point = ring[index];
                    low = Math.Min(low, point.X);
                    high = Math.Max(high, point.X);
                    if (index % Piece.Length == Piece.Length - 1)
                        yield return null;
                }
                var shift = 360 * MathF.Round(-((low + high) / 2 - meridian) / 360) - meridian;
                var placed = new Vector2[ring.Count];
                for (var index = 0; index < ring.Count; index++)
                {
                    var point = new Vector2(ring[index].X + shift, -ring[index].Y);
                    placed[index] = point;
                    extent = extent.With(new Extent(point, point));
                    if (index % Piece.Length == Piece.Length - 1)
                        yield return null;
                }
                // A ring too small to draw still counts, so the country shows,
                // and is traced finer, once zooming makes it large enough.
                if (placed.Length < 3)
                    continue;
                rings.Add(placed);
                foreach (var part in parts)
                {
                    if (!part.Draws)
                        continue;
                    line.Clear();
                    foreach (var _ in Collect(part, line, true))
                        yield return null;
                    // Short parts share a draw; split parts share endpoints.
                    for (var start = 0; start < line.Count - 1; start += Piece.Length - 1)
                    {
                        var count = Math.Min(Piece.Length, line.Count - start);
                        if (gathered + count > Piece.Length)
                            Gather();
                        lines.Add(Place(line, start, count, shift));
                        gathered += count;
                        yield return null;
                    }
                }
            }
            Gather();
            foreach (var piece in pieces)
            {
                for (var turn = -1; turn <= 1; turn++)
                {
                    if (!piece.Extent.Moved(360 * turn).Overlaps(_window))
                        continue;
                    Restroke(piece);
                    break;
                }
                yield return null;
            }
            published = true;
            yield return new Outline([.. rings], [.. pieces], extent, _detail);
        }
        finally
        {
            if (!published)
                foreach (var piece in pieces)
                    piece.Dispose();
        }

        void Gather()
        {
            if (lines.Count == 0)
                return;
            pieces.Add(new Piece([.. lines]));
            lines.Clear();
            gathered = 0;
        }

        // A part starts where the previous one ends, so a ring takes each
        // part's start from the part before it.
        IEnumerable<bool> Collect(Geography.Part part, List<Vector2> points, bool start)
        {
            var section = part.Section;
            for (var step = start ? 0 : 1; step < section.Length; step++)
            {
                var vertex = section[part.Reversed ? section.Length - 1 - step : step];
                if (vertex.Level >= _detail)
                    points.Add(vertex.Position);
                if (++scanned == Piece.Length)
                {
                    scanned = 0;
                    yield return true;
                }
            }
        }

        // Map coordinates: longitude moved by the ring's shift, latitude inverted.
        static Vector2[] Place(List<Vector2> points, int start, int count, float shift)
        {
            var placed = new Vector2[count];
            for (var index = 0; index < count; index++)
            {
                var point = points[start + index];
                placed[index] = new Vector2(point.X + shift, -point.Y);
            }
            return placed;
        }
    }

    // The complete old outline stays usable until its replacement is ready;
    // partial rings never replace a country's fill.
    private Outline Retrace(string code, Outline outline)
    {
        if (Trace(_world[code]) is not { } traced)
            return outline;
        outline.Dispose();
        // Replacing a value keeps DrawFills' enumeration of _outlines valid.
        _outlines[code] = traced;
        return traced;
    }

    // Keep clipped fills across half a view of panning, so dragging does not
    // repeatedly tessellate coastlines. Longitude turns share the crop.
    private void MoveWindow(Extent visible)
    {
        var span = visible.High - visible.Low;
        var needed = visible.Grown(span / 2);
        if (_windowDetail == _detail)
        {
            for (var turn = -1; turn <= 1; turn++)
            {
                if (_window.Moved(360 * turn).Contains(needed))
                {
                    _window = _window.Moved(360 * turn);
                    return;
                }
            }
        }
        _window = visible.Grown(span);
        _windowDetail = _detail;
    }

    // A fill keeps drawing its last realization, at another detail or window,
    // until the budget replaces it; a country with none yet shows no fill,
    // because a plain fill of a large country takes far longer than a frame.
    // A clipped fill whose window no longer holds the country's visible part
    // would show its cut edge, as after a fast drag, so it is replaced even
    // past the budget.
    private CanvasCachedGeometry? Filled(
        string code,
        Outline outline,
        int turn,
        Extent visible
    )
    {
        // The window in the outline's own coordinates, for the turn it shows in.
        var window = _window.Moved(-360 * turn);
        var turns = 0;
        for (var other = -1; other <= 1; other++)
        {
            if (outline.Extent.Moved(360 * other).Overlaps(_window))
                turns++;
        }
        // A country the window holds whole, or meets in two turns, stays whole.
        Extent? clip = turns > 1 || window.Contains(outline.Extent) ? null : window;
        var found = _fills.TryGetValue(code, out var fill);
        var covers =
            !found
            || fill.Window is not { } made
            || made.Contains(visible.Moved(-360 * turn).Within(outline.Extent));
        if (
            (found && fill.Detail == outline.Detail && (fill.Window is null || fill.Window == clip))
            || (covers && !_budget.MayRebuild())
        )
            return found ? fill.Geometry : null;
#if CAPTURE
        var started = Stopwatch.GetTimestamp();
#endif
        using var path = new CanvasPathBuilder(_canvas.Device);
        path.SetFilledRegionDetermination(CanvasFilledRegionDetermination.Alternate);
        var figures = 0;
        foreach (var ring in outline.Rings)
        {
            var points = clip is { } bounds ? Crop(ring, bounds) : ring;
            if (points.Count < 3)
                continue;
            AddFigure(path, points, CanvasFigureLoop.Closed);
            figures++;
        }
        fill.Geometry?.Dispose();
        CanvasCachedGeometry? geometry = null;
        if (figures > 0)
        {
            using var shape = CanvasGeometry.CreatePath(path);
            // Country fills contain only lines; changing the view cannot expose
            // curve-flattening error, so only a detail or window change replaces one.
            geometry = CanvasCachedGeometry.CreateFill(
                shape,
                CanvasGeometry.ComputeFlatteningTolerance(_canvas.Dpi, _canvas.View.ViewScale)
            );
        }
        _fills[code] = new Fill(geometry, outline.Detail, clip);
#if CAPTURE
        _canvas.Measure("fill realization", ref started);
#endif
        return geometry;
    }

    // Crop's buffers: the ring cut so far, and the cut it returns, which its caller reads before
    // the next Crop.
    private readonly List<Vector2> _cut = [];
    private readonly List<Vector2> _cropped = [];

    // Sutherland-Hodgman: the part of a ring inside a window. Each ring is cut
    // on its own, so the Alternate fill keeps every hole inside the window.
    private IReadOnlyList<Vector2> Crop(Vector2[] ring, Extent window)
    {
        var extent = Extent.Of(ring);
        if (window.Contains(extent))
            return ring;
        if (!window.Overlaps(extent))
            return [];
        var low = window.Low;
        var high = window.High;
        Cut(ring, _cut, point => point.X >= low.X, (a, b) => Across(a, b, (low.X - a.X) / (b.X - a.X)));
        Cut(_cut, _cropped, point => point.X <= high.X, (a, b) => Across(a, b, (high.X - a.X) / (b.X - a.X)));
        Cut(_cropped, _cut, point => point.Y >= low.Y, (a, b) => Across(a, b, (low.Y - a.Y) / (b.Y - a.Y)));
        Cut(_cut, _cropped, point => point.Y <= high.Y, (a, b) => Across(a, b, (high.Y - a.Y) / (b.Y - a.Y)));
        return _cropped;

        static Vector2 Across(Vector2 from, Vector2 to, float amount) => from + (to - from) * amount;

        static void Cut(
            IReadOnlyList<Vector2> points,
            List<Vector2> kept,
            Func<Vector2, bool> inside,
            Func<Vector2, Vector2, Vector2> edge
        )
        {
            kept.Clear();
            if (points.Count == 0)
            {
                return;
            }
            var previous = points[^1];
            for (var index = 0; index < points.Count; index++)
            {
                var point = points[index];
                if (inside(point) != inside(previous))
                {
                    kept.Add(edge(previous, point));
                }
                if (inside(point))
                {
                    kept.Add(point);
                }
                previous = point;
            }
        }
    }

    private static void AddFigure(
        CanvasPathBuilder path,
        IReadOnlyList<Vector2> points,
        CanvasFigureLoop loop
    )
    {
        path.BeginFigure(points[0]);
        for (var index = 1; index < points.Count; index++)
            path.AddLine(points[index]);
        path.EndFigure(loop);
    }

    // A piece's first stroke takes the rebuild budget like any other. Every country traced at
    // a new detail needs strokes for all its pieces, and making them in one drawing held the
    // shared device for up to 2.8 s, so the game loop could not present. A piece without a
    // stroke draws in a later pass. The drawing that first traces a map's land is the
    // exception: no piece has a stroke yet, so the pieces it shows take theirs at once, and
    // the map's first picture has its borders.
    private MapStroke? Stroked(Piece piece, bool first)
    {
        if (piece.Stroke is null && (first || _budget.MayRebuild()))
            Restroke(piece);
        return piece.Stroke;
    }

    internal bool HasStaleBorders => _staleBorders.Count > 0;

    /// <summary>
    /// Replaces the borders the latest picture drew from another scale, as far as the allowance
    /// goes. They keep drawing meanwhile, and the map draws once when all are replaced.
    /// </summary>
    internal void RebuildBorders(CancellationToken cancellation)
    {
        if (_staleBorders.Count == 0)
            return;
        while (_staleBorders.TryPeek(out var piece))
        {
            cancellation.ThrowIfCancellationRequested();
            if (piece.Stroke is not { } made || !_canvas.IsCurrent(made.Scale, BorderTolerance))
            {
                if (!_budget.HasTime)
                    return;
                Restroke(piece);
            }
            _staleBorders.Dequeue();
        }
#if CAPTURE
        _budget.Cause = "borders";
#endif
        _budget.Redraw();
    }

    internal void ForgetStaleBorders() => _staleBorders.Clear();

    private void Restroke(Piece piece)
    {
        piece.Stroke?.Geometry.Dispose();
        piece.Stroke = _canvas.CreateStroke(piece.Line(_canvas.Device), BorderWidth);
    }

    // A border carries half a DIP of ink. Below one physical pixel its
    // antialiasing breaks into uneven steps, so it widens to a pixel and
    // DrawBorders fades its colour to keep the same ink.
    private float BorderWidth => Math.Max(.5f, 96 / _canvas.Dpi);

    // A border's ink follows its width error, so it keeps its weight over a
    // larger change than a route, and a pan toward a pole rebuilds it half as
    // often.
    private const float BorderTolerance = .1f;

    /// <summary>Releases the outlines and the native geometry; the drawn strengths stay for the next picture's fade.</summary>
    internal void Release()
    {
        foreach (var trace in _traces.Values)
            trace.Dispose();
        _traces.Clear();
        foreach (var outline in _outlines.Values)
            outline.Dispose();
        _outlines.Clear();
        _staleBorders.Clear();
        foreach (var fill in _fills.Values)
            fill.Geometry?.Dispose();
        _fills.Clear();
        _windowDetail = 0;
    }

    /// <summary>
    /// A country's points in map coordinates, traced at one outline detail.
    /// Extent bounds its rings and pieces.
    /// </summary>
    private sealed record Outline(Vector2[][] Rings, Piece[] Pieces, Extent Extent, float Detail)
        : IDisposable
    {
        public void Dispose()
        {
            foreach (var piece in Pieces)
                piece.Dispose();
        }
    }

    /// <summary>Lines of one country's border, short enough together to stroke within one rebuild budget.</summary>
    private sealed class Piece(Vector2[][] lines) : IDisposable
    {
        // A stroke takes time in proportion to its points to build.
        internal const int Length = 512;

        private CanvasGeometry? _line;

        internal Extent Extent { get; } =
            lines.Aggregate(Extent.Empty, (extent, line) => extent.With(Extent.Of(line)));

        /// <summary>The last stroke built, possibly at another scale; null before the first.</summary>
        internal MapStroke? Stroke { get; set; }

        internal CanvasGeometry Line(ICanvasResourceCreator creator)
        {
            if (_line is null)
            {
                using var path = new CanvasPathBuilder(creator);
                foreach (var line in lines)
                    AddFigure(path, line, CanvasFigureLoop.Open);
                _line = CanvasGeometry.CreatePath(path);
            }
            return _line;
        }

        public void Dispose()
        {
            _line?.Dispose();
            Stroke?.Geometry.Dispose();
        }
    }

    /// <summary>
    /// A country's realized fill, null when nothing of it lies in its window,
    /// with the detail it was traced at and the window it was clipped to, null
    /// when it is whole.
    /// </summary>
    private readonly record struct Fill(CanvasCachedGeometry? Geometry, float Detail, Extent? Window);
}
