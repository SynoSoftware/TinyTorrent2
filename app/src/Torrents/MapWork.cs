using System.Diagnostics;
using System.Numerics;
using Syno.TinyTorrent.Shared;
using static Syno.TinyTorrent.Torrents.MapModel;

namespace Syno.TinyTorrent.Torrents;

/// <summary>
/// Groups captured peer facts on one worker without sharing its mutable groups, which it keeps
/// between snapshots. Each peer's contribution is kept, so a change takes exactly that off its
/// groups and adds the peer's current values, however many updates the worker missed.
/// </summary>
internal sealed class MapWork(IReadOnlyDictionary<string, Geography.Country> world)
{
#if CAPTURE
    internal Action? Started { get; set; }
#endif
    internal sealed record Input
    {
        internal required Snapshot Model { get; init; }
        internal required float Scale { get; init; }

        /// <summary>
        /// The DIPs per degree of longitude and latitude of the view's last rest at the
        /// current size, which decide the destinations that show as one.
        /// </summary>
        internal required Vector2 Shown { get; init; }
        internal required MapGrouping Grouping { get; init; }
        internal CancellationToken Cancellation { get; init; }
    }

    internal sealed record Output
    {
        internal required Presentation Model { get; init; }
#if CAPTURE
        internal double PreparationMs { get; init; }
#endif
    }

    private readonly IReadOnlyDictionary<string, Geography.Country> _world = world;
    private Presentation? _presentation;
    private object _subject = new();
    private int _generation;
    private readonly Dictionary<Peer, Contribution> _contributions = [];
    private readonly Dictionary<PeerPlace, Group> _places = [];
    // The presentations read each group's copy on other threads while this
    // worker changes the group, so a group is copied again only after it changed.
    private readonly Dictionary<Group, Group> _copies = [];
    private readonly HashSet<Group> _changedGroups = [];
    private readonly Dictionary<string, Geography.Area[]> _regions = [];
    private (float Meridian, float Scale) _regionsFor;
    // Where the groups place their peers, before close ones show as one destination.
    private readonly List<Placement> _placed = [];
    // What the last merge placed the destinations for; a change merges every placement again.
    private (object? Subject, bool Cities, float Meridian, Vector2 Shown, MapGrouping Grouping) _merged;
    // Kept for Merge's capacity: each placement's index by key, its point on the shown map,
    // its landing's index, the order the unplaced ones are taken in, the next landing in its
    // grid cell, the next member of its landing, each landing's last member, and the last
    // merge's destinations by key.
    private readonly Dictionary<DestinationKey, int> _indexes = [];
    private readonly List<Vector2> _positions = [];
    private readonly List<int> _landing = [];
    private readonly List<int> _order = [];
    private readonly List<int> _nextInCell = [];
    private readonly List<int> _nextMember = [];
    private readonly List<int> _lastMember = [];
    private readonly Dictionary<(int Column, int Row, bool Connected), int> _cells = [];
    private readonly Dictionary<DestinationKey, Destination> _previous = [];
    private Dictionary<string, Group> Countries { get; } = [];
    private List<Destination> Destinations { get; } = [];
    private Location? Origin { get; set; }
    private GeoPoint? OriginPoint { get; set; }
    private float Meridian => MapModel.Meridian(OriginPoint);
    private Strings? Text { get; set; }
    private bool Cities { get; set; }
    private double Ceiling { get; set; }

    /// <summary>Whether anything a presentation shows changed since the last one.</summary>
    private bool Changed { get; set; }

    private readonly record struct Contribution(Observation Observation, Group? Country, Group? Place);

    internal Output Prepare(Input input)
    {
#if CAPTURE
        Started?.Invoke();
        var started = Stopwatch.GetTimestamp();
#endif
        var language = Text?.Language;
        Update(input.Model, input.Cancellation);
        input.Cancellation.ThrowIfCancellationRequested();
        var presentation = _presentation;
        var placed = presentation is not null && !Changed && input.Scale == _regionsFor.Scale;
        if (presentation is null || !placed || input.Shown != _merged.Shown || input.Grouping != _merged.Grouping)
        {
            // Only the merge reads the shown scale and the grouping, so a rest or a new
            // grouping merges the placements again without placing every group.
            if (placed)
            {
                Merge(input.Shown, input.Grouping);
            }
            else
            {
                Arrange(input.Scale, input.Shown, input.Grouping);
            }
            var arranged = Present();
            // A new population of equal peer facts, such as a return to the
            // subject's peers, keeps the presentation, so the map does not
            // inspect and publish the same picture again.
            if (presentation is null || language != input.Model.Text.Language || !arranged.Matches(presentation))
                presentation = _presentation = arranged;
        }
        input.Cancellation.ThrowIfCancellationRequested();
        return new()
        {
            Model = presentation,
#if CAPTURE
            PreparationMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds,
#endif
        };
    }

