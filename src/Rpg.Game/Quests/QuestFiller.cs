using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Quests;

/// <param name="World">The world as it stands in the game: who is alive, which ways are known.</param>
/// <param name="Settlement">Id of the settlement where the quest starts.</param>
/// <param name="Levels">Levels of the living party members, the hero first.</param>
/// <param name="Id">Id of the adventure to make.</param>
/// <param name="Played">Pool entries already used (<see cref="FilledQuest.Drawn"/>), passed over while others are left.</param>
/// <param name="Destination">A settlement to lead to; null: drawn among the nearest.</param>
public sealed record QuestRequest(ResolvedSetting Setting, WorldState World, string Settlement, IReadOnlyList<int> Levels, ulong Seed, string Id,
    IReadOnlyCollection<string>? Played = null, string? Destination = null);

/// <param name="Drawn">What the draw chose, "frame/pool/index", so that the next quest of the frame differs.</param>
public sealed record FilledQuest(Adventure Adventure, IReadOnlyList<string> Drawn);

/// <summary>Turns a <see cref="QuestFrame"/> into an adventure of the world, for a place and a party. The same request gives the same quest.</summary>
public static partial class QuestFiller
{
    /// <summary>The settlements a quest that travels may lead to are drawn among this many nearest.</summary>
    private const int NearestDestinations = 3;

    /// <summary>The settlement a place is (in), or null out of any.</summary>
    public static Location? SettlementOf(WorldState world, Location? place) =>
        place is null ? null : new[] { place }.Concat(world.Ancestors(place)).FirstOrDefault(l => l.Kind == LocationKind.Settlement);

    /// <summary>The quest, or null when the frame does not suit the place or the party (no road from there, level out of range).</summary>
    /// <exception cref="InvalidDataException">The frame gives an invalid adventure: an error of its content.</exception>
    public static FilledQuest? Fill(QuestFrame frame, IGameRules rules, QuestRequest request)
    {
        int level = (int)Math.Round(request.Levels.Average());
        if (rules.Quests is not { } quests || level < frame.MinLevel || level > frame.MaxLevel || request.World.LocationById(request.Settlement) is not { } start)
            return null;
        var random = new SeededRandomSource(request.Seed);
        var values = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
        PutPlace("start", start);
        string? terrain = Wilds(request.World, start);
        Location? destination = null;
        if (frame.Travels)
        {
            if (Destination(frame, request, start, random) is not { } way)
                return null;
            destination = way.Place;
            terrain = way.Terrain ?? terrain;
            PutPlace("destination", destination);
            values["travel"] = Text(Travel(way.Minutes));
        }

        var drawn = new List<string>();
        var entriesDrawn = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        var taken = request.World.Npcs.Select(n => n.Name).Concat(request.Setting.Npcs.SelectMany(n => new[] { n.Name.French, n.Name.English }))
            .Select(TextKeys.Normalize).ToHashSet(StringComparer.Ordinal);
        foreach (var (pool, entries) in frame.Pools.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var fit = entries.Index().Where(e => e.Item["terrains"] is not JsonArray lands || lands.Any(t => t!.GetValue<string>() == terrain)).ToList();
            // An entry written for the land says more than one for any land.
            if (fit.Any(e => e.Item["terrains"] is not null))
                fit = [.. fit.Where(e => e.Item["terrains"] is not null)];
            fit = Prefer(fit, e => e.Item["name"] is not { } name || !Names(name).Any(taken.Contains));
            fit = Prefer(fit, e => request.Played?.Contains(Key(pool, e.Index)) != true);
            var (index, entry) = fit[random.NextInt(0, fit.Count - 1)];
            drawn.Add(Key(pool, index));
            entriesDrawn[pool] = entry;
            foreach (var (name, value) in entry)
                if (name != "terrains")
                    values[$"{pool}.{name}"] = value!;
            if (entry["name"] is { } used)
                taken.UnionWith(Names(used));
        }

        var newcomers = new JsonArray();
        var cast = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (slot, person) in frame.People.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var home = person.At == QuestPlace.Start ? start : destination!;
            var known = request.Setting.Npcs.Where(n => !person.Newcomer && Suits(n, home, request.World) && !cast.Contains(n.Id)).ToList();
            if (known.Count > 0)
            {
                var npc = known[random.NextInt(0, known.Count - 1)];
                cast.Add(npc.Id);
                values[$"{slot}.id"] = npc.Id;
                values[$"{slot}.name"] = Text(npc.Name);
                var place = request.World.LocationById(request.World.Npcs.First(n => n.SourceId == npc.Id).LocationId)!;
                values[$"{slot}.place"] = place.Id;
                values[$"{slot}.placeName"] = Text(NameOf(place, request.Setting));
                continue;
            }
            foreach (var part in new[] { "id", "name", "description" })
                values[$"{slot}.{part}"] = values[$"{person.Pool}.{part}"].DeepClone();
            values[$"{slot}.place"] = home.Id;
            values[$"{slot}.placeName"] = Text(NameOf(home, request.Setting));
            newcomers.Add(new JsonObject
            {
                ["id"] = $"{{{slot}.id}}",
                ["name"] = $"{{{slot}.name}}",
                ["description"] = $"{{{slot}.description}}",
                ["attitude"] = "friendly",
            });
        }
        values["newcomers"] = newcomers;
        var fights = frame.Fights.Select(f => f.Pool is null ? f
            : f with { Leaders = Creatures(entriesDrawn[f.Pool], "leaders"), Troops = Creatures(entriesDrawn[f.Pool], "troops") }).ToList();
        foreach (var (name, value) in quests.Values(frame with { Fights = fights }, request.Levels, random))
            values[name] = value;

