using System.Collections.Frozen;
using System.ComponentModel;
using Syno.TinyTorrent.Shared;
using Syno.TinyTorrent.Shell;

namespace Syno.TinyTorrent.Torrents;

internal sealed class MapModel(Inspector owner) : INotifyPropertyChanged
{
    private Population _population = new(owner.PeerSubject, []);
    // The replies that changed the population since the map's worker last
    // took it, and how many peers they name.
    private List<Swarm.Reply> _pending = [];
    private int _pendingCount;
    // Changes when the worker must group every peer of the population again.
    private int _generation;
    private string? _language;
    internal object Subject => owner.PeerSubject;
    internal int PeerVersion => owner.PeerVersion;
    internal Dictionary<string, Group> Countries { get; private set; } = [];
    internal List<Destination> Destinations { get; private set; } = [];
    internal Location? Origin { get; private set; }
    internal GeoPoint? OriginPoint { get; private set; }

    /// <summary>The longitude at the map's centre: the origin's, or 0° while it is unknown.</summary>
    internal static float Meridian(GeoPoint? origin) => (float)(origin?.Longitude ?? 0);

    internal Strings? Text { get; private set; }
    internal bool Cities { get; private set; }
    internal IReadOnlySet<PeerPlace>? Places => owner.Places;
    public event PropertyChangedEventHandler? PropertyChanged;

    // The model outlives the map's unload and reload, so the peak lasts the
    // engine session.
    private double _peak;
    private double? _capacity;

    /// <summary>
    /// The rate in bytes per second that the moving dots measure traffic
    /// against: the saved connection capacity of both directions, or else the
    /// highest total seen in this engine session but at least 1 MiB/s, so a
    /// trickle on a fresh session does not look like a full connection. A total
    /// above a stale capacity replaces it.
    /// </summary>
    internal double Ceiling => Math.Max(_capacity ?? 1024 * 1024, _peak);

    /// <summary>Records the total rate the map's dots show, in bytes per second.</summary>
    internal void RaisePeak(double total) => _peak = Math.Max(_peak, total);

    /// <summary>Forgets the peak, as when the engine session changes.</summary>
    internal void ResetPeak() => _peak = 0;

