using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Dispatching;
using Syno.TinyTorrent.Shared;
using Windows.UI;
using static Syno.TinyTorrent.Torrents.MapModel;

namespace Syno.TinyTorrent.Torrents;

/// <summary>
/// Draws the map's pictures on a thread of its own. It takes the latest request, prepares and
/// rasterizes its picture, and leaves the completed one for the game loop of <see cref="MapMotion"/>
/// to take, so neither the UI nor the game loop waits for native drawing.
/// </summary>
internal sealed class MapPainter : IDisposable
{
    // Shared with the UI thread and the game loop. The request, its cancellation and _ready change
    // under _gate. The pictures the game loop returned wait in _free.
    private readonly object _gate = new();
    private readonly SemaphoreSlim _changed = new(0, 1);
    private readonly CancellationTokenSource _shutdown = new();
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ConcurrentQueue<MapPicture> _free = new();
    private Request? _request;
    private CancellationTokenSource? _cancellation;
    private TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Completed? _pending;
    private volatile bool _disposed;

    // Read by the worker only, which posts to them.
    private readonly DispatcherQueue _dispatcher;
    private readonly Action _published;
    private readonly Dictionary<string, Geography.Country> _world;

    // The worker's own.
    private Surface? _surface;
    private MapRenderer? _renderer;
    private MapPicture.Sprites? _sprites;
    private Completed? _completed;
    private MapMotion.Input? _appliedInput;
    private MapView? _appliedView;
    // The latest input's highlight, and the one the latest picture drew.
    private MapHighlight _highlight = MapHighlight.None;
    private MapHighlight _drawnHighlight = MapHighlight.None;
    // Whether the map must be drawn again although its inputs stay the same.
    private bool _again;

    /// <param name="published">Runs on the UI thread after each published picture.</param>
    internal MapPainter(DispatcherQueue dispatcher, Dictionary<string, Geography.Country> world, Action published)
    {
        _dispatcher = dispatcher;
        _world = world;
        _published = published;
        Released = Task.Factory.StartNew(Run, CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    /// <summary>Completes when the latest request is on its picture and no work is left for the view's rest.</summary>
    internal Task Ready => Volatile.Read(ref _ready).Task;

    /// <summary>Completes when the worker has released its native resources.</summary>
    internal Task Released { get; }

    internal sealed record Surface(CanvasDevice Device, float Dpi);
    private sealed record Request(MapMotion.Input Input, MapView View, Surface Surface, CancellationToken Cancellation);

#if CAPTURE
    private readonly ConcurrentQueue<Action> _captures = new();
    private int _redrawCapture;

    // Raised on the UI thread.
    internal event Action<double>? FrameMeasured;
    internal event Action<string, double>? WorkMeasured;

    // Run on the worker.
    internal Action<CancellationToken>? DrawingStarted { get; set; }
    internal Action<MapView>? PicturePublished { get; set; }
    internal MapRenderer? Renderer => _renderer;

    internal Task CaptureBarrier()
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _captures.Enqueue(() => ready.TrySetResult());
        Signal();
        return ready.Task;
    }

    /// <summary>Draws the next request even when its picture would stay the same.</summary>
    internal void CaptureRedraw() => Interlocked.Exchange(ref _redrawCapture, 1);

    internal Task CaptureDraw(Surface surface, MapView view, Color background, Func<CanvasDrawingSession, bool> draw)
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _captures.Enqueue(() =>
        {
            try
            {
                _surface = surface;
                Draw(view, background, (map, _) => draw(map));
                ready.TrySetResult();
            }
            catch (Exception error)
            {
                ready.TrySetException(error);
            }
        });
        Signal();
        return ready.Task;
    }
#endif

