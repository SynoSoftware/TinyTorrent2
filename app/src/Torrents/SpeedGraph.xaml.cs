using System.Globalization;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Syno.TinyTorrent.Controls;
using Syno.TinyTorrent.Shared;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;

namespace Syno.TinyTorrent.Torrents;

// Draws the Speed view as docs/contracts/ui/torrents.md defines it: averages, not samples.
public sealed partial class SpeedGraph : UserControl
{
    public static readonly DependencyProperty SamplesProperty = DependencyProperty.Register(
        nameof(Samples),
        typeof(IReadOnlyList<SpeedSample>),
        typeof(SpeedGraph),
        new PropertyMetadata(null, (graph, _) => ((SpeedGraph)graph).OnSamples())
    );

    // The view's length, in seconds, stays between five minutes and the day
    // that the engine keeps.
    private const double Shortest = 300;
    private const double Longest = 86400;

    // Averaging widths, in seconds, on round clock steps. A view averages in
    // the narrowest width that gives it at most 60 averages, so the curve
    // keeps its shape while a zoom stays between two steps.
    private static readonly long[] Widths =
    [
        5,
        10,
        15,
        20,
        30,
        60,
        120,
        180,
        300,
        360,
        600,
        900,
        1200,
        1440,
    ];

    private static readonly InputSystemCursor PanCursor = InputSystemCursor.Create(
        InputSystemCursorShape.SizeAll
    );

    // The engine's sampleGap: seconds between observations beyond which a
    // sample's data is missing, so the line breaks there.
    private const long Gap = 2;

    // A larger growth of the scale is not eased, because the ease also stretches
    // the lines' strokes, which would then fill the plot with colour.
    private const double MaxGrowth = 4;

    // Past this translation the belt starts again from zero, so the path
    // coordinates, which are floats, keep their precision.
    private const double Reach = 100_000;

    private Strings? _text;
    private double _interval = 1;
    private bool _current;
    private double _length = 300;

    // Where a past view ends; null while the view follows the newest sample.
    private double? _end;

    // While the live view slides: where the belt was at zero translation, and
    // when an update last moved it.
    private Origin? _origin;
    private double _moved;
    private double _top;
    private readonly Vector3KeyFrameAnimation _slide;
    private readonly Vector3KeyFrameAnimation _settle;

    // Keeps a marker dot on its curve while the traces ease to a new scale.
    // The dots cannot lie in the traces, whose scale would stretch them.
    private readonly ExpressionAnimation _ride;

    // A drag's belt follows WinUI's pointer position on the compositor. The
    // grip holds the drag's offset and bounds in belt pixels; the expression
    // reads it live, so a redraw only writes new values into it.
    private readonly CompositionPropertySet _pointerPosition;
    private readonly CompositionPropertySet _grip;
    private readonly ExpressionAnimation _follow;
    private double? _marker;

    // Where the pointer rests on the plot, so new data keeps the marker under it.
    private double? _pointer;
    private Drag? _drag;
    private string _value = string.Empty;
    private string _announced = string.Empty;

    // Every average drawn, in time order, including those beyond the edges.
    private Average[] _averages = [];
    private Extent? _extent;

    // The geometries live as long as the control, and each draw rewrites them,
    // so a draw creates no WinUI objects while the number of runs and ticks
    // stays the same. _traces holds one entry per figure of the three paths.
    private readonly PathGeometry _area = new();
    private readonly PathGeometry _downloadPath = new();
    private readonly PathGeometry _uploadPath = new();
    private readonly List<Trace> _traces = [];
    private readonly GeometryGroup _tickLines = new();
    private readonly List<Tick> _ticks = [];

    public SpeedGraph()
    {
        InitializeComponent();
        DownloadArea.Data = _area;
        DownloadLine.Data = _downloadPath;
        UploadLine.Data = _uploadPath;
        Ticks.Data = _tickLines;
        FiveMinutes.Tag = 300L;
        Hour.Tag = 3600L;
        SixHours.Tag = 21600L;
        Day.Tag = 86400L;
        TickRow.SizeChanged += Motion.Clip;
        var compositor = CompositionTarget.GetCompositorForCurrentThread();
        // With no key frame at 0, each start continues from where the belt is.
        _slide = compositor.CreateVector3KeyFrameAnimation();
        _slide.Target = nameof(UIElement.Translation);
        _slide.InsertExpressionKeyFrame(
            1,
            "Vector3(shift, 0, 0)",
            compositor.CreateLinearEasingFunction()
        );
        _settle = compositor.CreateVector3KeyFrameAnimation();
        _settle.Target = nameof(UIElement.Scale);
        _settle.Duration = TimeSpan.FromMilliseconds(300);
        _settle.InsertExpressionKeyFrame(0, "Vector3(1, ratio, 1)");
        _settle.InsertKeyFrame(
            1,
            Vector3.One,
            compositor.CreateCubicBezierEasingFunction(new(0.215f, 0.61f), new(0.355f, 1))
        );
        _ride = compositor.CreateExpressionAnimation(
            "Vector3(0, height * (1 - traces.Scale.Y), 0)"
        );
        _ride.Target = nameof(UIElement.Translation);
        _ride.SetExpressionReferenceParameter("traces", Traces);
        // WinUI feeds this property set from a compositor pointer source
        // (PointerSourceWrapper.cpp), not from the UI thread's input events.
        _pointerPosition = ElementCompositionPreview.GetPointerPositionPropertySet(Plot);
        _grip = compositor.CreatePropertySet();
        _grip.InsertScalar("Base", 0);
        _grip.InsertScalar("Low", 0);
        _grip.InsertScalar("High", 0);
        _follow = compositor.CreateExpressionAnimation(
            "Vector3(Clamp(grip.Base + pointer.Position.X, grip.Low, grip.High), 0, 0)"
        );
        _follow.Target = nameof(UIElement.Translation);
        _follow.SetReferenceParameter("grip", _grip);
        _follow.SetReferenceParameter("pointer", _pointerPosition);
    }

