using System.Diagnostics;

namespace Syno.TinyTorrent.Torrents;

/// <summary>
/// What one drawing of the map may rebuild. A drawing replaces outdated native geometry only
/// within its allowance, and most of it only while the view rests; the picture keeps the older
/// geometry until then. <see cref="MapRenderer"/> decides who spends the allowance first.
/// </summary>
/// <param name="redraw">Asks for the map to be drawn again.</param>
internal sealed class MapBudget(Action redraw)
{
    private static readonly long Allowance = Stopwatch.Frequency * 6 / 1000;
    private static readonly long Rest = (long)(MapViewport.Rest.TotalSeconds * Stopwatch.Frequency);

    private long _until;
    private long _viewMoved;
    // Whether the picture lacks work that MayRebuild refused.
    private bool _refused;
#if CAPTURE
    // The caller whose rebuild the allowance refused first in the latest picture.
    private string? _refuser;

    /// <summary>What asked for the next picture, recorded when that picture starts.</summary>
    internal string? Cause { get; set; }
#endif

    /// <summary>Whether the allowance has time left. Work that needs no drawing of its own tests only this.</summary>
    internal bool HasTime => Stopwatch.GetTimestamp() < _until;

    /// <summary>
    /// Whether work waits for the view's rest: a view left undrawn, a glow that moved with the
    /// view, or guides and outlines not traced at the current detail.
    /// </summary>
    internal bool WaitsForRest { get; set; }

    /// <summary>The time until the view's rest, or null when no work waits for it.</summary>
    internal TimeSpan? RestWait => WaitsForRest
        ? TimeSpan.FromSeconds(Math.Max(0, _viewMoved + Rest - Stopwatch.GetTimestamp()) / (double)Stopwatch.Frequency)
        : null;

    /// <summary>Whether the view changed within the last <see cref="MapViewport.Rest"/>.</summary>
    internal bool IsMoving => Stopwatch.GetTimestamp() - _viewMoved < Rest;

    internal void MoveView() => _viewMoved = Stopwatch.GetTimestamp();

    /// <summary>Gives the drawing or pass that begins now a new allowance.</summary>
    internal void Start() => _until = Stopwatch.GetTimestamp() + Allowance;

    /// <summary>Removes the limit until the next <see cref="Start"/>.</summary>
    internal void Lift() => _until = long.MaxValue;

    /// <summary>Forgets what the previous picture was refused.</summary>
    internal void Reset()
    {
        _refused = false;
#if CAPTURE
        Cause = null;
        _refuser = null;
#endif
    }

    /// <summary>Whether work that the picture shows may start now. A refusal draws the map again.</summary>
    internal bool MayRebuild(
#if CAPTURE
        [System.Runtime.CompilerServices.CallerMemberName] string member = "",
        [System.Runtime.CompilerServices.CallerLineNumber] int line = 0
#endif
    )
    {
        if (HasTime)
            return true;
        _refused = true;
#if CAPTURE
        _refuser ??= $"{member}:{line}";
#endif
        return false;
    }

    /// <summary>Asks for another drawing when this one was refused work.</summary>
    internal void Finish()
    {
        if (!_refused)
            return;
#if CAPTURE
        Cause = "rebuild " + _refuser;
#endif
        Redraw();
    }

    internal void Redraw() => redraw();
}
