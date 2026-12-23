using System.Text.RegularExpressions;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Settings;

/// <summary>A place to draw: what the map needs of a place of the content or of a game.</summary>
/// <param name="Position">Where it is already drawn; null: the cartographer finds its place.</param>
/// <param name="Links">The ways leaving it (both directions), with their travel in words.</param>
public sealed record ChartedPlace(string Id, LocationKind Kind, string? Parent, MapPosition? Position, IReadOnlyList<ChartedWay> Links);

/// <param name="Travel">Travel time and means, in any language ("a day's walk south").</param>
public sealed record ChartedWay(string To, string Travel);

/// <summary>
/// Draws the map of a world without a model: places keep where their author drew them, the others are placed around them from
/// their ways — far when the journey is long, on the side its text names ("a day's walk south"). Deterministic: the same places
/// give the same map. A place inside another (a building of a town, the crypt of a ruin) is not on the map: it is found through
/// the one containing it, unless its author drew it.
/// </summary>
public static partial class WorldCartographer
{
    /// <summary>How long a day's walk is drawn, in hundredths of the map; longer journeys are drawn compressed (its square root).</summary>
    private const double DayLength = 12;

    private const double MinLength = 5, MaxLength = 34;

    /// <summary>Places closer than this are hard to tell apart.</summary>
    private const double Apart = 6;

    /// <summary>What the cartographer leaves free on the edges, for the names.</summary>
    private const double Edge = 5;

    private const int Directions = 48;

    /// <summary>
    /// The position of every place that is on the map, by id. Places are drawn in the given order when nothing else decides, so
    /// places added at the end never move those before them once these have a position.
    /// </summary>
    public static IReadOnlyDictionary<string, MapPosition> Draw(IReadOnlyList<ChartedPlace> places)
    {
        var byId = new Dictionary<string, ChartedPlace>(StringComparer.Ordinal);
        foreach (var place in places)
            byId.TryAdd(place.Id, place);
        var spots = new Dictionary<string, (double X, double Y)>(StringComparer.Ordinal);
        foreach (var place in byId.Values)
            if (place.Position is { IsValid: true } position)
                spots[place.Id] = (position.X, position.Y);
        bool drawn = spots.Count > 0;
        // A region is named in the middle of what it holds; one that holds nothing yet is drawn like a place.
        var charted = byId.Values.Where(p => IsCharted(p, byId) && (p.Kind != LocationKind.Region || !byId.Values.Any(c => c.Parent == p.Id))).ToList();
        var ways = Ways(byId, charted.Select(p => p.Id).ToHashSet(StringComparer.Ordinal));

        var waiting = charted.Where(p => !spots.ContainsKey(p.Id)).ToList();
        while (waiting.Count > 0)
        {
            // Next: the place with the most ways to places already drawn; else the one with the most ways, near its region.
            var next = waiting.MaxBy(p => (ways[p.Id].Count(w => spots.ContainsKey(w.To)), ways[p.Id].Count))!;
            spots[next.Id] = Spot(next, byId, ways, spots, drawn);
            waiting.Remove(next);
        }
        if (!drawn)
            Fit(spots);
        NameRegions(byId, spots);
        return spots.ToDictionary(s => s.Key, s => new MapPosition(Math.Round(s.Value.X, 1), Math.Round(s.Value.Y, 1)), StringComparer.Ordinal);
    }

    /// <summary>The places of a content layer, to draw (<see cref="Draw"/>).</summary>
    public static IReadOnlyList<ChartedPlace> Chart(IEnumerable<SettingLocation> locations) =>
        [.. locations.Select(l => new ChartedPlace(l.Id, l.Kind, l.Parent, l.MapPosition,
            [.. l.Links.Select(k => new ChartedWay(k.To, k.Travel.English.Length > 0 ? k.Travel.English : k.Travel.French))]))];