    // Null until the history is read, so the plot stays blank instead of
    // reporting no history.
    public IReadOnlyList<SpeedSample>? Samples
    {
        get => (IReadOnlyList<SpeedSample>?)GetValue(SamplesProperty);
        set => SetValue(SamplesProperty, value);
    }

    /// <summary>
    /// The seconds between two reads of the history, which set how far the
    /// live view stays behind the clock and how far each update slides it.
    /// </summary>
    internal double Interval
    {
        get => _interval;
        set
        {
            if (value == _interval)
            {
                return;
            }
            _interval = value;
            Stand();
            Update();
        }
    }

    /// <summary>
    /// Whether the newest sample is the present one. Without the engine the
    /// live view stands at that sample, and the legend names its time.
    /// </summary>
    internal bool IsCurrent
    {
        get => _current;
        set
        {
            if (value == _current)
            {
                return;
            }
            _current = value;
            Stand();
            Update();
        }
    }

    // The live view ends this many seconds before the clock, so the newest
    // average, which arrives with the next read, enters from beyond the right
    // edge instead of leaving an empty strip there. The extra second is the
    // most time that passes between the engine's last sample and the read.
    private double Lag => Interval + 1;

    // Each update slides the belt this many seconds ahead. A late read finds
    // it still moving, and a hidden graph, which gets no samples, stops it.
    private double Ahead => Interval + 2;

    private long Newest =>
        Samples is null || Samples.Count == 0
            ? DateTimeOffset.Now.ToUnixTimeSeconds()
            : Samples[^1].Time;
    private long Oldest => Samples is null || Samples.Count == 0 ? Newest : Samples[0].Start;
    private static double Clock => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

    // The live view follows the clock and slides; without Windows animations
    // it ends at the newest sample and moves once per update.
    private bool Slides => IsCurrent && Samples is { Count: > 0 } && Motion.IsEnabled;
    private double Present => Slides ? Clock - Lag : Newest;
    private double End => _end ?? Present;
    private double Start => End - _length;

    internal void RefreshText(Strings text)
    {
        _text = text;
        AutomationProperties.SetName(this, text.Get("speed", "chart"));
        Title.Text = text.Get("speed", "history");
        Live.Content = text.Get("speed", "now");
        AutomationProperties.SetName(Ranges, text.Get("speed", "range"));
        FiveMinutes.Text = text.Get("speed", "five_minutes");
        Hour.Text = text.Get("speed", "hour");
        SixHours.Text = text.Get("speed", "six_hours");
        Day.Text = text.Get("speed", "day");
        foreach (var item in Ranges.Items)
        {
            AutomationProperties.SetName(item, item.Text);
        }
        DownloadLabel.Text = text.Get("speed", "download");
        UploadLabel.Text = text.Get("speed", "upload");
        NoHistory.Text = text.Get("speed", "empty");
        Update();
    }

    // A view stays inside the retained history, and a view that ends within one
    // average of the live view's end is live again, so a click's jitter or a
    // zoom near the right edge does not stop it. When updates stop, the clock
    // passes the newest sample, which then decides.
    // Returns whether the view changed; only then does it redraw.
    private bool SetView(double length, double end)
    {
        length = Math.Clamp(length, Shortest, Longest);
        var clamped = Math.Max(end, Oldest + length);
        double? past =
            clamped < Math.Min(Present, Newest) - AverageWidth(length) ? clamped : null;
        if (length == _length && past == _end)
        {
            return false;
        }
        _length = length;
        _end = past;
        Update();
        return true;
    }

    // Keeps the anchor time at the same place on the plot.
    private void Zoom(double factor, double anchor)
    {
        EndDrag(false);
        var length = Math.Clamp(_length / factor, Shortest, Longest);
        SetView(length, anchor + (End - anchor) / _length * length);
    }

    private void Pan(double seconds)
    {
        EndDrag(false);
        SetView(_length, End + seconds);
    }

    // The clip leaves room above and below for the marker's dots, whose centre
    // can lie on the plot's edge.
    private void OnSize(object sender, SizeChangedEventArgs args)
    {
        var room = DownloadDot.Height / 2;
        Plot.Clip = new RectangleGeometry
        {
            Rect = new Rect(0, -room, args.NewSize.Width, args.NewSize.Height + 2 * room),
        };
        Update();
    }

    private void OnSamples()
    {
        if (Samples is null)
        {
            EndDrag(false);
            _end = null;
            _marker = null;
        }
        // An engine restart or the passing day can take a past view's samples.
        // A drag keeps the bounds it started with until it ends.
        if (_end is { } end && _drag is not { IsActive: true })
        {
            SetView(_length, end);
        }
        if (_pointer is { } x)
        {
            _marker = TimeAt(x);
        }
        Update();
    }