    /// <summary>
    /// Replaces the request with the latest input, view and surface. Work for the previous one
    /// goes on unless its subject, detail, origin, meridian or surface no longer fits. Called on
    /// the UI thread and, during a followed drag, on the game loop.
    /// </summary>
    internal void Submit(MapMotion.Input input, MapView view, Surface surface)
    {
        lock (_gate)
        {
            var previous = _request;
            if (_cancellation is null || previous is null
                || previous.Input.Model.Subject != input.Model.Subject
                || previous.Input.Model.Cities != input.Model.Cities
                || previous.Input.Model.Origin != input.Model.Origin
                || previous.View.Meridian != view.Meridian || previous.Surface != surface)
            {
                Cancel();
                _cancellation = new();
            }
            Volatile.Write(ref _request, new(input, view, surface, _cancellation.Token));
            // Under the gate, so two threads cannot each replace a completed
            // task and leave a caller waiting on the one that is lost.
            if (_ready.Task.IsCompleted)
            {
                Volatile.Write(ref _ready, new(TaskCreationOptions.RunContinuationsAsynchronously));
            }
        }
        Signal();
    }

    internal bool HasRequest => Volatile.Read(ref _request) is not null;

    /// <summary>Drops the request and cancels its work.</summary>
    internal void Cancel()
    {
        lock (_gate)
        {
            if (_cancellation is { } cancellation)
                _ = Cancel(cancellation);
            _cancellation = null;
            Volatile.Write(ref _request, null);
        }
    }

    private static async Task Cancel(CancellationTokenSource cancellation)
    {
        await cancellation.CancelAsync();
        cancellation.Dispose();
    }

    internal bool HasPicture => Volatile.Read(ref _pending) is not null;

    /// <summary>
    /// The latest completed picture, or null when it was taken already. The caller owns one
    /// reference to its bitmaps and gives it back through <see cref="Return"/>.
    /// </summary>
    internal Completed? Take() => Interlocked.Exchange(ref _pending, null);

    /// <summary>Releases one reference; the last one makes the picture free to draw into again.</summary>
    internal void Return(MapPicture picture)
    {
        if (picture.Release())
            _free.Enqueue(picture);
    }

    /// <summary>Tells the worker that the game loop has stopped and returned its picture.</summary>
    internal void StopLoop() => _stopped.TrySetResult();

    /// <summary>
    /// Cancels the work without waiting for it. The worker releases its resources once
    /// <see cref="StopLoop"/> was called too. Called on the UI thread.
    /// </summary>
    public void Dispose()
    {
        _disposed = true;
        Cancel();
        _ = _shutdown.CancelAsync();
        _ready.TrySetCanceled();
    }

    private void Signal()
    {
        lock (_gate)
            if (_changed.CurrentCount == 0)
                _changed.Release();
    }

    private void Run()
    {
        Thread.CurrentThread.Name = "Peer map rendering";
        Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
        try
        {
            while (true)
            {
                _changed.Wait(_shutdown.Token);
                while (!_disposed)
                {
#if CAPTURE
                    while (_captures.TryDequeue(out var capture))
                        capture();
#endif
                    if (Volatile.Read(ref _request) is not { } request)
                        break;
                    TimeSpan? delay = null;
                    try
                    {
                        Render(request);
                        delay = _again || _renderer?.HasStaleStrokes == true ? TimeSpan.Zero : _renderer?.Delay;
                    }
                    catch (OperationCanceledException) when (request.Cancellation.IsCancellationRequested)
                    {
                        _again = true;
                    }
                    catch (Exception error) when (request.Surface.Device.IsDeviceLost(error.HResult))
                    {
                        request.Surface.Device.RaiseDeviceLost();
                    }
                    if (_changed.Wait(0))
                        continue;
                    if (delay is null)
                        break;
                    _changed.Wait(delay.Value, _shutdown.Token);
                }
            }
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested) { }
        catch (Exception error)
        {
            _ready.TrySetException(error);
            _dispatcher.TryEnqueue(() => throw new InvalidOperationException("Map rendering failed.", error));
        }
        finally
        {
            _renderer?.Dispose();
            _renderer = null;
            if (_completed is { } completed)
                Return(completed.Picture);
            _completed = null;
            _stopped.Task.GetAwaiter().GetResult();
            if (Take() is { } pending)
                Return(pending.Picture);
            while (_free.TryDequeue(out var picture))
                picture.Dispose();
            _sprites?.Release();
            _sprites = null;
            _changed.Dispose();
            _shutdown.Dispose();
        }
    }