        var written = (JsonObject)Resolve(frame.Adventure, null, values, 0)!;
        OwnIds(written, request.Id);
        written["id"] = request.Id;
        written["world"] = request.Setting.World.Id;
        written["level"] = level;
        written["partySize"] = Math.Clamp(request.Levels.Count, 1, 1 + GameSession.MaxCompanions);
        var adventure = written.Deserialize<Adventure>(Adventure.JsonOptions)! with { Language = request.Setting.World.Language };
        if (adventure.Validate(rules, request.Setting) is { Count: > 0 } errors)
            throw new InvalidDataException($"Invalid quest from the frame \"{frame.Id}\":\n- " + string.Join("\n- ", errors));
        return new FilledQuest(adventure, drawn);

        string Key(string pool, int index) => $"{frame.Id}/{pool}/{index}";
        void PutPlace(string slot, Location place)
        {
            values[$"{slot}.id"] = place.Id;
            values[$"{slot}.name"] = Text(NameOf(place, request.Setting));
        }
    }

    /// <summary>
    /// The quest's own people get ids of their own: the frames all call theirs "quest-host", "quest-villain"… and a game plays
    /// several of them, whose people would be taken for one another once in the world (<see cref="Npc.SourceId"/>).
    /// </summary>
    private static void OwnIds(JsonObject written, string quest)
    {
        var own = (written["npcs"] as JsonArray ?? []).Select(n => n!["id"]!.GetValue<string>())
            .ToDictionary(id => id, id => $"{quest}-{(id.StartsWith("quest-", StringComparison.Ordinal) ? id["quest-".Length..] : id)}", StringComparer.Ordinal);
        Rename(written);

        void Rename(JsonNode? node)
        {
            if (node is JsonObject obj)
                foreach (var (name, value) in obj.ToList())
                {
                    if (New(value) is { } id)
                        obj[name] = id;
                    else
                        Rename(value);
                }
            else if (node is JsonArray array)
                for (int i = 0; i < array.Count; i++)
                {
                    if (New(array[i]) is { } id)
                        array[i] = id;
                    else
                        Rename(array[i]);
                }
        }

        string? New(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? own.GetValueOrDefault(text) : null;
    }

    private static IReadOnlyList<string> Creatures(JsonObject entry, string list) => [.. (entry[list] as JsonArray ?? []).Select(c => c!.GetValue<string>())];

    /// <summary>The land around a settlement, where a quest that does not travel goes: that of its ways out, roads and streets apart, else of what contains it.</summary>
    private static string? Wilds(WorldState world, Location start) =>
        world.Nearby(start).Select(n => world.TerrainBetween(start, n.Place)).Append(world.TerrainOf(world.LocationById(start.ParentId)))
            .FirstOrDefault(t => t is not (null or "road" or "urban" or "water"));

    private static List<T> Prefer<T>(List<T> all, Func<T, bool> preferred) => all.Where(preferred).ToList() is { Count: > 0 } kept ? kept : all;

    private static IEnumerable<string> Names(JsonNode name) => name is JsonObject text ? text.Select(t => TextKeys.Normalize(t.Value!.GetValue<string>())) : [];

    private static JsonObject Text(LocalizedText text) => new() { ["fr"] = text.French, ["en"] = text.English };

    /// <summary>The place's name in both languages when it is the setting's, else as the game has it.</summary>
    private static LocalizedText NameOf(Location place, ResolvedSetting setting) => setting.FindLocation(place.Id)?.Name ?? LocalizedText.Invariant(place.Name);

    /// <summary>Someone of the world who may give or receive a quest at <paramref name="home"/>: there, alive, well disposed, not of the party, and
    /// not a fighter: whoever has a creature's statistics needs nobody's help, and won the quest's fight in the characters' place.</summary>
    private static bool Suits(SettingNpc npc, Location home, WorldState world) =>
        world.Npcs.FirstOrDefault(n => n.SourceId == npc.Id) is { Status: NpcStatus.Alive, Following: false, Companion: false, Attitude: NpcAttitude.Friendly } live
        && npc.Recruit is null && npc.Creature is null && live.Creature is null
        && world.LocationById(live.LocationId) is { } place && SettlementOf(world, place)?.Id == home.Id;

    private static (Location Place, int Minutes, string? Terrain)? Destination(QuestFrame frame, QuestRequest request, Location start, IRandomSource random)
    {
        var world = request.World;
        var ways = new List<(Location Place, int Minutes, string? Terrain)>();
        foreach (var (id, stages) in world.Routes(start))
        {
            if (id == start.Id || world.LocationById(id) is not { Kind: LocationKind.Settlement } place || request.Setting.FindLocation(id) is null)
                continue;
            int minutes = 0, longest = -1;
            string? terrain = null;
            var from = start;
            bool open = true;
            foreach (var (stage, travel) in stages)
            {
                var land = world.TerrainBetween(from, stage);
                open &= land is null || !frame.AvoidTerrains.Contains(land);
                int time = GameTime.Parse(travel, GameTime.TravelDayMinutes) ?? 0;
                if (time > longest)
                    (longest, terrain) = (time, land);
                minutes += time;
                from = stage;
            }
            if (open && minutes > 0 && minutes <= frame.MaxDays * GameTime.TravelDayMinutes)
                ways.Add((place, minutes, terrain));
        }
        if (request.Destination is { } wanted)
            ways.RemoveAll(w => w.Place.Id != wanted);
        var nearest = ways.OrderBy(w => w.Minutes).ThenBy(w => w.Place.Id, StringComparer.Ordinal).Take(NearestDestinations).ToList();
        return nearest.Count == 0 ? null : nearest[random.NextInt(0, nearest.Count - 1)];
    }

    /// <summary>"half a day's road", "a day's road", "3 days' road".</summary>
    private static LocalizedText Travel(int minutes)
    {
        double days = (double)minutes / GameTime.TravelDayMinutes;
        if (days <= 0.75)
            return new("une demi-journée de route", "half a day's road");
        int whole = (int)Math.Round(days);
        return whole <= 1 ? new("une journée de route", "a day's road") : new($"{whole} jours de route", $"{whole} days' road");
    }

    /// <summary>A copy of <paramref name="node"/> with its slots filled; <paramref name="language"/> inside a text of that language (a text named elsewhere, such as a fight a reward avoids, is the English one).</summary>
    private static JsonNode? Resolve(JsonNode? node, Language? language, IReadOnlyDictionary<string, JsonNode> values, int depth)
    {
        if (depth > 24)
            throw new InvalidDataException("A quest frame's slots refer to each other in a loop.");
        switch (node)
        {
            case JsonObject item:
                var copy = new JsonObject();
                foreach (var (name, value) in item)
                    copy[name] = Resolve(value, name switch { "fr" => Language.French, "en" => Language.English, _ => language }, values, depth + 1);
                return copy;
            case JsonArray list:
                var items = new JsonArray();
                foreach (var entry in list)
                {
                    var filled = Resolve(entry, language, values, depth + 1);
                    if (entry is JsonValue && filled is JsonArray inner)
                        foreach (var one in inner.ToList())
                        {
                            inner.Remove(one);
                            items.Add(one);
                        }
                    else
                        items.Add(filled);
                }
                return items;
            case JsonValue single when single.TryGetValue(out string? text):
                if (language is null && Slot().Match(text) is { Success: true } whole && whole.Length == text.Length)
                    return Resolve(Value(whole.Groups["name"].Value), null, values, depth + 1);
                return Slot().Replace(text, m =>
                {
                    var name = m.Groups["name"].Value;
                    var value = Value(name);
                    if (value is JsonObject texts)
                        value = texts[(language ?? Language.English).Code()]
                            ?? throw new InvalidDataException($"The slot \"{name}\" is not a text.");
                    var said = Resolve(value, language, values, depth + 1)!.ToString();
                    return m.Groups["form"].Value switch { "de" => De(said), "a" => A(said), _ => said };
                });
            default:
                return node?.DeepClone();
        }

        JsonNode Value(string name) => values.TryGetValue(name, out var value) ? value : throw new InvalidDataException($"Unknown slot \"{name}\" in a quest frame.");
    }

    [GeneratedRegex(@"\{(?:(?<form>de|a):)?(?<name>[A-Za-z][A-Za-z0-9.-]*)\}")]
    private static partial Regex Slot();

    /// <summary>« de » before a French name: « d'Aerindor », « du Vieux Pont », « de la Chope ».</summary>
    internal static string De(string name) => Article(name) is var (article, rest) && article is not null
        ? article switch { "Le" => "du " + rest, "Les" => "des " + rest, "La" => "de la " + rest, _ => "de l'" + rest }
        : name.Length > 0 && "aeiou".Contains(char.ToLowerInvariant(name.Normalize(System.Text.NormalizationForm.FormD)[0])) ? "d'" + name : "de " + name;

    /// <summary>« à » before a French name: « à Brumelac », « au Vieux Pont ».</summary>
    internal static string A(string name) => Article(name) is var (article, rest) && article is not null
        ? article switch { "Le" => "au " + rest, "Les" => "aux " + rest, "La" => "à la " + rest, _ => "à l'" + rest }
        : "à " + name;

    private static (string? Article, string Bare) Article(string name)
    {
        foreach (var article in new[] { "Les", "Le", "La" })
            if (name.StartsWith(article + " ", StringComparison.OrdinalIgnoreCase))
                return (article, name[(article.Length + 1)..]);
        return name.StartsWith("L'", StringComparison.OrdinalIgnoreCase) || name.StartsWith("L’", StringComparison.OrdinalIgnoreCase) ? ("L'", name[2..]) : (null, name);
    }
}