    private void Update()
    {
        if (_text is not { } text)
        {
            return;
        }
        // Zooming in and out again leaves a rounding error on the length.
        Ranges.SelectedItem = _end is null
            ? Ranges.Items.FirstOrDefault(item => Math.Abs((long)item.Tag - _length) < 0.5)
            : null;
        Live.Visibility = _end is null ? Visibility.Collapsed : Visibility.Visible;
        var start = Start;
        var end = start + _length;
        // A whole average is drawn beyond each edge, and in the live view every
        // newer sample too, so the curve's ends never change height as the
        // view moves; the clip hides them. A drag draws one whole view beyond
        // each edge for the compositor to bring in.
        var reach = _drag is { IsActive: true } ? _length : 0;
        var width = AverageWidth(_length);
        var last = _end is null ? Math.Max(end, Newest) : end + reach;
        var runs = Bucket(
            Samples ?? [],
            (long)Math.Floor((start - reach) / width) * width - width,
            (long)Math.Ceiling(last) + width,
            width
        );
        _averages = runs.SelectMany(run => run).ToArray();
        var visible = Visible();
        // The scale covers everything drawn, so the curve near an edge, and
        // what the slide or a drag brings in, never rises above the top.
        var top = Ceiling(Peak(_averages, Highest));
        Maximum.Text = visible.IsEmpty ? string.Empty : Rate(text, top);
        NoHistory.Visibility =
            Samples is not null && visible.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        var size = new Size(Plot.ActualWidth, Plot.ActualHeight);
        var shown = size.Width > 0 && size.Height > 0;
        var origin = shown ? Place(start, size) : start;
        _extent = new Extent(size.Width, size.Height, origin, _length, top);
        if (shown)
        {
            Traces.CenterPoint = new Vector3(0, (float)size.Height, 0);
            Settle(top);
            Draw(runs, _extent);
            DrawTicks(_extent, start - reach, end + reach);
        }
        UpdateMarker();
    }

    // Returns the time at the belt's left edge, from which this update draws.
    // While the live view slides, a Composition animation moves the belt left
    // at the speed of the clock on the compositor's thread, so the motion stays
    // even while the UI thread is busy. Each update extends that animation and
    // draws in the same coordinates, so what is already drawn never jumps.
    private double Place(double start, Size size)
    {
        if (_drag is { IsActive: true } drag)
        {
            Stand();
            Grip(drag, start, size.Width);
            return start;
        }
        if (_end is not null || !Slides)
        {
            Stand();
            return start;
        }
        var clock = Clock;
        if (
            _origin is not { } origin
            || origin.Length != _length
            || origin.Width != size.Width
            || clock < _moved
            || clock - _moved > Ahead
            || (clock - origin.Clock) * size.Width / _length > Reach
        )
        {
            Stand();
            origin = new Origin(clock, start, _length, size.Width);
            _origin = origin;
        }
        _moved = clock;
        _slide.Duration = TimeSpan.FromSeconds(Ahead);
        _slide.SetScalarParameter(
            "shift",
            (float)(-(clock + Ahead - origin.Clock) * size.Width / _length)
        );
        Belt.StartAnimation(_slide);
        TickLabels.StartAnimation(_slide);
        return origin.Start;
    }

    // A new scale draws the curve at its new height at once, so the traces
    // start scaled back to the old height and ease to the new one.
    private void Settle(double top)
    {
        var ratio = _top > 0 ? top / _top : 1;
        if (ratio > MaxGrowth)
        {
            // Setting the scale also stops an ease that still runs.
            Traces.Scale = Vector3.One;
        }
        else if (ratio != 1 && Motion.IsEnabled)
        {
            _settle.SetScalarParameter("ratio", (float)ratio);
            Traces.StartAnimation(_settle);
        }
        _top = top;
    }

    private void Stand()
    {
        if (_origin is null)
        {
            return;
        }
        _origin = null;
        Belt.StopAnimation(_slide);
        TickLabels.StopAnimation(_slide);
        Belt.Translation = Vector3.Zero;
        TickLabels.Translation = Vector3.Zero;
    }

    // The belt was drawn with the view's start at its left edge. Moving the
    // pointer by one pixel moves the view by one pixel, so the belt's
    // translation is the pointer's position plus a fixed base, held within
    // the history that the drag may reach.
    private void Grip(Drag drag, double start, double width)
    {
        var scale = width / _length;
        drag.Drawn = start;
        drag.Base = (start + _length - drag.End) * scale - drag.Press.X;
        drag.Low = (start + _length - drag.Latest) * scale;
        drag.High = (start + _length - drag.Earliest) * scale;
        _grip.InsertScalar("Base", (float)drag.Base);
        _grip.InsertScalar("Low", (float)drag.Low);
        _grip.InsertScalar("High", (float)drag.High);
        Track(drag);
    }

    // The compositor's pointer position covers a mouse or pen over the plot.
    // Elsewhere, and for touch, the UI thread's pointer events move the belt.
    private void Track(Drag drag)
    {
        var pointer = drag.Pointer;
        var over =
            drag.Device != PointerDeviceType.Touch
            && pointer.X >= 0
            && pointer.Y >= 0
            && pointer.X <= Plot.ActualWidth
            && pointer.Y <= Plot.ActualHeight;
        if (over)
        {
            if (!drag.IsFollowed)
            {
                Belt.StartAnimation(_follow);
                TickLabels.StartAnimation(_follow);
                drag.IsFollowed = true;
            }
            return;
        }
        if (drag.IsFollowed)
        {
            Belt.StopAnimation(_follow);
            TickLabels.StopAnimation(_follow);
            drag.IsFollowed = false;
        }
        var shift = new Vector3(
            (float)Math.Clamp(drag.Base + pointer.X, drag.Low, drag.High),
            0,
            0
        );
        Belt.Translation = shift;
        TickLabels.Translation = shift;
    }