    /// <summary>
    /// Takes the snapshot's changes, or groups its peers again for a new
    /// subject, detail, language or generation. Only grouping again stops
    /// at <paramref name="cancellation"/>, because the next snapshot groups
    /// its peers again, while each change is handed over once.
    /// </summary>
    private void Update(Snapshot snapshot, CancellationToken cancellation)
    {
        var regroups = snapshot.Generation != _generation || !ReferenceEquals(snapshot.Subject, _subject)
            || snapshot.Cities != Cities || snapshot.Text.Language != Text?.Language;
        Changed |= regroups || snapshot.Origin != Origin || snapshot.Ceiling != Ceiling;
        _generation = snapshot.Generation;
        Origin = snapshot.Origin;
        Text = snapshot.Text;
        Cities = snapshot.Cities;
        Ceiling = snapshot.Ceiling;
        if (regroups)
        {
            // Until the groups are whole they belong to no subject.
            _subject = new();
            _contributions.Clear();
            Countries.Clear();
            _places.Clear();
            _copies.Clear();
            _changedGroups.Clear();
            _contributions.EnsureCapacity(snapshot.Peers.Count);
            foreach (var peer in snapshot.Peers)
            {
                cancellation.ThrowIfCancellationRequested();
                Join(peer);
            }
        }
        else if (snapshot.Changes is { } replies)
        {
            // The replies apply in the order they came, so a peer that
            // joined and left since the last snapshot ends outside the map.
            foreach (var reply in replies)
            {
                foreach (var peer in reply.Joined)
                {
                    Join(peer);
                }
                foreach (var (peer, change) in reply.Changes)
                {
                    if ((change.Properties & Observed) != 0)
                    {
                        Move(peer);
                    }
                }
                foreach (var peer in reply.Left)
                {
                    Leave(peer);
                }
            }
        }
        _subject = snapshot.Subject;
        Changed |= _changedGroups.Count > 0;
    }

    private void Join(Peer peer)
    {
        if (!_contributions.ContainsKey(peer))
            _contributions.Add(peer, Contribute(new(peer.Capture(), peer.Location)));
    }

    // A peer the map does not hold, because it left or never joined the view, stays out.
    private void Move(Peer peer)
    {
        if (!_contributions.TryGetValue(peer, out var contribution))
            return;
        var observation = new Observation(peer.Capture(), peer.Location);
        var previous = contribution.Observation;
        if (observation == previous)
            return;
        if (observation.Location == previous.Location)
        {
            // The same place keeps its groups, even when this is their only peer.
            Replace(contribution.Country, previous, observation);
            Replace(contribution.Place, previous, observation);
            _contributions[peer] = contribution with { Observation = observation };
            return;
        }
        Withdraw(contribution);
        _contributions[peer] = Contribute(observation);
    }

    private void Leave(Peer peer)
    {
        if (_contributions.Remove(peer, out var contribution))
            Withdraw(contribution);
    }

    private Contribution Contribute(Observation observation)
    {
        if (observation.Location is not { } location || Locate(location, _world) is not { } point)
            return new(observation, null, null);
        var country = CountryOf(location, point);
        country.Add(observation);
        _changedGroups.Add(country);
        Group? place = null;
        if (Cities)
        {
            place = PlaceOf(location, point);
            place.Add(observation);
            _changedGroups.Add(place);
        }
        return new(observation, country, place);
    }

    private void Replace(Group? group, Observation previous, Observation observation)
    {
        if (group is null)
            return;
        group.Remove(previous);
        group.Add(observation);
        _changedGroups.Add(group);
    }

    private void Withdraw(Contribution contribution)
    {
        Withdraw(contribution.Country, contribution.Observation);
        Withdraw(contribution.Place, contribution.Observation);
    }