    private void Render(Request request)
    {
        var input = request.Input;
        var view = request.View;
        var cancellation = request.Cancellation;
        cancellation.ThrowIfCancellationRequested();
        if (_surface is not { } surface || !ReferenceEquals(surface.Device, request.Surface.Device)
            || surface.Dpi != request.Surface.Dpi)
        {
            _renderer?.Dispose();
            _renderer = null;
            _appliedInput = null;
            _appliedView = null;
        }
        _surface = request.Surface;
        if (input.Model.Meridian != view.Meridian || MapViewport.FitScale(view.Size) <= 0)
            return;
#if CAPTURE
        var started = Stopwatch.GetTimestamp();
        List<(string Phase, double Ms)> measurements = [];
#endif
        var previous = _appliedInput;
        var previousView = _appliedView;
        var first = _renderer is null;
        var margin = Margin(view);
        var raster = view with
        {
            Size = new(view.Size.Width + 2 * margin.X, view.Size.Height + 2 * margin.Y),
            Transform = view.Transform * Matrix3x2.CreateTranslation(margin),
            FrameSize = view.Size,
        };
        var renderer = _renderer ??= new MapRenderer(request.Surface.Device, request.Surface.Dpi, () => _again = true,
            input.Model, MapViewport.From(raster), _world);
        var viewChanged = view != previousView;
        if (viewChanged)
        {
            renderer.UseView(MapViewport.From(raster));
            _appliedView = view;
        }
        var modelChanged = !ReferenceEquals(input.Model, previous?.Model);
        // A regroup can move a chosen or selected place to another destination.
        _highlight = modelChanged || !ReferenceEquals(input.Selection, previous?.Selection)
            || !ReferenceEquals(input.Chosen, previous?.Chosen)
                ? MapHighlight.Of(input, _highlight)
                : _highlight with { Pointed = input.Pointed, HighContrast = input.HighContrast };
        var highlight = _highlight;
        var prepare = first || modelChanged || view.Size != previousView?.Size
            || input.Animation != previous?.Animation || input.DotTotal != previous?.DotTotal
            || input.ArcLimit != previous?.ArcLimit || input.Animates != previous?.Animates
            || input.HighContrast != previous?.HighContrast;
        renderer.UseModel(input.Model);
        renderer.Animation = input.Animation;
        renderer.DotTotal = input.DotTotal;
        renderer.ArcLimit = input.ArcLimit;
        renderer.Animates = input.Animates;
        renderer.HighContrast = input.HighContrast;
#if CAPTURE
        renderer.WorkMeasured = (phase, ms) => measurements.Add((phase, ms));
#endif
        if (prepare)
            _appliedInput = null;
        // A new subject's land shows before its arcs are built. Its input
        // applies after the last phase, so a pass cancelled between phases
        // prepares and draws again.
        var phased = prepare && _completed?.Input?.Model.Subject != input.Model.Subject;
        var changed = !prepare ? renderer.Advance() : phased ? renderer.PrepareRoutes() : renderer.Prepare(cancellation);
        if (!phased)
            _appliedInput = input;
#if CAPTURE
        DrawingStarted?.Invoke(cancellation);
#endif
        cancellation.ThrowIfCancellationRequested();
        // The game loop moves the latest picture with the view, so a pan that picture still
        // covers draws no new one until the view rests.
        var postponed = viewChanged && _completed is { } latest && Covers(latest.View, view)
            && renderer.Postpone(latest.View.AxisScale);
        var draw = phased || _again || (viewChanged && !postponed) || changed || input.Palette != previous?.Palette
            || highlight != _drawnHighlight || input.Background != previous?.Background
            || input.HighContrast != previous?.HighContrast;
#if CAPTURE
        var redrawCapture = Interlocked.Exchange(ref _redrawCapture, 0) != 0;
        draw |= redrawCapture;
        // What made the pass draw, one letter per cause, so a capture shows which input keeps
        // the worker drawing: P phase, A again, V view (c when the latest picture covered it),
        // C activity, L palette, H highlight, B background, K contrast, R capture redraw.
        if (draw)
        {
            var covered = viewChanged && !postponed && _completed is { } shown && Covers(shown.View, view);
            measurements.Add(("draw " + string.Concat(phased ? "P" : "", _again ? "A" : "",
                viewChanged && !postponed ? covered ? "Vc" : "V" : "", changed ? "C" : "",
                input.Palette != previous?.Palette ? "L" : "", highlight != _drawnHighlight ? "H" : "",
                input.Background != previous?.Background ? "B" : "", input.HighContrast != previous?.HighContrast ? "K" : "",
                redrawCapture ? "R" : ""), 0));
        }
#endif
        if (draw)
        {
            _again = false;
            _drawnHighlight = highlight;
            if (phased)
                DrawPhases(renderer, raster, request);
            else
                Draw(raster, input.Background, (land, arcs) => renderer.Draw(land, arcs, input.Palette, highlight, cancellation), request);
        }
        else if (renderer.HasStaleStrokes)
            renderer.RebuildStrokes(cancellation);
        if (!draw && _completed is { } completed
            && (!ReferenceEquals(renderer.Scene, completed.Scene) || !ReferenceEquals(input.Model, completed.Input?.Model)))
        {
            var inspection = renderer.Inspect(input.Model, view);
            var markers = PrepareMarkers(input, view, inspection);
            completed.Picture.Retain();
            Publish(completed with
            {
                Input = input,
                Scene = renderer.Scene,
                Inspection = inspection,
                Markers = markers,
            }, cancellation);
        }
        cancellation.ThrowIfCancellationRequested();
        var ready = Volatile.Read(ref _ready);
        if (!_again && !renderer.HasStaleStrokes && !renderer.WaitsForRest && !ready.Task.IsCompleted)
            _dispatcher.TryEnqueue(() =>
            {
                if (!_disposed && Volatile.Read(ref _request) is { } current
                    && ReferenceEquals(input, current.Input) && view == current.View)
                    ready.TrySetResult();
            });
#if CAPTURE
        if (draw || prepare)
        {
            var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            _dispatcher.TryEnqueue(() =>
            {
                if (_disposed)
                    return;
                foreach (var (phase, ms) in measurements)
                    WorkMeasured?.Invoke(phase, ms);
                FrameMeasured?.Invoke(elapsed);
            });
        }
#endif
    }