    // The view's end for a drag whose pointer is at x: the time grabbed stays
    // under the pointer, within the history the drag started with.
    private double DragEnd(Drag drag, double x) =>
        Math.Clamp(
            drag.End + (drag.Press.X - x) / Plot.ActualWidth * _length,
            drag.Earliest,
            drag.Latest
        );

    private void UpdateMarker()
    {
        if (_text is not { } text || _extent is null)
            return;
        // Averages shorter than a minute need seconds to tell them apart.
        var format = _length < 3600 ? "T" : "t";
        var visible = Visible();
        var markable = Markable();
        var marked = _marker is { } time && Nearest(markable, time) is >= 0 and var index
            ? markable[index]
            : null;
        var shown = marked ?? (visible.IsEmpty ? null : visible[^1]);
        double? downloadPeak = visible.IsEmpty ? null : Peak(visible, Download);
        double? uploadPeak = visible.IsEmpty ? null : Peak(visible, Upload);
        // The legend names the time of any value that is not the present one.
        var at =
            shown is not null && (marked is not null || _end is not null || !IsCurrent)
                ? text.Format("speed", "at", Time(shown.Time, format))
                : null;
        DownloadValue.Text = Rate(text, shown?.Download);
        UploadValue.Text = Rate(text, shown?.Upload);
        DownloadDetail.Text = at ?? text.Format("speed", "peak", Rate(text, downloadPeak));
        UploadDetail.Text = at ?? text.Format("speed", "peak", Rate(text, uploadPeak));
        _value = marked is null
            ? string.Empty
            : text.Format(
                "speed",
                "point",
                Time(marked.Time, format),
                Rate(text, marked.Download),
                Rate(text, marked.Upload)
            );
        if (_extent.Width > 0 && _extent.Height > 0)
            DrawMarker(_extent, marked);
    }

    private static string Rate(Strings text, double? value) =>
        value is { } rate ? text.Rate(rate) : Strings.NoValue;

    private static string Time(double time, string format) =>
        DateTimeOffset
            .FromUnixTimeSeconds((long)Math.Round(time))
            .ToLocalTime()
            .ToString(format, CultureInfo.CurrentCulture);

    // The averages from the view's start to its end; the live view also keeps
    // the newest ones beyond its right edge, which hold the present value.
    private ReadOnlySpan<Average> Visible() => Between(Start, _end ?? double.PositiveInfinity);

    // The averages that lie on the plot, so the marker is never clipped.
    private ReadOnlySpan<Average> Markable() => Between(Start, End);

    private ReadOnlySpan<Average> Between(double start, double end)
    {
        var first = 0;
        while (first < _averages.Length && _averages[first].Time < start)
        {
            first++;
        }
        var last = first;
        while (last < _averages.Length && _averages[last].Time <= end)
        {
            last++;
        }
        return _averages.AsSpan(first, last - first);
    }

    // The index of the average nearest the time, or -1 when there is none.
    private static int Nearest(ReadOnlySpan<Average> averages, double time)
    {
        var nearest = -1;
        for (var index = 0; index < averages.Length; index++)
        {
            if (
                nearest < 0
                || Math.Abs(averages[index].Time - time) < Math.Abs(averages[nearest].Time - time)
            )
            {
                nearest = index;
            }
        }
        return nearest;
    }

    private static double Peak(ReadOnlySpan<Average> averages, Func<Average, double> rate)
    {
        var peak = 0.0;
        foreach (var average in averages)
        {
            peak = Math.Max(peak, rate(average));
        }
        return peak;
    }

    private static double Download(Average average) => average.Download;

    private static double Upload(Average average) => average.Upload;

    private static double Highest(Average average) => Math.Max(average.Download, average.Upload);

    private static long AverageWidth(double length)
    {
        foreach (var width in Widths)
        {
            if (width * 60 >= length)
            {
                return width;
            }
        }
        return Widths[^1];
    }

    // Splits the samples at unknown time, then averages each run in buckets
    // aligned to clock time, so a new sample changes only the newest bucket.
    private static List<List<Average>> Bucket(
        IReadOnlyList<SpeedSample> samples,
        long start,
        long end,
        long width
    )
    {
        var runs = new List<List<Average>>();
        double weight = 0,
            time = 0,
            download = 0,
            upload = 0;
        long firstTime = 0, lastTime = 0;
        long bucket = -1;
        SpeedSample? previous = null;
        foreach (var sample in samples)
        {
            if (sample.Time < start || sample.Start > end)
            {
                continue;
            }
            if (previous is null || sample.Start - previous.Time > Gap)
            {
                Close();
                runs.Add([]);
            }
            var first = Math.Max(start, sample.Start);
            var limit = Math.Min(end, sample.Time) + 1;
            while (first < limit)
            {
                var index = first / width;
                if (index != bucket)
                    Close();
                bucket = index;
                var next = Math.Min(limit, (index + 1) * width);
                var represented = sample.Weight * (next - first) / (sample.Time - sample.Start + 1);
                if (weight == 0)
                    firstTime = first;
                lastTime = next - 1;
                weight += represented;
                time += (first + next - 1) / 2.0 * represented;
                download += sample.DownloadRate * represented;
                upload += sample.UploadRate * represented;
                first = next;
            }
            previous = sample;
        }
        Close();
        return runs;

        void Close()
        {
            if (weight == 0)
            {
                return;
            }
            runs[^1].Add(new Average(time / weight, download / weight, upload / weight)
            {
                Start = firstTime,
                End = lastTime,
            });
            weight = time = download = upload = 0;
        }
    }