    private void Withdraw(Group? group, Observation observation)
    {
        if (group is null)
            return;
        group.Remove(observation);
        if (group.Count > 0)
        {
            _changedGroups.Add(group);
            return;
        }
        if (group.Place.Cities)
            _places.Remove(group.Place);
        else
            Countries.Remove(group.Code);
        _changedGroups.Remove(group);
        _copies.Remove(group);
        Changed = true;
    }

    private Group CountryOf(Location location, GeoPoint point)
    {
        if (!Countries.TryGetValue(location.Code, out var group))
        {
            group = NewCountry(location, point);
            Countries.Add(location.Code, group);
        }
        return group;
    }

    // NewCountry and NewPlace are apart from their lookups because C# allocates
    // a lambda's captured parameters when the method starts. The lookups run
    // once for every peer grouped, and only a new group needs the lambda.
    private Group NewCountry(Location location, GeoPoint point)
    {
        var language = Text!.Language;
        return new Group(
            PeerPlace.Of(location, false),
            () => location.CountryName(language),
            _world.GetValueOrDefault(location.Code)?.Anchor ?? point,
            estimated: !Cities
        );
    }

    private Group PlaceOf(Location location, GeoPoint point)
    {
        var place = PeerPlace.Of(location, true);
        if (!_places.TryGetValue(place, out var group))
        {
            group = NewPlace(place, location, point);
            _places.Add(place, group);
        }
        return group;
    }

    private Group NewPlace(PeerPlace place, Location location, GeoPoint point)
    {
        var text = Text!;
        return new Group(place, () => location.City?.Name(text.Language) is { } city
            ? text.Format("peers", "location_city", city, location.CountryName(text.Language))
            : location.CountryName(text.Language), point);
    }

    private Presentation Present()
    {
        Changed = false;
        var countries = new Dictionary<string, Group>(Countries.Count);
        foreach (var (code, group) in Countries)
            countries.Add(code, _copies[group]);
        return new(countries, [.. Destinations], OriginPoint, Ceiling) { Cities = Cities, Subject = _subject };
    }

    /// <summary>
    /// Places the groups' destinations on the map fitted at <paramref name="scale"/> DIPs
    /// per degree, and shows the destinations that <paramref name="grouping"/> finds too close
    /// on the map shown at <paramref name="shown"/> DIPs per degree of longitude and latitude
    /// as one.
    /// </summary>
    private void Arrange(float scale, Vector2 shown, MapGrouping grouping)
    {
        OriginPoint = Locate(Origin, _world);
        if (_regionsFor != (Meridian, scale))
        {
            _regions.Clear();
            _regionsFor = (Meridian, scale);
        }
        IEnumerable<Group> destinations = Cities ? _places.Values : Countries.Values;
        foreach (var group in destinations)
        {
            var regions = RegionsOf(group, scale);
            if (!ReferenceEquals(group.Regions, regions))
            {
                group.Regions = regions;
                _changedGroups.Add(group);
            }
        }
        foreach (var group in _changedGroups)
            _copies[group] = group.Copy();
        _changedGroups.Clear();
        var placed = 0;
        var rank = 0;
        foreach (var kept in destinations)
        {
            var group = _copies[kept];
            rank = 0;
            if (group.Regions.Length == 0)
            {
                Place(group, group.Point, 1, null);
                continue;
            }
            // Idle peers are placed like one connection, at the most likely region.
            foreach (var (region, share) in Distribute(group.Regions, Math.Max(group.Active, 1)))
                Place(group, region.Point, share, region.Name);
        }
        if (placed < _placed.Count)
            _placed.RemoveRange(placed, _placed.Count - placed);
        Merge(shown, grouping);

        void Place(Group group, GeoPoint point, double share, string? area)
        {
            var previous = placed < _placed.Count ? _placed[placed] : null;
            if (previous is null || !ReferenceEquals(previous.Group, group) || previous.Point != point
                || previous.Share != share || previous.Area != area || previous.Rank != rank)
            {
                var placement = new Placement(group, point, share, area) { Rank = rank };
                if (placed < _placed.Count)
                    _placed[placed] = placement;
                else
                    _placed.Add(placement);
            }
            placed++;
            rank++;
        }
    }

