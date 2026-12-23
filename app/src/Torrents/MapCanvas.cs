using System.Diagnostics;
using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using static Syno.TinyTorrent.Torrents.MapRenderer;

namespace Syno.TinyTorrent.Torrents;

/// <summary>What the land and the arcs draw on: the device, its DPI and the view, with the strokes made for them.</summary>
internal sealed class MapCanvas(CanvasDevice device, float dpi, MapViewport view)
{
    // Miter joins spike past the line at sharp outline corners.
    private static readonly CanvasStrokeStyle Rounded = new() { LineJoin = CanvasLineJoin.Round };

    internal CanvasDevice Device { get; } = device;
    internal float Dpi { get; } = dpi;
    internal MapViewport View { get; set; } = view;

    /// <summary>The part of the map in view, which holds at most one turn of longitude.</summary>
    internal Extent Shown
    {
        get
        {
            var low = View.ToMap(Vector2.Zero);
            var west = Math.Max(low.X, View.Center.X - 180);
            var east = Math.Min(View.ToMap(new Vector2((float)View.Size.Width, 0)).X, View.Center.X + 180);
            return new(
                new Vector2(west, low.Y),
                new Vector2(east, View.ToMap(new Vector2(0, (float)View.Size.Height)).Y)
            );
        }
    }

    /// <summary>
    /// The view's transform for a copy of the map <paramref name="turn"/> turns of longitude to
    /// the east. A shape near a map edge also draws a turn away, so it continues on the other side.
    /// </summary>
    internal Matrix3x2 Turned(int turn) => Matrix3x2.CreateTranslation(360 * turn, 0) * View.Transform;

    /// <summary>Whether geometry made at <paramref name="scale"/> still looks the same in the view.</summary>
    internal bool IsCurrent(Vector2 scale, float tolerance = .05f)
    {
        var change = View.AxisScale / scale - Vector2.One;
        return Math.Abs(change.X) <= tolerance && Math.Abs(change.Y) <= tolerance;
    }

    /// <summary>A stroke of map geometry at the view's scale, <paramref name="width"/> DIPs wide on screen.</summary>
    // Direct2D rasterizes a plain geometry on the CPU at every draw, at a cost
    // that grows with its size on screen, so zoomed arcs took most of a second.
    // A realization is tessellated once for a scale and then drawn by the GPU,
    // but making one is slow, and a scale change makes one for every visible
    // border piece and arc. Each worker pass replaces retained strokes only
    // while MapBudget allows it. First strokes are prepared once before recording,
    // so raw drawing never repeats their tessellation. While IsCurrent holds,
    // a realization looks the same; one
    // further off, or made at another outline detail, still draws, a little too
    // wide, narrow or coarse, until its turn. A country's outline is traced
    // again at the current detail only when it shows and the view rests, so
    // the budget goes only to countries that show.
    internal MapStroke CreateStroke(CanvasGeometry source, float width)
    {
        // Widen after applying both axis scales, so the cached pen stays round.
        var scale = View.AxisScale;
        using var geometry = source.Transform(Matrix3x2.CreateScale(scale));
        return new MapStroke(
            CanvasCachedGeometry.CreateStroke(
                geometry,
                width,
                Rounded,
                CanvasGeometry.ComputeFlatteningTolerance(Dpi, 1)
            ),
            scale
        );
    }

#if CAPTURE
    private long _lap;

    internal Action<string, double>? WorkMeasured { get; set; }

    internal void StartLap() => _lap = Stopwatch.GetTimestamp();

    /// <summary>Reports the time since the drawing's previous phase ended.</summary>
    internal void Lap(string phase) => Measure(phase, ref _lap);

    internal void Measure(string phase, ref long started)
    {
        WorkMeasured?.Invoke(phase, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        started = Stopwatch.GetTimestamp();
    }
#endif
}

/// <summary>A realized stroke and the axis scale it was made at.</summary>
internal readonly record struct MapStroke(CanvasCachedGeometry Geometry, Vector2 Scale)
{
    /// <summary>
    /// Sets the transform that draws the stroke in <paramref name="view"/>, unless
    /// <paramref name="applied"/>, the scale of the stroke drawn before it, has set it already.
    /// </summary>
    internal void Apply(CanvasDrawingSession draw, Matrix3x2 view, ref Vector2? applied)
    {
        if (applied == Scale)
            return;
        draw.Transform = Matrix3x2.CreateScale(Vector2.One / Scale) * view;
        applied = Scale;
    }
}