    // Rounds the peak up to a step times a power of ten in the unit that
    // Strings.Bytes shows, so the line fills at least two thirds of the height.
    // A step of 1,000 becomes 1,024, which Bytes shows as 1 of the next unit.
    // The scale never goes below 1 KiB/s, so a few bytes of idle traffic stay
    // a flat line instead of filling the height.
    private static double Ceiling(double peak)
    {
        var unit = 1024.0;
        while (peak >= unit * 1024)
        {
            unit *= 1024;
        }
        var value = Math.Max(peak / unit, 1);
        var power = Math.Pow(10, Math.Floor(Math.Log10(value)));
        ReadOnlySpan<double> steps = [1, 1.5, 2, 3, 4, 5, 6, 8, 10];
        foreach (var step in steps)
        {
            var top = step * power;
            if (top >= value)
            {
                return (top < 1000 ? top : 1024) * unit;
            }
        }
        return 1024 * unit;
    }

    private void Draw(List<List<Average>> runs, Extent extent)
    {
        for (var index = 0; index < runs.Count; index++)
        {
            var run = runs[index];
            var downloads = Points(run, extent, average => average.Download);
            var uploads = Points(run, extent, average => average.Upload);
            if (index == _traces.Count)
            {
                var added = new Trace();
                _traces.Add(added);
                _area.Figures.Add(added.Area);
                _downloadPath.Figures.Add(added.Download);
                _uploadPath.Figures.Add(added.Upload);
            }
            var trace = _traces[index];
            trace.Area.StartPoint = new Point(downloads[0].X, extent.Height);
            trace.AreaStart.Point = downloads[0];
            Curve(trace.AreaCurve, downloads);
            trace.AreaEnd.Point = new Point(downloads[^1].X, extent.Height);
            trace.Download.StartPoint = downloads[0];
            Curve(trace.DownloadCurve, downloads);
            trace.Upload.StartPoint = uploads[0];
            Curve(trace.UploadCurve, uploads);
        }
        while (_traces.Count > runs.Count)
        {
            var last = _traces.Count - 1;
            _area.Figures.RemoveAt(last);
            _downloadPath.Figures.RemoveAt(last);
            _uploadPath.Figures.RemoveAt(last);
            _traces.RemoveAt(last);
        }
    }

    private static Point[] Points(List<Average> run, Extent extent, Func<Average, double> rate)
    {
        var points = run.Select(average => extent.At(average.Time, rate(average))).ToList();
        // Bucket centres describe the trend; run ends retain the observed
        // coverage so a brief sampling gap does not become half a bucket wide.
        if (run[0].Start < run[0].Time)
            points.Insert(0, extent.At(run[0].Start, rate(run[0])));
        if (run[^1].End > run[^1].Time)
            points.Add(extent.At(run[^1].End, rate(run[^1])));
        return Widen(points.ToArray());
    }

    // A lone average needs a visible stroke, but a bucket-wide stroke would
    // paint across unknown time.
    private static Point[] Widen(Point[] points)
    {
        if (points.Length > 1)
        {
            return points;
        }
        var point = points[0];
        return [new(point.X - 1, point.Y), new(point.X + 1, point.Y)];
    }

    // Marks round local clock times, at most about six per view. A label that
    // would touch the previous one is left out; its line stays. Ticks reach one
    // interval before the drawn stretch and as far after it as the belt slides
    // before the next update, so a label slides in and out at the edges. While
    // the view stands still, every label is whole and inside the chart, because
    // a cut one can read as another time.
    private void DrawTicks(Extent extent, double start, double end)
    {
        var still = _origin is null && _drag is not { IsActive: true };
        ReadOnlySpan<long> intervals = [60, 300, 600, 1800, 3600, 10800, 21600];
        var interval = intervals[^1];
        foreach (var candidate in intervals)
        {
            if (candidate * 6 >= extent.Length)
            {
                interval = candidate;
                break;
            }
        }
        var count = 0;
        var from = (long)Math.Floor(start) - interval;
        var offset = (long)
            TimeZoneInfo
                .Local.GetUtcOffset(DateTimeOffset.FromUnixTimeSeconds(from))
                .TotalSeconds;
        var first = (from + offset + interval - 1) / interval * interval - offset;
        var right = double.NegativeInfinity;
        for (var time = first; time <= end + Ahead; time += interval)
        {
            var x = extent.At(time, 0).X;
            if (count == _ticks.Count)
            {
                var added = new Tick((Style)Resources["SpeedGraphTickStyle"]);
                _ticks.Add(added);
                _tickLines.Children.Add(added.Line);
                TickLabels.Children.Add(added.Label);
            }
            var tick = _ticks[count++];
            tick.Line.StartPoint = new Point(x, 0);
            tick.Line.EndPoint = new Point(x, extent.Height);
            var label = tick.Label;
            label.Text = Time(time, "t");
            label.Visibility = Visibility.Visible;
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            // The labels' canvas has no height of its own to give the row.
            TickRow.Height = label.DesiredSize.Height;
            var width = label.DesiredSize.Width;
            var left = x - width / 2;
            if (still)
            {
                left = Math.Clamp(left, 0, Math.Max(0, extent.Width - width));
            }
            if (left < right + 8 || (still && (x < 0 || x > extent.Width)))
            {
                label.Visibility = Visibility.Collapsed;
                continue;
            }
            Canvas.SetLeft(label, left);
            right = left + width;
        }
        while (_ticks.Count > count)
        {
            var last = _ticks.Count - 1;
            _tickLines.Children.RemoveAt(last);
            TickLabels.Children.RemoveAt(last);
            _ticks.RemoveAt(last);
        }
    }