    internal void RefreshPlaces() =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Places)));

    /// <summary>Takes the map's facts, and tells the map only when one changed.</summary>
    /// <param name="capacity">The connection capacity, download plus upload, in bytes per second, or null when unknown.</param>
    internal void Update(
        Population population,
        Location? origin,
        Strings text,
        bool cities = true,
        double? capacity = null
    )
    {
        var changed = Take(population)
            || origin != Origin
            || text.Language != _language
            || cities != Cities
            || capacity != _capacity;
        Origin = origin;
        Text = text;
        _language = text.Language;
        Cities = cities;
        _capacity = capacity;
        if (changed)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        }
    }

    // Returns whether the map shows other peers or other facts of them.
    private bool Take(Population population)
    {
        var previous = _population;
        if (ReferenceEquals(population, previous))
        {
            return false;
        }
        _population = population;
        // One empty population after another of the same subject shows the same map.
        if (population.Peers.Count == 0 && previous.Peers.Count == 0
            && ReferenceEquals(population.Subject, previous.Subject))
        {
            return false;
        }
        // Changes that name more peers than the population holds cost more
        // than grouping it again.
        if (population.Changes is { } changes && population.Follows == previous.Number)
        {
            var count = _pendingCount + changes.Sum(Size);
            if (count <= population.Peers.Count)
            {
                _pending.AddRange(changes);
                _pendingCount = count;
                return true;
            }
        }
        _generation++;
        _pending.Clear();
        _pendingCount = 0;
        return true;
    }

    // The peers a reply names, each of which the worker takes.
    private static int Size(Swarm.Reply reply) => reply.Changes.Count + reply.Joined.Count + reply.Left.Count;

    // The peer facts a map observation holds.
    internal const Peer.Properties Observed =
        Peer.Properties.Role | Peer.Properties.State | Peer.Properties.DownloadRate | Peer.Properties.UploadRate
        | Peer.Located;

    /// <summary>Whether <paramref name="reply"/> changed a peer the map shows, or which peers it shows.</summary>
    internal static bool Affects(Swarm.Reply reply)
    {
        if (reply.Joined.Count > 0 || reply.Left.Count > 0)
        {
            return true;
        }
        foreach (var (_, change) in reply.Changes)
        {
            if ((change.Properties & Observed) != 0)
            {
                return true;
            }
        }
        return false;
    }

    /// <param name="Peers">The view's peers, a list that never changes once given.</param>
    internal sealed record Population(object Subject, IReadOnlyList<Peer> Peers)
    {
        private static long _made;

        internal long Number { get; } = Interlocked.Increment(ref _made);

        /// <summary>
        /// The replies, in order, that changed the view since the population
        /// numbered <see cref="Follows"/>, or null when the map must group every
        /// peer again. The map groups them again as well when it was last given
        /// another population. A peer that leaves never returns: a later reply
        /// makes a new peer for its endpoint.
        /// </summary>
        internal IReadOnlyList<Swarm.Reply>? Changes { get; init; }

        internal long Follows { get; init; }
    }

    internal sealed record Selection(bool HasPeers, bool Cities, FrozenDictionary<PeerPlace, int> Counts)
    {
        internal static readonly Selection Empty = new(false, false, FrozenDictionary<PeerPlace, int>.Empty);
    }

    /// <param name="Changes">The replies the worker has not taken, or null when there are none.</param>
    /// <param name="Generation">Changes when the worker must group <paramref name="Peers"/> again.</param>
    internal sealed record Snapshot(
        IReadOnlyList<Peer> Peers,
        IReadOnlyList<Swarm.Reply>? Changes,
        int Generation,
        Location? Origin,
        Strings Text,
        bool Cities,
        double Ceiling
    )
    {
        internal required object Subject { get; init; }
    }

    internal sealed record Presentation(Dictionary<string, Group> Countries, List<Destination> Destinations, GeoPoint? Origin, double Ceiling)
    {
        internal required object Subject { get; init; }
        internal float Meridian => MapModel.Meridian(Origin);
        internal bool Cities { get; init; }

        /// <summary>Each destination by its key, made once for every picture drawn from this presentation.</summary>
        internal Dictionary<DestinationKey, Destination> ByKey { get; } =
            Destinations.ToDictionary(destination => destination.Key);

        /// <summary>
        /// Whether this draws the same places with the same facts as
        /// <paramref name="other"/>, as a regroup of equal peer facts does.
        /// Group names are not compared, so the caller checks the language.
        /// </summary>
        internal bool Matches(Presentation other)
        {
            if (!ReferenceEquals(Subject, other.Subject) || Cities != other.Cities || Origin != other.Origin
                || Ceiling != other.Ceiling || Destinations.Count != other.Destinations.Count
                || Countries.Count != other.Countries.Count)
            {
                return false;
            }
            for (var index = 0; index < Destinations.Count; index++)
            {
                var mine = Destinations[index].Members;
                var theirs = other.Destinations[index].Members;
                if (ReferenceEquals(mine, theirs))
                    continue;
                if (mine.Count != theirs.Count)
                    return false;
                for (var member = 0; member < mine.Count; member++)
                {
                    if (!mine[member].Matches(theirs[member]))
                        return false;
                }
            }
            foreach (var (code, group) in Countries)
            {
                if (!other.Countries.TryGetValue(code, out var theirs) || !group.Matches(theirs))
                    return false;
            }
            return true;
        }

        internal Dictionary<PeerPlace, int> Marks(Selection selected)
        {
            if (selected.Counts.Count == 0)
                return [];
            Dictionary<PeerPlace, int> marks = [];
            foreach (var destination in Destinations)
            {
                var members = destination.Members;
                for (var index = 0; index < members.Count; index++)
                {
                    var group = members[index].Group;
                    if (!marks.ContainsKey(group.Place) && selected.Counts.TryGetValue(group.Place, out var count))
                        marks[group.Place] = group.Regions.Length == 0 ? 1 : Reach(group.Regions, count);
                }
            }
            return marks;
        }
    }

    /// <summary>
    /// The facts the map's worker groups, with the changes it has not taken;
    /// null while the population belongs to an earlier subject. The worker must
    /// prepare the snapshot it is given, because each change is handed over once.
    /// </summary>
    internal Snapshot? Capture()
    {
        if (!ReferenceEquals(_population.Subject, Subject))
            return null;
        List<Swarm.Reply>? changes = null;
        if (_pending.Count > 0)
        {
            changes = _pending;
            _pending = [];
            _pendingCount = 0;
        }
        return new(_population.Peers, changes, _generation, Origin, Text!, Cities, Ceiling)
        {
            Subject = _population.Subject,
        };
    }

    internal void Apply(Presentation presentation)
    {
        Countries = presentation.Countries;
        Destinations = presentation.Destinations;
        OriginPoint = presentation.Origin;
    }

    internal string Describe(Destination? destination)
    {
        var text = Text!;
        string value;
        if (destination is null)
        {
            value = text.Get(
                "peer_map",
                OriginPoint is null ? "origin_unknown" : "approximate"
            );
        }
        else
        {
            var totals = destination.Totals;
            value = text.Format(
                "peer_map",
                "detail",
                destination.Name,
                totals.Count,
                totals.Active,
                text.Rate(totals.Down),
                text.Rate(totals.Up),
                totals.Seeds,
                totals.Leechers,
                totals.Unknown
            );
            // Only one region names where an estimate places its share.
            if (destination.Members is [{ Area: { } area } region])
            {
                value +=
                    " · "
                    + text.Format(
                        "peer_map",
                        "estimated",
                        area,
                        text.Rate(region.Down),
                        text.Rate(region.Up)
                    );
            }
            else
            {
                var precision = totals.Estimated ? "country_only" : "location_approximate";
                value += " · " + text.Get("peer_map", precision);
            }
        }

        return value;
    }

    /// <summary>
    /// How many regions, most populous first, the most probable placement of
    /// <paramref name="connections"/> peers uses.
    /// </summary>
    // Each next connection goes to the region with the highest population per
    // connection already there, counting the new one (the D'Hondt rule), and a
    // tie goes to the more populous region. That builds the most probable
    // placement, and a region never gets its first connection before a more
    // populous one, so the regions used are a prefix. For 90% and 10% regions,
    // a second connection stays in the first region (81% likely) instead of
    // spreading out (18%). Region i first gets a connection once every more
    // populous region j holds floor(Pj / Pi): the tenth, for 90% and 10%.
    internal static int Reach(Geography.Area[] regions, int connections)
    {
        var reached = 0;
        while (reached < regions.Length)
        {
            long first = 1;
            for (var index = 0; index < reached && first <= connections; index++)
                first += (long)Math.Floor(regions[index].Population / regions[reached].Population);
            if (first > connections)
                break;
            reached++;
        }
        return reached;
    }

    // Only the inspected place shows its name, so a group formats it when first read.
    internal sealed class Group(
        PeerPlace place,
        Func<string> name,
        GeoPoint point,
        bool estimated = false
    )
    {
        // Its peers without coordinates of their own.
        private int _unpointed;

        internal Group Copy() => (Group)MemberwiseClone();

        internal PeerPlace Place { get; } = place;
        internal string Code => Place.Code;
        internal string Name => field ??= name();
        internal GeoPoint Point { get; } = point;

        /// <summary>
        /// Whether its traffic is placed by estimate: always for a country in
        /// Countries detail, and otherwise while a peer has no coordinates.
        /// </summary>
        internal bool Estimated => estimated || _unpointed > 0;

        internal int Count { get; private set; }
        internal int Seeds { get; private set; }
        internal int Leechers { get; private set; }
        internal int Unknown => Count - Seeds - Leechers;
        internal int Connections { get; private set; }
        internal int Active { get; private set; }
        internal double Down { get; private set; }
        internal double Up { get; private set; }

        /// <summary>Whether it downloads at least as much as it uploads, which sets an estimated country's glow colour.</summary>
        internal bool Downloads => Down >= Up;

        /// <summary>
        /// The regions its estimated distribution places peers in, most populous
        /// first; empty when the group has no estimated distribution.
        /// </summary>
        internal Geography.Area[] Regions { get; set; } = [];

        // The facts the map draws and describes, apart from the name.
        internal bool Matches(Group other) =>
            ReferenceEquals(this, other)
            || Place == other.Place && Point == other.Point && Estimated == other.Estimated
                && Count == other.Count && Seeds == other.Seeds && Leechers == other.Leechers
                && Connections == other.Connections && Active == other.Active
                && Down == other.Down && Up == other.Up && Regions.SequenceEqual(other.Regions);

        internal void Add(Observation observation) => Tally(observation, 1);

        // Exact: the engine sends rates as whole bytes per second.
        internal void Remove(Observation observation) => Tally(observation, -1);

        private void Tally(Observation observation, int sign)
        {
            Count += sign;
            if (observation.Role == PeerRole.Seed)
                Seeds += sign;
            else if (observation.Role == PeerRole.Leecher)
                Leechers += sign;
            if (observation.Location?.Point is null)
                _unpointed += sign;
            if (observation.IsConnected)
                Connections += sign;
            if (observation.IsActive)
                Active += sign;
            Down += sign * observation.Down;
            Up += sign * observation.Up;
        }
    }


    internal readonly record struct DestinationKey(string Code, GeoPoint? Point, bool Estimated) : IComparable<DestinationKey>
    {
        public int CompareTo(DestinationKey other)
        {
            var order = string.CompareOrdinal(Code, other.Code);
            if (order == 0)
                order = Nullable.Compare(Point?.Longitude, other.Point?.Longitude);
            if (order == 0)
                order = Nullable.Compare(Point?.Latitude, other.Point?.Latitude);
            return order != 0 ? order : Estimated.CompareTo(other.Estimated);
        }
    }

    /// <summary>Where a group places peers: its coordinate, or one region of its estimated distribution.</summary>
    internal sealed record Placement(Group Group, GeoPoint Point, double Share, string? Area)
    {
        internal DestinationKey Key => new(Group.Code, Point, Group.Estimated);
        internal double Down => Group.Down * Share;
        internal double Up => Group.Up * Share;

        /// <summary>Rank in the place's estimated distribution; zero for supplied coordinates.</summary>
        internal int Rank { get; init; }

        // The facts the map draws and describes, apart from the group's name.
        internal bool Matches(Placement other) =>
            ReferenceEquals(this, other)
            || Point == other.Point && Share == other.Share && Area == other.Area && Rank == other.Rank
                && Group.Matches(other.Group);
    }

    /// <summary>The peers a destination shows: each of its places' peers once, with their whole rates.</summary>
    internal readonly record struct Totals
    {
        internal int Count { get; init; }
        internal int Seeds { get; init; }
        internal int Leechers { get; init; }
        internal int Unknown => Count - Seeds - Leechers;
        internal int Connections { get; init; }
        internal int Active { get; init; }
        internal double Down { get; init; }
        internal double Up { get; init; }

        /// <summary>Whether some of its peers are placed by estimate, so it is labelled country-only.</summary>
        internal bool Estimated { get; init; }

        internal Totals Add(Group group) => this with
        {
            Count = Count + group.Count,
            Seeds = Seeds + group.Seeds,
            Leechers = Leechers + group.Leechers,
            Connections = Connections + group.Connections,
            Active = Active + group.Active,
            Down = Down + group.Down,
            Up = Up + group.Up,
            Estimated = Estimated || group.Estimated,
        };
    }

    /// <summary>
    /// What the map shows at one point: the placements too close to tell apart at the shown
    /// zoom, its landing first. Its arc, light and dots stand for all of them.
    /// </summary>
    internal sealed class Destination
    {
        private readonly Strings _text;
        private readonly int _placeCount;

        /// <param name="members">The placements it shows, its landing first; never empty.</param>
        internal Destination(IReadOnlyList<Placement> members, Strings text)
        {
            Members = members;
            _text = text;
            for (var index = 0; index < members.Count; index++)
            {
                var member = members[index];
                Down += member.Down;
                Up += member.Up;
                if (!Counted(index))
                {
                    Totals = Totals.Add(member.Group);
                    _placeCount++;
                }
            }

            // The regions of one estimated place share its group, whose peers count once.
            bool Counted(int index)
            {
                for (var earlier = 0; earlier < index; earlier++)
                {
                    if (ReferenceEquals(members[earlier].Group, members[index].Group))
                        return true;
                }
                return false;
            }
        }

        internal IReadOnlyList<Placement> Members { get; }
        internal DestinationKey Key => Members[0].Key;
        internal GeoPoint Point => Members[0].Point;

        /// <summary>Its landing's name, with the number of its other places.</summary>
        internal string Name => field ??= _placeCount == 1
            ? Members[0].Group.Name
            : _text.FormatCount("peer_map", "places_more", _placeCount - 1, Members[0].Group.Name);

        internal Totals Totals { get; }

        /// <summary>The rates its arc and dots draw: each member's share of its group's rates.</summary>
        internal double Down { get; }

        internal double Up { get; }
        internal double Rate => Down + Up;

        /// <summary>Whether it draws at least as much download as upload, which sets its arc and glow colour.</summary>
        internal bool Downloads => Down >= Up;

        /// <summary>Whether it shows the peers of any of <paramref name="places"/>.</summary>
        internal bool Holds(IReadOnlySet<PeerPlace> places)
        {
            for (var index = 0; index < Members.Count; index++)
            {
                if (places.Contains(Members[index].Group.Place))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Whether it shows a place of the selected peers within the regions their estimated
        /// distribution reaches, given each selected place's reach (<see cref="Presentation.Marks"/>).
        /// </summary>
        internal bool Marked(IReadOnlyDictionary<PeerPlace, int> marks)
        {
            for (var index = 0; index < Members.Count; index++)
            {
                var member = Members[index];
                if (marks.GetValueOrDefault(member.Group.Place) > member.Rank)
                    return true;
            }
            return false;
        }
    }

    internal readonly record struct Observation
    {
        internal Observation(Peer.Record record, Location? location)
        {
            Location = location;
            Down = record.Values.DownloadRate;
            Up = record.Values.UploadRate;
            Role = record.Values.Role;
            IsConnected = record.Values.IsConnected;
            IsActive = record.Values.IsActive;
        }

        internal Location? Location { get; }
        internal double Down { get; }
        internal double Up { get; }
        internal PeerRole Role { get; }
        internal bool IsConnected { get; }
        internal bool IsActive { get; }
    }
}