    // Shows the placements closer than Distance on the shown map as one destination. The
    // placements with connections and the others merge only among themselves, each by its
    // own Distance. Each placement taken joins the nearest landing of its kind closer than
    // Distance, or becomes a landing, so landings lie at least Distance apart and a line of
    // close places cannot chain into one destination. It is measured straight on the map as
    // drawn at the default view: the seam there is the map's left and right edges, and
    // places on either side of it are drawn a map width apart. A grid of Distance-sized
    // cells for each kind finds the near landings, because the places can number in the
    // thousands. Called alone, it merges the placements of the last Arrange, so no fact,
    // fitted scale or origin may have changed.
    private void Merge(Vector2 shown, MapGrouping grouping)
    {
        var count = _placed.Count;
        // A new scale, seam, subject, detail or grouping takes every placement, most peers
        // first, so each destination lands at its member with the most peers. Otherwise each
        // placement keeps its landing while that shows, so changing peer counts never move an
        // arc.
        var whole = _merged != (_subject, Cities, Meridian, shown, grouping);
        _merged = (_subject, Cities, Meridian, shown, grouping);
        _indexes.Clear();
        _positions.Clear();
        _landing.Clear();
        _order.Clear();
        _nextInCell.Clear();
        _nextMember.Clear();
        _lastMember.Clear();
        _cells.Clear();
        _previous.Clear();
        for (var index = 0; index < count; index++)
        {
            _indexes[_placed[index].Key] = index;
            _positions.Add(MapViewport.Coordinates(_placed[index].Point, Meridian) * shown);
            _landing.Add(-1);
            _nextInCell.Add(-1);
            _nextMember.Add(-1);
            _lastMember.Add(index);
        }
        foreach (var destination in Destinations)
        {
            _previous[destination.Key] = destination;
            if (whole || !_indexes.TryGetValue(destination.Key, out var landing))
                continue;
            // A landing that gained or lost connections merges again by the other
            // Distance, and so does a member that changed kind.
            var connected = Connected(_placed[landing]);
            if (Connected(destination.Members[0]) != connected)
                continue;
            var members = destination.Members;
            for (var position = 0; position < members.Count; position++)
            {
                if (_indexes.TryGetValue(members[position].Key, out var index)
                    && Connected(_placed[index]) == connected)
                    _landing[index] = landing;
            }
            Land(landing);
        }
        for (var index = 0; index < count; index++)
        {
            if (_landing[index] < 0)
                _order.Add(index);
        }
        // Equal peers go by key, the same way at every merge, unlike the groups' dictionary,
        // whose order changes when it reuses a freed slot.
        _order.Sort((first, second) =>
            Peers(_placed[second]).CompareTo(Peers(_placed[first])) is var order && order != 0
                ? order
                : _placed[first].Key.CompareTo(_placed[second].Key));
        foreach (var index in _order)
        {
            var nearest = Nearest(_positions[index], Connected(_placed[index]));
            if (nearest >= 0)
                _landing[index] = nearest;
            else
            {
                _landing[index] = index;
                Land(index);
            }
        }
        // Members follow their landing in presentation order.
        for (var index = 0; index < count; index++)
        {
            var landing = _landing[index];
            if (landing == index)
                continue;
            _nextMember[_lastMember[landing]] = index;
            _lastMember[landing] = index;
        }
        var shownCount = 0;
        for (var index = 0; index < count; index++)
        {
            if (_landing[index] != index)
                continue;
            var destination = _previous.TryGetValue(_placed[index].Key, out var previous) && Unchanged(previous, index)
                ? previous
                : new Destination(Members(index), Text!);
            if (shownCount < Destinations.Count)
                Destinations[shownCount] = destination;
            else
                Destinations.Add(destination);
            shownCount++;
        }
        if (shownCount < Destinations.Count)
            Destinations.RemoveRange(shownCount, Destinations.Count - shownCount);
        _previous.Clear();
    }

    // How far apart destinations of one kind on the shown map may lie and still show as
    // one. Places with connections follow the place grouping, because each of their
    // destinations draws an arc. Places whose peers are only known draw no arc, so each
    // keeps its own dot and the map shows where the torrent is available.
    private float Distance(bool connected) => !connected ? DotSpacing : _merged.Grouping switch
    {
        MapGrouping.None => DotSpacing,
        MapGrouping.Small => GroupingSpacing / 2,
        MapGrouping.Large => GroupingSpacing * 2,
        _ => GroupingSpacing,
    };

    private static bool Connected(Placement placement) => placement.Group.Connections > 0;