    private void DrawMarker(Extent extent, Average? marked)
    {
        if (marked is null)
        {
            Marker.Visibility = Visibility.Collapsed;
            return;
        }
        var download = extent.At(marked.Time, marked.Download);
        var upload = extent.At(marked.Time, marked.Upload);
        MarkerLine.X1 = download.X;
        MarkerLine.X2 = download.X;
        MarkerLine.Y2 = extent.Height;
        Canvas.SetLeft(DownloadDot, download.X - DownloadDot.Width / 2);
        Canvas.SetTop(DownloadDot, download.Y - DownloadDot.Height / 2);
        Canvas.SetLeft(UploadDot, upload.X - UploadDot.Width / 2);
        Canvas.SetTop(UploadDot, upload.Y - UploadDot.Height / 2);
        Ride(DownloadDot, extent.Height - download.Y);
        Ride(UploadDot, extent.Height - upload.Y);
        Marker.Visibility = Visibility.Visible;
    }

    private void Ride(UIElement dot, double height)
    {
        _ride.SetScalarParameter("height", (float)height);
        dot.StartAnimation(_ride);
    }

    // Writes a monotone cubic curve into the segment: each section stays between
    // its two averages, so the curve shows no peak or dip that the averages do
    // not have. The segment's points change in place and keep their count when
    // the number of averages stays the same.
    private static void Curve(PolyBezierSegment segment, Point[] points)
    {
        var slopes = Slopes(points);
        var target = segment.Points;
        for (var index = 0; index < points.Length - 1; index++)
        {
            var third = (points[index + 1].X - points[index].X) / 3;
            Put(
                target,
                index * 3,
                new Point(points[index].X + third, points[index].Y + slopes[index] * third)
            );
            Put(
                target,
                index * 3 + 1,
                new Point(
                    points[index + 1].X - third,
                    points[index + 1].Y - slopes[index + 1] * third
                )
            );
            Put(target, index * 3 + 2, points[index + 1]);
        }
        var length = (points.Length - 1) * 3;
        while (target.Count > length)
        {
            target.RemoveAt(target.Count - 1);
        }
    }

    private static void Put(PointCollection target, int index, Point point)
    {
        if (index < target.Count)
        {
            target[index] = point;
        }
        else
        {
            target.Add(point);
        }
    }

    // Fritsch-Butland tangents: zero where the line turns, and otherwise a
    // weighted harmonic mean of the neighbouring slopes.
    private static double[] Slopes(Point[] points)
    {
        var slopes = new double[points.Length];
        if (points.Length < 2)
        {
            return slopes;
        }
        var secants = new double[points.Length - 1];
        for (var index = 0; index < secants.Length; index++)
        {
            secants[index] =
                (points[index + 1].Y - points[index].Y) / (points[index + 1].X - points[index].X);
        }
        slopes[0] = secants[0];
        slopes[^1] = secants[^1];
        for (var index = 1; index < points.Length - 1; index++)
        {
            var before = secants[index - 1];
            var after = secants[index];
            if (before * after <= 0)
            {
                continue;
            }
            var left = points[index].X - points[index - 1].X;
            var right = points[index + 1].X - points[index].X;
            slopes[index] =
                3 * (left + right) / ((2 * right + left) / before + (right + 2 * left) / after);
        }
        return slopes;
    }

    private void Mark(double? time)
    {
        var markable = Markable();
        double? snapped = time is { } target && Nearest(markable, target) is >= 0 and var index
            ? markable[index].Time
            : null;
        if (snapped == _marker)
        {
            return;
        }
        _marker = snapped;
        UpdateMarker();
    }

    // Input and focus changes announce the value; incoming samples stay silent.
    private void Announce()
    {
        if (_announced == _value)
        {
            return;
        }
        ValuePeer.Announce(this, _announced, _value);
        _announced = _value;
    }

    private double TimeAt(double x) => Start + x / Plot.ActualWidth * _length;

    private void Hover(PointerRoutedEventArgs args)
    {
        var x = args.GetCurrentPoint(Plot).Position.X;
        _pointer = x;
        Mark(TimeAt(x));
        Announce();
    }

