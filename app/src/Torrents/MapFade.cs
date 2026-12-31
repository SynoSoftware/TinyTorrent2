using System.Diagnostics;

namespace Syno.TinyTorrent.Torrents;

/// <summary>
/// The fade that moves the land's shading and the arcs from the activity strengths last drawn to
/// the latest ones. It moves in steps of at most one colour level, so the map draws once per step
/// instead of at every frame.
/// </summary>
internal sealed class MapFade
{
    // Seconds.
    private const double Duration = 1.6;

    private long _started;
    private int _steps = 1;

    internal bool IsRunning { get; private set; }

    /// <summary>The progress that <see cref="Start"/> or <see cref="Advance"/> last reached.</summary>
    internal double Shown { get; private set; } = 1;

    /// <summary>How far the strengths have moved from their start, from 0 to 1.</summary>
    internal double Progress => IsRunning
        ? Math.Floor(Math.Min(1, Stopwatch.GetElapsedTime(_started).TotalSeconds / Duration) * _steps) / _steps
        : 1;

    /// <summary>The time until the step after <see cref="Shown"/>, zero when it is overdue, or null when no fade runs.</summary>
    internal TimeSpan? NextStep
    {
        get
        {
            if (!IsRunning)
                return null;
            var elapsed = Stopwatch.GetElapsedTime(_started).TotalSeconds;
            var step = Math.Round(Shown * _steps) + 1;
            return TimeSpan.FromSeconds(Math.Max(0, step / _steps * Duration - elapsed));
        }
    }

    /// <summary>Starts a fade over the new strengths, or shows them at once when the map does not animate.</summary>
    /// <param name="change">The largest change of a strength.</param>
    /// <param name="pending">
    /// The previous fade's <see cref="NextStep"/> when these strengths arrived. Its deadline
    /// stays, so frequent observations do not keep postponing a visible step.
    /// </param>
    internal void Start(float change, bool animates, TimeSpan? pending)
    {
        _started = Stopwatch.GetTimestamp();
        IsRunning = change > 0 && animates;
        // One step per level of the largest change looks the same as a step at
        // every frame. Each step redraws the whole map and its glow, so a
        // large change takes at most 16 steps, ten a second, of a few levels.
        _steps = Math.Clamp((int)MathF.Ceiling(change * 255), 1, 16);
        if (IsRunning && pending is { } wait && wait.TotalSeconds < Duration / _steps)
            _started -= (long)((Duration / _steps - wait.TotalSeconds) * Stopwatch.Frequency);
        Shown = Progress;
    }

    /// <returns>Whether the fade reached another step, so the map must be drawn again.</returns>
    internal bool Advance()
    {
        var progress = Progress;
        var changed = progress != Shown;
        Shown = progress;
        IsRunning = progress < 1;
        return changed;
    }

    /// <summary>The activity strength of a rate in bytes per second, from 0 to 1 on a fixed logarithmic scale.</summary>
    internal static float Strength(double rate)
    {
        const double ceiling = 5 * 1024 * 1024;
        return (float)Math.Clamp(Math.Log(1 + rate / 1024) / Math.Log(1 + ceiling / 1024), 0, 1);
    }
}