    /// <summary>
    /// <paramref name="own"/> with a position written on every place that is on the map and has none, drawn among the places of
    /// <paramref name="around"/> (a campaign's places among its world's).
    /// </summary>
    public static IReadOnlyList<SettingLocation> Complete(IReadOnlyList<SettingLocation> own, IReadOnlyList<SettingLocation>? around = null)
    {
        var ids = own.Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
        // The world first, as every game sees it: the campaign's places are added to that map.
        var world = around is null ? [] : Chart(around);
        var drawn = Draw(world);
        var positions = Draw([.. world.Where(p => !ids.Contains(p.Id)).Select(p => p with { Position = drawn.GetValueOrDefault(p.Id) }), .. Chart(own)]);
        return [.. own.Select(l => l.MapPosition is null && positions.TryGetValue(l.Id, out var position) ? l with { MapPosition = position } : l)];
    }

    /// <summary>
    /// Pairs of ways the map contradicts: a journey several times longer than another, yet drawn clearly shorter. At most
    /// <paramref name="max"/>, the worst first, one per way.
    /// </summary>
    public static IReadOnlyList<LocalizedText> Contradictions(IReadOnlyList<SettingLocation> locations, int max = 3)
    {
        var byId = locations.DistinctBy(l => l.Id).ToDictionary(l => l.Id, StringComparer.Ordinal);
        var ways = (from place in byId.Values
                    where place.MapPosition is not null
                    from link in place.Links
                    let other = byId.GetValueOrDefault(link.To)
                    where other?.MapPosition is not null
                    let minutes = Minutes(link.Travel.English) ?? Minutes(link.Travel.French)
                    where minutes > 0
                    select (From: place, To: other, Minutes: minutes.Value,
                        Length: Distance((place.MapPosition!.X, place.MapPosition.Y), (other.MapPosition!.X, other.MapPosition.Y)))).ToList();
        var found = from far in ways
                    from near in ways
                    // Half a day against two hours may well be drawn alike (hills, a compressed map): only clear mistakes are told.
                    where far.Minutes >= 4 * near.Minutes && far.Length * 1.5 < near.Length
                    orderby near.Length / Math.Max(far.Length, 0.1) descending
                    select (far, near);
        return [.. found.DistinctBy(p => (p.far.From.Id, p.far.To.Id)).Take(max).Select(p => LocalizedText.Create(l => l.Pick(
            $"Carte : {p.far.From.Name[l]} – {p.far.To.Name[l]} ({GameTime.Duration(p.far.Minutes)[l]} de route) est dessiné plus court que {p.near.From.Name[l]} – {p.near.To.Name[l]} ({GameTime.Duration(p.near.Minutes)[l]}).",
            $"Map: {p.far.From.Name[l]} – {p.far.To.Name[l]} ({GameTime.Duration(p.far.Minutes)[l]} on the road) is drawn shorter than {p.near.From.Name[l]} – {p.near.To.Name[l]} ({GameTime.Duration(p.near.Minutes)[l]}).")))];
    }

    /// <summary>On the map: drawn by its author, or not inside a place other than a region.</summary>
    private static bool IsCharted(ChartedPlace place, Dictionary<string, ChartedPlace> byId) =>
        place.Position is { IsValid: true } || place.Parent is null || byId.GetValueOrDefault(place.Parent) is null or { Kind: LocationKind.Region };