    /// <summary>How much of the map a picture holds beyond each edge of its view, in DIPs.</summary>
    private static Vector2 Margin(MapView view) =>
        new Vector2((float)view.Size.Width, (float)view.Size.Height) / 8;

    /// <summary>
    /// Whether a picture drawn for <paramref name="drawn"/> shows all of <paramref name="view"/>
    /// at the same zoom, with half its margin to spare for the time a new picture takes.
    /// </summary>
    private static bool Covers(MapView drawn, MapView view)
    {
        if (drawn.Size != view.Size || drawn.Meridian != view.Meridian || drawn.AxisScale.Y != view.AxisScale.Y)
        {
            return false;
        }

        var size = new Vector2((float)view.Size.Width, (float)view.Size.Height);
        // The view's centre wraps at 180°, so its corners are placed in the turn
        // nearest the picture.
        var turn = new Vector2(MapViewport.Wrap(view.Center.X, drawn.Center.X) - view.Center.X, 0);
        var low = Vector2.Transform(view.ToMap(Vector2.Zero) + turn, drawn.Transform);
        var high = Vector2.Transform(view.ToMap(size) + turn, drawn.Transform);
        var spare = Margin(view) / 2;
        return low.X >= -spare.X
            && low.Y >= -spare.Y
            && high.X <= size.X + spare.X
            && high.Y <= size.Y + spare.Y;
    }