    private (int Column, int Row, bool Connected) Cell(Vector2 position, bool connected)
    {
        var distance = Distance(connected);
        return ((int)MathF.Floor(position.X / distance), (int)MathF.Floor(position.Y / distance), connected);
    }

    private void Land(int index)
    {
        var cell = Cell(_positions[index], Connected(_placed[index]));
        _nextInCell[index] = _cells.GetValueOrDefault(cell, -1);
        _cells[cell] = index;
    }

    // The landing of the given kind closer than its Distance to position, or -1 when none is.
    private int Nearest(Vector2 position, bool connected)
    {
        var (column, row, _) = Cell(position, connected);
        var nearest = -1;
        var distance = Distance(connected);
        for (var across = -1; across <= 1; across++)
        {
            for (var down = -1; down <= 1; down++)
            {
                for (var landing = _cells.GetValueOrDefault((column + across, row + down, connected), -1); landing >= 0; landing = _nextInCell[landing])
                {
                    var apart = Vector2.Distance(position, _positions[landing]);
                    if (apart < distance)
                    {
                        distance = apart;
                        nearest = landing;
                    }
                }
            }
        }
        return nearest;
    }

    // Whether destination shows exactly the placements the landing at index now holds.
    private bool Unchanged(Destination destination, int index)
    {
        var members = destination.Members;
        var position = 0;
        for (var member = index; member >= 0; member = _nextMember[member], position++)
        {
            if (position == members.Count || !ReferenceEquals(members[position], _placed[member]))
                return false;
        }
        return position == members.Count;
    }

    private Placement[] Members(int index)
    {
        var count = 0;
        for (var member = index; member >= 0; member = _nextMember[member])
            count++;
        var members = new Placement[count];
        count = 0;
        for (var member = index; member >= 0; member = _nextMember[member])
            members[count++] = _placed[member];
        return members;
    }

    // An estimated placement holds its share of its group's peers.
    private static double Peers(Placement placement) => placement.Group.Count * placement.Share;

    // The regions an estimated group's traffic is spread over; none for a
    // group whose peers all have coordinates, or a country without places.
    private Geography.Area[] RegionsOf(Group group, float scale)
    {
        if (!group.Estimated || !_world.TryGetValue(group.Code, out var country) || country.Areas.Length == 0)
            return [];
        if (!_regions.TryGetValue(group.Code, out var regions))
        {
            regions = Regions(country.Areas, Meridian, scale);
            _regions[group.Code] = regions;
        }
        return regions;
    }

    private static GeoPoint? Locate(Location? location, IReadOnlyDictionary<string, Geography.Country> world) =>
        location?.Point ?? (location is null ? null : world.GetValueOrDefault(location.Code)?.Anchor);

    // Bundled places closer than this many DIPs on the fitted map are too close to tell
    // apart, so they form one region.
    private const float Spacing = 25;

    // Places closer than this many DIPs on the shown map show as one dot, because their
    // dots would cover each other almost entirely.
    private const float DotSpacing = 1;

    // Destinations with connections closer than this many DIPs on the shown map show as
    // one at Medium place grouping.
    private const float GroupingSpacing = 8;

    /// <summary>
    /// A country's populated places, with places that would overlap on the
    /// fitted map merged into regions, most populous first.
    /// </summary>
    private static Geography.Area[] Regions(Geography.Area[] areas, float meridian, float scale)
    {
        List<Geography.Area> regions = [];
        List<Vector2> positions = [];
        foreach (var area in areas)
        {
            var position = MapViewport.Project(area.Point, meridian, scale);
            var nearby = -1;
            for (var index = 0; index < positions.Count && nearby < 0; index++)
            {
                if (Vector2.Distance(positions[index], position) < Spacing)
                    nearby = index;
            }
            if (nearby < 0)
            {
                regions.Add(area);
                positions.Add(position);
            }
            else
                regions[nearby] = regions[nearby] with
                {
                    Population = regions[nearby].Population + area.Population,
                };
        }
        return [.. regions.OrderByDescending(region => region.Population)];
    }

    /// <summary>
    /// The regions a country's active peers most likely use, most populous
    /// first, with each region's share of their traffic.
    /// </summary>
    private static IEnumerable<(Geography.Area Region, double Share)> Distribute(
        Geography.Area[] regions,
        int connections
    )
    {
        var used = regions[..Reach(regions, connections)];
        var total = used.Sum(region => region.Population);
        return used.Select(region => (region, region.Population / total));
    }
}