    /// <summary>The ways between places on the map, both directions; a way of a place inside another counts for the one containing it.</summary>
    private static Dictionary<string, List<Way>> Ways(Dictionary<string, ChartedPlace> byId, HashSet<string> charted)
    {
        string? Holder(string id)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (string? at = id; at is not null && seen.Add(at); at = byId.GetValueOrDefault(at)?.Parent)
                if (charted.Contains(at))
                    return at;
            return null;
        }
        var ways = charted.ToDictionary(id => id, _ => new List<Way>(), StringComparer.Ordinal);
        foreach (var place in byId.Values)
            foreach (var link in place.Links)
            {
                if (Holder(place.Id) is not { } from || Holder(link.To) is not { } to || from == to)
                    continue;
                double length = Length(Minutes(link.Travel));
                var heading = Heading(link.Travel);
                ways[from].Add(new Way(to, length, heading));
                ways[to].Add(new Way(from, length, heading is { } h ? (-h.X, -h.Y) : null));
            }
        return ways;
    }

    /// <summary>A way to <paramref name="To"/>, how long it should be drawn, and the side it leaves on when its text says.</summary>
    private readonly record struct Way(string To, double Length, (double X, double Y)? Heading);

    private static int? Minutes(string travel) => GameTime.Parse(travel, GameTime.TravelDayMinutes);

    private static double Length(int? minutes) =>
        minutes is not { } time ? DayLength / 2 : Math.Clamp(DayLength * Math.Sqrt(time / (double)GameTime.TravelDayMinutes), MinLength, MaxLength);

    /// <summary>The best spot around a drawn neighbor (or its region's places, or the drawing): the fewest contradictions with what is drawn.</summary>
    private static (double X, double Y) Spot(ChartedPlace place, Dictionary<string, ChartedPlace> byId, Dictionary<string, List<Way>> ways,
        Dictionary<string, (double X, double Y)> spots, bool bounded)
    {
        // A region is a name on the map, not a place in the way of others.
        var others = spots.Where(s => byId[s.Key].Kind != LocationKind.Region).ToList();
        var known = ways[place.Id].Where(w => spots.ContainsKey(w.To)).ToList();
        var region = others.Where(s => place.Parent is not null && byId[s.Key].Parent == place.Parent).Select(s => s.Value).ToList();
        (double X, double Y)? home = region.Count > 0 ? Middle(region)
            : place.Parent is { } parent && spots.TryGetValue(parent, out var named) ? named : null;

        List<((double X, double Y) From, double Length)> anchors = [.. known.Select(w => (spots[w.To], w.Length))];
        if (anchors.Count == 0)
        {
            if (others.Count == 0)
                return home ?? (MapPosition.Max / 2, MapPosition.Max / 2);
            // No way to anything drawn: beside its region, else beyond everything drawn.
            var center = home ?? Middle(others.Select(s => s.Value));
            double reach = home is null ? others.Max(s => Distance(center, s.Value)) + DayLength : region.Count > 0 ? DayLength : Apart;
            anchors.Add((center, reach));
        }

        var best = anchors[0].From;
        double lowest = double.MaxValue;
        foreach (var (from, length) in anchors)
            foreach (double stretch in (double[])[1, 1.3, 0.75, 1.7])
                for (int i = 0; i < Directions; i++)
                {
                    double angle = 2 * Math.PI * i / Directions;
                    (double X, double Y) at = (from.X + Math.Cos(angle) * length * stretch, from.Y + Math.Sin(angle) * length * stretch);
                    if (bounded && (at.X is < Edge or > MapPosition.Max - Edge || at.Y is < Edge or > MapPosition.Max - Edge))
                        continue;
                    double cost = Cost(place, at, known, others, ways, spots, home);
                    if (cost < lowest - 1e-9)
                        (lowest, best) = (cost, at);
                }
        // Everything around is off the drawing (a neighbor in its corner): as near as it gets.
        return bounded ? (Math.Clamp(best.X, Edge, MapPosition.Max - Edge), Math.Clamp(best.Y, Edge, MapPosition.Max - Edge)) : best;
    }

    private static double Cost(ChartedPlace place, (double X, double Y) at, List<Way> known, List<KeyValuePair<string, (double X, double Y)>> others,
        Dictionary<string, List<Way>> ways, Dictionary<string, (double X, double Y)> spots, (double X, double Y)? home)
    {
        double cost = 0;
        foreach (var way in known)
        {
            var to = spots[way.To];
            double distance = Distance(at, to);
            cost += 4 * Math.Pow((distance - way.Length) / way.Length, 2);
            // The way's text says on which side the other place is: 0 when it is there, 6 when it is at the opposite.
            if (way.Heading is { } heading && distance > 0)
                cost += 3 * (1 - ((to.X - at.X) * heading.X + (to.Y - at.Y) * heading.Y) / distance);
            foreach (var (one, its) in ways)
                foreach (var drawn in its)
                    if (string.CompareOrdinal(one, drawn.To) < 0 && one != way.To && drawn.To != way.To
                        && spots.TryGetValue(one, out var a) && spots.TryGetValue(drawn.To, out var b) && Cross(at, to, a, b))
                        cost += 2;
        }
        foreach (var other in others)
        {
            double distance = Distance(at, other.Value);
            if (distance < Apart)
                cost += 8 * (Apart - distance) / Apart;
            // A place no way leads to keeps some room, lest the map suggests one.
            else if (known.All(w => w.To != other.Key))
                cost += Apart / distance * 0.4;
        }
        return home is { } middle ? cost + Distance(at, middle) / MapPosition.Max : cost;
    }

    /// <summary>A map drawn freely, brought to the middle of the drawing: shrunk when it is too large, never stretched much.</summary>
    private static void Fit(Dictionary<string, (double X, double Y)> spots)
    {
        if (spots.Count == 0)
            return;
        double left = spots.Values.Min(s => s.X), right = spots.Values.Max(s => s.X), top = spots.Values.Min(s => s.Y), bottom = spots.Values.Max(s => s.Y);
        double scale = Math.Min(1.5, (MapPosition.Max - 2 * Edge) / Math.Max(1, Math.Max(right - left, bottom - top)));
        foreach (var (id, at) in spots.ToList())
            spots[id] = (MapPosition.Max / 2 + (at.X - (left + right) / 2) * scale, MapPosition.Max / 2 + (at.Y - (top + bottom) / 2) * scale);
    }

    /// <summary>A region without a position is named in the middle of what it contains (a region of regions: of those).</summary>
    private static void NameRegions(Dictionary<string, ChartedPlace> byId, Dictionary<string, (double X, double Y)> spots)
    {
        var regions = byId.Values.Where(p => p.Kind == LocationKind.Region && !spots.ContainsKey(p.Id)).ToList();
        for (bool named = true; named && regions.Count > 0;)
        {
            named = false;
            foreach (var region in regions.ToList())
            {
                var inside = byId.Values.Where(p => p.Parent == region.Id).ToList();
                // Wait for the regions it contains.
                if (inside.Any(p => regions.Contains(p) && p != region) || inside.Where(p => spots.ContainsKey(p.Id)).Select(p => spots[p.Id]).ToList() is not { Count: > 0 } held)
                    continue;
                spots[region.Id] = Middle(held);
                regions.Remove(region);
                named = true;
            }
        }
    }

    private static (double X, double Y) Middle(IEnumerable<(double X, double Y)> spots)
    {
        var all = spots.ToList();
        return (all.Average(s => s.X), all.Average(s => s.Y));
    }

    private static double Distance((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private static bool Cross((double X, double Y) a, (double X, double Y) b, (double X, double Y) c, (double X, double Y) d)
    {
        static double Side((double X, double Y) p, (double X, double Y) q, (double X, double Y) r) => (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X);
        return Side(a, b, c) * Side(a, b, d) < 0 && Side(c, d, a) * Side(c, d, b) < 0;
    }

    /// <summary>The compass direction a way's text names first ("a day's walk south-east", « vers l'est »), as a unit vector; null: none.</summary>
    private static (double X, double Y)? Heading(string travel)
    {
        if (HeadingPattern().Match(travel) is not { Success: true } match)
            return null;
        double x = 0, y = 0;
        var text = match.Value.ToLowerInvariant();
        if (text.Contains("nor", StringComparison.Ordinal))
            y = -1;
        else if (text.Contains("sou", StringComparison.Ordinal) || text.Contains("sud", StringComparison.Ordinal))
            y = 1;
        if (text.Contains("west", StringComparison.Ordinal) || text.Contains("ouest", StringComparison.Ordinal))
            x = -1;
        else if (text.Contains("est", StringComparison.Ordinal) || text.Contains("east", StringComparison.Ordinal))
            x = 1;
        double length = Math.Sqrt(x * x + y * y);
        return (x / length, y / length);
    }

    // French "est" alone is a verb ("la route est longue"): only "l'est" and "nord-est" are directions.
    [GeneratedRegex(@"\b(?:(?:north|south)[- ]?(?:east|west)|(?:nord|sud)[- ](?:est|ouest)|north|south|east|west|nord|sud|ouest|(?<=l['’])est)(?:wards?|ern)?\b", RegexOptions.IgnoreCase)]
    private static partial Regex HeadingPattern();
}