    /// <summary>
    /// Replaces a cached picture; transparent pixels replace the old content
    /// instead of accumulating over it.
    /// </summary>
    /// <param name="request">What the picture shows, or null for a capture's own drawing.</param>
    private void Draw(MapView view, Color background, Func<CanvasDrawingSession, CanvasDrawingSession, bool> draw, Request? request = null)
    {
        if (_disposed || _surface is not { Device: var device } surface)
            return;
        MapPicture? picture = null;
        try
        {
            picture = Lease(surface, view);
            bool drawn;
            using (var session = picture.Bitmap.CreateDrawingSession())
            using (var arcs = picture.Arcs.CreateDrawingSession())
            {
                // Targets retain their previous pixels until explicitly cleared.
                session.Clear(Microsoft.UI.Colors.Transparent);
                arcs.Clear(Microsoft.UI.Colors.Transparent);
                drawn = draw(session, arcs);
            }
            request?.Cancellation.ThrowIfCancellationRequested();
            if (drawn)
            {
                var inspection = request is null ? null : _renderer!.Inspect(request.Input.Model, request.View);
                var completed = new Completed
                {
                    Picture = picture,
                    View = request?.View ?? view,
                    RasterView = view,
                    Background = background,
                    Input = request?.Input,
                    Scene = request is null ? null : _renderer!.Scene,
                    Inspection = inspection,
                    Markers = request is null ? null : PrepareMarkers(request.Input, request.View, inspection!),
                    Surface = surface,
                };
                picture = null;
                Publish(completed, request?.Cancellation ?? _shutdown.Token);
            }
            else
                Return(picture);
        }
        catch (OperationCanceledException) when (request?.Cancellation.IsCancellationRequested == true)
        {
            if (picture is not null)
                Return(picture);
            throw;
        }
        catch (Exception error) when (device.IsDeviceLost(error.HResult))
        {
            if (picture is not null)
                Return(picture);
            device.RaiseDeviceLost();
        }
        catch
        {
            if (picture is not null)
                Return(picture);
            throw;
        }
    }

    /// <summary>
    /// Draws a new subject's first picture once and publishes it three times:
    /// its land, then its arcs with the places they connect, then every place.
    /// </summary>
    /// <remarks>
    /// The worker keeps its lease's reference until the last publication or a
    /// cancellation, and each publication takes a reference of its own. The
    /// game loop draws the arcs target only from the publication that completes it.
    /// </remarks>
    private void DrawPhases(MapRenderer renderer, MapView raster, Request request)
    {
        if (_disposed)
            return;
        var input = request.Input;
        var highlight = _highlight;
        var cancellation = request.Cancellation;
        if (!renderer.CanDraw)
        {
            renderer.PrepareArcs(cancellation);
            _appliedInput = input;
            return;
        }
        MapPicture? picture = null;
        try
        {
            picture = Lease(request.Surface, raster);
            using (var land = picture.Bitmap.CreateDrawingSession())
            {
                land.Clear(Microsoft.UI.Colors.Transparent);
                renderer.DrawLand(land, input.Palette, highlight, cancellation);
            }
            cancellation.ThrowIfCancellationRequested();
            var completed = new Completed
            {
                Picture = picture,
                View = request.View,
                RasterView = raster,
                Background = input.Background,
                Input = input,
                Inspection = renderer.Inspect(input.Model, new List<Destination>(), request.View),
                Surface = request.Surface,
                ArcsDrawn = false,
            };
            picture.Retain();
            Publish(completed, cancellation);

            renderer.PrepareArcs(cancellation);
            using (var arcs = picture.Arcs.CreateDrawingSession())
            {
                arcs.Clear(Microsoft.UI.Colors.Transparent);
                renderer.DrawArcs(arcs, input.Palette, highlight, cancellation);
            }
            cancellation.ThrowIfCancellationRequested();
            var connected = renderer.Inspect(input.Model,
                input.Model.Destinations.Where(destination => destination.Totals.Connections > 0).ToList(), request.View);
            completed = completed with
            {
                Scene = renderer.Scene,
                Inspection = connected,
                Markers = PrepareMarkers(input, request.View, connected),
                ArcsDrawn = true,
            };
            picture.Retain();
            Publish(completed, cancellation);

            var every = renderer.Inspect(input.Model, request.View);
            completed = completed with { Inspection = every, Markers = PrepareMarkers(input, request.View, every) };
            picture.Retain();
            Publish(completed, cancellation);
            _appliedInput = input;
        }
        catch (Exception error) when (request.Surface.Device.IsDeviceLost(error.HResult))
        {
            request.Surface.Device.RaiseDeviceLost();
        }
        finally
        {
            if (picture is not null)
                Return(picture);
        }
    }

    // One the game loop has finished with, or a new one.
    private MapPicture Lease(Surface surface, MapView view)
    {
        while (_free.TryDequeue(out var picture))
        {
            if (ReferenceEquals(picture.Device, surface.Device) && picture.Dpi == surface.Dpi && picture.Size == view.Size)
            {
                picture.Retain();
                return picture;
            }
            picture.Dispose();
        }
        return new(SpritesFor(surface), view);
    }