    private void OnRange(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem is { Tag: long length })
        {
            SetView(length, Newest);
        }
    }

    // Now hides itself, so focus that was on it moves to the chart.
    private void OnLive(object sender, RoutedEventArgs args)
    {
        var focus = Live.FocusState;
        SetView(_length, Newest);
        if (focus != FocusState.Unfocused)
        {
            Focus(focus);
        }
    }

    // A press becomes a drag only past the Windows drag distance, so a click
    // that shakes a little still only marks a time.
    private void OnPressed(object sender, PointerRoutedEventArgs args)
    {
        Focus(FocusState.Pointer);
        var point = args.GetCurrentPoint(Plot);
        if (point.Properties.IsLeftButtonPressed && _drag is not { IsActive: true })
        {
            _drag = new Drag(
                args.Pointer.PointerId,
                args.Pointer.PointerDeviceType,
                point.Position,
                End,
                _end
            );
        }
        Hover(args);
    }

    private void OnPointer(object sender, PointerRoutedEventArgs args)
    {
        if (Plot.ActualWidth <= 0)
        {
            return;
        }
        if (_drag is { } drag && drag.PointerId == args.Pointer.PointerId)
        {
            var point = args.GetCurrentPoint(Plot);
            if (point.Properties.IsLeftButtonPressed)
            {
                MoveDrag(drag, point.Position, args.Pointer);
            }
            else
            {
                EndDrag(false);
            }
        }
        Hover(args);
    }

    // The belt is drawn one view beyond each edge, and drawn again once the
    // drag has moved half a view from where it was drawn, so the compositor
    // always has a drawn stretch to bring in.
    private void MoveDrag(Drag drag, Point position, Pointer pointer)
    {
        drag.Pointer = position;
        if (!drag.IsActive)
        {
            if (
                Math.Abs(position.X - drag.Press.X) < DragDistance.Horizontal
                && Math.Abs(position.Y - drag.Press.Y) < DragDistance.Vertical
            )
            {
                return;
            }
            if (!Plot.CapturePointer(pointer))
            {
                EndDrag(false);
                return;
            }
            drag.IsActive = true;
            drag.Latest = Math.Max(Newest, drag.End);
            drag.Earliest = Math.Min(Oldest + _length, drag.Latest);
            ProtectedCursor = PanCursor;
        }
        _end = DragEnd(drag, position.X);
        if (drag.Drawn is not { } drawn || Math.Abs(Start - drawn) > _length / 2)
        {
            Update();
        }
        else
        {
            Track(drag);
        }
    }

    // Ends the drag, if any. Cancelling returns to the view from before it;
    // otherwise the view stays where the drag left it, live again when it
    // reached the newest average.
    private void EndDrag(bool cancel)
    {
        if (_drag is not { } drag)
        {
            return;
        }
        _drag = null;
        ProtectedCursor = null;
        Plot.ReleasePointerCaptures();
        if (!drag.IsActive)
        {
            return;
        }
        if (drag.IsFollowed)
        {
            Belt.StopAnimation(_follow);
            TickLabels.StopAnimation(_follow);
        }
        Belt.Translation = Vector3.Zero;
        TickLabels.Translation = Vector3.Zero;
        if (cancel)
        {
            _end = drag.Before;
            Update();
        }
        else if (!SetView(_length, End))
        {
            Update();
        }
        // A cancel moves the view back under a pointer that stayed in place.
        if (_pointer is { } x)
        {
            Mark(TimeAt(x));
        }
    }

    private void OnReleased(object sender, PointerRoutedEventArgs args)
    {
        if (_drag is { } drag && drag.PointerId == args.Pointer.PointerId)
        {
            if (drag.IsActive && Plot.ActualWidth > 0)
            {
                _end = DragEnd(drag, args.GetCurrentPoint(Plot).Position.X);
            }
            EndDrag(false);
        }
        ExitIfOutside(sender, args);
    }

    // Windows took the pointer, so the person never released the drag and the
    // view returns to where it was. A release also loses the capture, but it
    // has ended the drag by then.
    private void OnCaptureLost(object sender, PointerRoutedEventArgs args)
    {
        EndDrag(true);
        ExitIfOutside(sender, args);
    }

    private void OnCanceled(object sender, PointerRoutedEventArgs args)
    {
        EndDrag(true);
        OnPointerExit(sender, args);
    }

    private void ExitIfOutside(object sender, PointerRoutedEventArgs args)
    {
        var point = args.GetCurrentPoint(Plot).Position;
        if (point.X < 0 || point.Y < 0 || point.X > Plot.ActualWidth || point.Y > Plot.ActualHeight)
        {
            OnPointerExit(sender, args);
        }
    }

    // A press that leaves the plot before it becomes a drag is no drag; an
    // active drag holds the pointer until its release.
    private void OnPointerExit(object sender, PointerRoutedEventArgs args)
    {
        if (_drag is { IsActive: true })
        {
            return;
        }
        EndDrag(false);
        _pointer = null;
        if (FocusState != FocusState.Keyboard)
        {
            Mark(null);
            Announce();
        }
    }

    private void OnWheel(object sender, PointerRoutedEventArgs args)
    {
        var point = args.GetCurrentPoint(Plot);
        if (point.Properties.IsHorizontalMouseWheel || Plot.ActualWidth <= 0)
        {
            return;
        }
        args.Handled = true;
        // A notch is 120; a touchpad's smaller deltas zoom by a proportional
        // part of a step.
        Zoom(
            Math.Pow(MapViewport.ZoomStep, point.Properties.MouseWheelDelta / 120.0),
            TimeAt(point.Position.X)
        );
        Hover(args);
    }

    private void OnDoubleTapped(object sender, DoubleTappedRoutedEventArgs args)
    {
        if (Plot.ActualWidth <= 0)
        {
            return;
        }
        Zoom(MapViewport.ZoomStep, TimeAt(args.GetPosition(Plot).X));
        args.Handled = true;
    }

    private void OnFocus(object sender, RoutedEventArgs args)
    {
        var markable = Markable();
        if (FocusState == FocusState.Keyboard && _marker is null && !markable.IsEmpty)
        {
            Mark(markable[^1].Time);
            Announce();
        }
    }

    // The range bar and Now report their focus changes here too, and a pointer
    // resting on the plot keeps its marker.
    private void OnBlur(object sender, RoutedEventArgs args)
    {
        if (ReferenceEquals(args.OriginalSource, this) && _pointer is null)
        {
            Mark(null);
            Announce();
        }
    }

    // The arrow keys move the marker, + and - zoom around it, Page Up and
    // Page Down pan half a view, and Escape cancels a drag, so the keyboard
    // reaches what the pointer does.
    private void OnKey(object sender, KeyRoutedEventArgs args)
    {
        if (
            !ReferenceEquals(args.OriginalSource, this)
            || InputKeyboardSource
                .GetKeyStateForCurrentThread(VirtualKey.Control)
                .HasFlag(CoreVirtualKeyStates.Down)
            || InputKeyboardSource
                .GetKeyStateForCurrentThread(VirtualKey.Menu)
                .HasFlag(CoreVirtualKeyStates.Down)
        )
        {
            return;
        }
        if (args.Key == VirtualKey.Escape && _drag is { IsActive: true })
        {
            EndDrag(true);
            args.Handled = true;
            return;
        }
        var anchor = _marker ?? End;
        switch (args.Key)
        {
            case VirtualKey.Escape when _marker is not null:
                Mark(null);
                break;
            case VirtualKey.Add or (VirtualKey)OemKey.Plus:
                Zoom(MapViewport.ZoomStep, anchor);
                Mark(anchor);
                break;
            case VirtualKey.Subtract or (VirtualKey)OemKey.Minus:
                Zoom(1.0 / MapViewport.ZoomStep, anchor);
                Mark(anchor);
                break;
            case VirtualKey.PageUp:
                Pan(-_length / 2);
                break;
            case VirtualKey.PageDown:
                Pan(_length / 2);
                break;
            case VirtualKey.Left or VirtualKey.Right or VirtualKey.Home or VirtualKey.End:
                Step(args.Key);
                break;
            default:
                return;
        }
        _pointer = null;
        args.Handled = true;
        Announce();
    }

    private void Step(VirtualKey key)
    {
        var averages = Markable();
        if (averages.IsEmpty)
        {
            return;
        }
        var index = _marker is { } marker ? Nearest(averages, marker) : averages.Length - 1;
        var next = key switch
        {
            VirtualKey.Left => index - 1,
            VirtualKey.Right => index + 1,
            VirtualKey.Home => 0,
            _ => averages.Length - 1,
        };
        Mark(averages[Math.Clamp(next, 0, averages.Length - 1)].Time);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new ValuePeer(this, () => _value);

    // The figures and segments that draw one run: the filled area under the
    // download line, the download line and the upload line.
    private sealed class Trace
    {
        public PathFigure Area { get; } = new() { IsClosed = true };
        public LineSegment AreaStart { get; } = new();
        public PolyBezierSegment AreaCurve { get; } = new();
        public LineSegment AreaEnd { get; } = new();
        public PathFigure Download { get; } = new() { IsClosed = false, IsFilled = false };
        public PolyBezierSegment DownloadCurve { get; } = new();
        public PathFigure Upload { get; } = new() { IsClosed = false, IsFilled = false };
        public PolyBezierSegment UploadCurve { get; } = new();

        public Trace()
        {
            Area.Segments.Add(AreaStart);
            Area.Segments.Add(AreaCurve);
            Area.Segments.Add(AreaEnd);
            Download.Segments.Add(DownloadCurve);
            Upload.Segments.Add(UploadCurve);
        }
    }

    // A tick's dashed line and its time label. A label that would touch the
    // previous one is collapsed, not removed, so the next draw can show it again.
    private sealed class Tick
    {
        public LineGeometry Line { get; } = new();
        public TextBlock Label { get; }

        public Tick(Style style)
        {
            Label = new TextBlock { Style = style };
        }
    }

    private sealed record Average(double Time, double Download, double Upload)
    {
        public long Start { get; init; }
        public long End { get; init; }
    }

    // A press on the plot, and the drag it becomes past the drag distance.
    // The view is computed from where the press started, not from the last
    // move, so rounding does not add up.
    private sealed class Drag(
        uint pointerId,
        PointerDeviceType device,
        Point press,
        double end,
        double? before
    )
    {
        public uint PointerId { get; } = pointerId;
        public PointerDeviceType Device { get; } = device;
        public Point Press { get; } = press;

        // The view's end at the press.
        public double End { get; } = end;

        // The past view's end before the drag, or null for the live view;
        // cancelling returns to it.
        public double? Before { get; } = before;

        public bool IsActive { get; set; }

        // The range of view ends the drag can reach, from the history when
        // it became active.
        public double Earliest { get; set; }
        public double Latest { get; set; }

        // The UI thread's latest pointer position on the plot.
        public Point Pointer { get; set; }

        // The view's start when the belt was last drawn, null before that.
        public double? Drawn { get; set; }

        // The belt's translation is Base plus the pointer's X, between Low
        // and High, in pixels.
        public double Base { get; set; }
        public double Low { get; set; }
        public double High { get; set; }

        // Whether the compositor moves the belt now.
        public bool IsFollowed { get; set; }
    }

    // The belt at zero translation: the clock time then, the time at its left
    // edge, and the view it was drawn for.
    private sealed record Origin(double Clock, double Start, double Length, double Width);

    // Maps times and rates to the belt, whose left edge is at Origin.
    private sealed record Extent(double Width, double Height, double Origin, double Length, double Top)
    {
        public Point At(double time, double rate) =>
            new((time - Origin) * Width / Length, Height * (1 - rate / Top));
    }
}

public sealed record SpeedSample(
    long Time,
    double DownloadRate,
    double UploadRate,
    long Start,
    double Weight
);
