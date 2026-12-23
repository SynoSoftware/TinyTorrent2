using System.Collections.Frozen;
using Syno.TinyTorrent.Shared;
using Windows.UI;
using static Syno.TinyTorrent.Torrents.MapModel;

namespace Syno.TinyTorrent.Torrents;

/// <summary>
/// What the map highlights: the destinations of the places chosen on it and of the peers
/// selected in the table, and the inspected one.
/// </summary>
/// <param name="Chosen">The places chosen on the map, or null.</param>
/// <param name="Marked">The destinations that hold a chosen place or show a selected peer.</param>
/// <param name="Selected">The destinations that show the selected peers, or null while no peer is selected.</param>
/// <param name="Pointed">The destination under the pointer or reached with the arrow keys.</param>
internal readonly record struct MapHighlight(
    IReadOnlySet<PeerPlace>? Chosen,
    IReadOnlySet<DestinationKey> Marked,
    IReadOnlySet<DestinationKey>? Selected,
    DestinationKey? Pointed
)
{
    internal static readonly MapHighlight None = new(null, FrozenSet<DestinationKey>.Empty, null, null);

    /// <summary>High Contrast marks the same destinations but keeps the others in solid ink.</summary>
    internal bool HighContrast { get; init; }

    /// <summary>
    /// The highlight of <paramref name="input"/>. It takes each set of <paramref name="previous"/>
    /// that holds the same destinations, so highlights that look the same compare equal.
    /// </summary>
    internal static MapHighlight Of(MapMotion.Input input, MapHighlight previous)
    {
        var marks = input.Model.Marks(input.Selection);
        HashSet<DestinationKey> marked = [];
        HashSet<DestinationKey>? selected = input.Selection.HasPeers ? [] : null;
        foreach (var destination in input.Model.Destinations)
        {
            if (destination.Marked(marks))
            {
                selected?.Add(destination.Key);
                marked.Add(destination.Key);
            }
            else if (input.Chosen is { } chosen && destination.Holds(chosen))
            {
                marked.Add(destination.Key);
            }
        }
        return new(
            input.Chosen,
            previous.Marked.SetEquals(marked) ? previous.Marked : marked,
            selected is not null && previous.Selected?.SetEquals(selected) == true ? previous.Selected : selected,
            input.Pointed
        )
        {
            HighContrast = input.HighContrast,
        };
    }

    internal bool IsMarked(Destination destination) => Marked.Contains(destination.Key);

    internal bool IsSelected(Destination destination) => Selected?.Contains(destination.Key) == true;

    /// <summary>Whether the selection mutes every destination outside it.</summary>
    internal bool Mutes => Selected is not null && !HighContrast;

    /// <summary>The colour a destination draws in, which is gray and faint outside a selection.</summary>
    internal Color Colour(Color colour, DestinationKey destination)
    {
        if (HighContrast || Selected is null || Selected.Contains(destination))
            return colour;
        var gray = (byte)Math.Round(.2126 * colour.R + .7152 * colour.G + .0722 * colour.B);
        return Color.FromArgb((byte)Math.Round(colour.A * .25), gray, gray, gray);
    }
}