    private MapPicture.Sprites SpritesFor(Surface surface)
    {
        if (_sprites is null || !ReferenceEquals(_sprites.Device, surface.Device) || _sprites.Dpi != surface.Dpi)
        {
            _sprites?.Release();
            // A failed creation leaves no released set for a later call to
            // release again.
            _sprites = null;
            _sprites = new MapPicture.Sprites(surface.Device, surface.Dpi);
        }
        return _sprites;
    }

    private void Publish(Completed completed, CancellationToken cancellation)
    {
        try
        {
            lock (_gate)
            {
                cancellation.ThrowIfCancellationRequested();
                if (_disposed)
                {
                    Return(completed.Picture);
                    return;
                }
                completed.Picture.Retain();
                if (_completed is { } previous)
                    Return(previous.Picture);
                _completed = completed;
                if (Interlocked.Exchange(ref _pending, completed) is { } skipped)
                    Return(skipped.Picture);
            }
        }
        catch
        {
            Return(completed.Picture);
            throw;
        }
#if CAPTURE
        PicturePublished?.Invoke(completed.View);
#endif
        _dispatcher.TryEnqueue(() => _published());
    }

    private Markers PrepareMarkers(MapMotion.Input input, MapView view, MapRenderer.Inspection inspection)
    {
        var previous = _completed;
        if (previous?.Markers is { } retained && previous.Input is { } earlier
            && ReferenceEquals(inspection.Destinations, previous.Inspection?.Destinations)
            && view.Meridian == previous.View.Meridian && input.Palette == earlier.Palette
            && input.HighContrast == earlier.HighContrast && inspection.Highlight == previous.Inspection?.Highlight
            && inspection.Origin == previous.Inspection?.Origin)
            return retained;

        var ink = input.Palette.Ink;
        var highlight = inspection.Highlight;
        Vector2? origin = inspection.Origin is { } location ? view.Coordinates(location) : null;
        var locations = inspection.Destinations.Select(destination =>
        {
            var colour = input.HighContrast ? ink : highlight.Colour(ink, destination.Key);
            return new Marker(view.Coordinates(destination.Point),
                new Vector4(colour.R, colour.G, colour.B, colour.A) / 255,
                highlight.IsMarked(destination) || destination.Key == highlight.Pointed ? 1.5f : 1);
        });
        if (previous?.Markers is { } cached && cached.Origin == origin && cached.Ink == ink
            && cached.HighContrast == input.HighContrast && locations.SequenceEqual(cached.Locations))
            return cached;
        return new Markers
        {
            Origin = origin,
            Ink = ink,
            HighContrast = input.HighContrast,
            Locations = locations.ToArray(),
        };
    }

    /// <summary>A drawn picture and everything the game loop shows with it. It never changes once published.</summary>
    internal sealed record Completed
    {
        internal required MapPicture Picture { get; init; }
        internal CanvasRenderTarget Bitmap => Picture.Bitmap;
        internal CanvasRenderTarget Arcs => Picture.Arcs;
        internal CanvasDevice Device => Picture.Device;
        internal required MapView View { get; init; }
        internal required MapView RasterView { get; init; }
        internal Color Background { get; init; }
        internal MapMotion.Input? Input { get; init; }
        internal MapMotion.Scene? Scene { get; init; }
        internal MapRenderer.Inspection? Inspection { get; init; }
        internal Markers? Markers { get; init; }
        internal required Surface Surface { get; init; }

        /// <summary>Whether <see cref="Arcs"/> holds this picture's arcs, which a subject's land-only first publication lacks.</summary>
        internal bool ArcsDrawn { get; init; } = true;
    }

    /// <summary>The location lights and the origin, in map coordinates.</summary>
    internal sealed record Markers
    {
        internal Vector2? Origin { get; init; }
        internal Color Ink { get; init; }
        internal bool HighContrast { get; init; }
        internal required Marker[] Locations { get; init; }
    }

    internal readonly record struct Marker(Vector2 Point, Vector4 Tint, float Scale);
}
