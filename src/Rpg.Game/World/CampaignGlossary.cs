using System.Text.RegularExpressions;
using Rpg.Game.GameMaster;
using Rpg.Game.Settings;
using Rpg.Localization;

namespace Rpg.Game.World;

/// <summary>
/// The campaign glossary: the places and NPCs the player character knows of, as the player sees them (no secret, nothing
/// the GM alone knows: no faction membership nor ties between NPCs, which content often keeps for the GM). Built from the world state: places visited or <see cref="Location.Known"/>, NPCs met or
/// <see cref="Npc.Known"/>. It starts with what the content lists as known (<see cref="SettingLayer.Known"/>,
/// <see cref="Adventures.Adventure.Known"/>) and grows through play: places reached, NPCs met, and the names the player
/// hears (<see cref="Learn"/>). Names and descriptions are in the game's language.
/// </summary>
public sealed record CampaignGlossary(IReadOnlyList<GlossaryPlace> Places, IReadOnlyList<GlossaryNpc> Npcs)
{
    /// <summary>Words of a name shorter than this are not enough to recognize it alone ("Pell" is, "Tom" is not).</summary>
    public const int MinDistinctiveWord = 4;

    /// <summary>The glossary of <paramref name="world"/>, sorted by name.</summary>
    public static CampaignGlossary Of(WorldState world)
    {
        var places = world.Locations.Where(p => p.InGlossary).ToList();
        var known = places.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        string? KnownPlace(string? id) => id is not null && known.Contains(id) ? world.LocationById(id)!.Name : null;
        List<string> FactsAbout(string subject) => [.. world.Facts.Where(f => f.Subjects.Contains(subject)).Select(f => f.Text)];

        var placeEntries = places
            .Select(p => new GlossaryPlace(
                p.Id, p.Name, p.Description, p.Kind, p.Visited, p.Id == world.CurrentLocationId, p.Destroyed,
                KnownPlace(p.ParentId),
                [.. world.Nearby(p).Where(n => known.Contains(n.Place.Id) && n.Place.ParentId != p.Id)
                    .Select(n => new GlossaryWay(n.Place.Name, string.IsNullOrEmpty(n.Travel) ? null : n.Travel))],
                [.. world.Locations.Where(c => c.ParentId == p.Id && known.Contains(c.Id)).Select(c => c.Name)],
                [.. world.Npcs.Where(n => n.Met && n.Status == NpcStatus.Alive && !n.Following && n.LocationId == p.Id).Select(n => n.Name)],
                FactsAbout(Fact.LocationSubject(p.Id))))
            .OrderBy(p => TextKeys.Normalize(p.Name), StringComparer.Ordinal)
            .ToList();
        var npcEntries = world.Npcs.Where(n => n.InGlossary)
            .Select(n => new GlossaryNpc(
                n.Id, n.Name, n.Description, n.Met, n.Met ? n.Attitude : null, n.Status, n.Following && n.Status == NpcStatus.Alive, n.Companion,
                n.Met && !n.Following ? KnownPlace(n.LocationId) : null,
                [.. n.Told.Select(t => t.Text)],
                FactsAbout(Fact.NpcSubject(n.Id))))
            .OrderBy(n => TextKeys.Normalize(n.Name), StringComparer.Ordinal)
            .ToList();
        return new CampaignGlossary(placeEntries, npcEntries);
    }

    /// <summary>
    /// Marks known the places and NPCs whose content id (<see cref="Location.SourceId"/>, <see cref="Npc.SourceId"/>) is in
    /// <paramref name="ids"/>: the knowledge a game starts with.
    /// </summary>
    public static void KnowAtStart(WorldState world, IEnumerable<string> ids)
    {
        var known = ids.ToHashSet(StringComparer.Ordinal);
        foreach (var place in world.Locations.Where(p => p.SourceId is { } id && known.Contains(id)))
            place.Known = true;
        foreach (var npc in world.Npcs.Where(n => n.SourceId is { } id && known.Contains(id)))
            npc.Known = true;
    }

    /// <summary>
    /// What the player heard (the narration, what an NPC told them): the places and NPCs of the world named there that
    /// were not in the glossary become known. A name counts when its words stand together in the text, starting with a
    /// capital letter ("le Moulin des Saules"), or when a word of it of <see cref="MinDistinctiveWord"/> letters or more,
    /// not a common word and found in no other name, stands there with a capital letter ("Roderic" for "Capitaine Roderic").
    /// A lowercase mention ("un vieux moulin") is not a name. Returns the names learned, in the order of the world.
    /// </summary>
    public static IReadOnlyList<string> Learn(WorldState world, string text)
    {
        var named = NamedIn(world, text, p => !p.InGlossary, n => !n.InGlossary);
        var learned = new List<string>();
        foreach (var place in named.Places)
        {
            place.Known = true;
            learned.Add(place.Name);
        }
        foreach (var npc in named.Npcs)
        {
            npc.Known = true;
            learned.Add(npc.Name);
        }
        return learned;
    }

    /// <summary>
    /// The places and NPCs of <paramref name="world"/> named in <paramref name="text"/> by the rule of <see cref="Learn"/> (a
    /// capitalized name, or a distinctive capitalized word of it), among those the filters keep, in the order of the world.
    /// Changes nothing.
    /// </summary>
    public static (IReadOnlyList<Location> Places, IReadOnlyList<Npc> Npcs) NamedIn(WorldState world, string? text,
        Func<Location, bool>? places = null, Func<Npc, bool>? npcs = null) => new Names(world).In(text, places, npcs);

    /// <summary>The names of a world, cut into words once to be looked for in several texts (<see cref="NamedIn"/>).</summary>
    internal sealed class Names(WorldState world)
    {
        private readonly List<(Location Place, List<string> Words)> _places = [.. world.Locations.Select(p => (p, WorldState.NameWords(p.Name).ToList()))];
        private readonly List<(Npc Npc, List<string> Words)> _npcs = [.. world.Npcs.Select(n => (n, WorldState.NameWords(n.Name).ToList()))];
        private Dictionary<string, int>? _owners;

        /// <summary>How many names hold each word: a word shared by two names tells neither apart.</summary>
        private Dictionary<string, int> Owners => _owners ??= _places.Select(p => p.Words).Concat(_npcs.Select(n => n.Words))
            .SelectMany(words => words.Distinct()).GroupBy(w => w, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

        public (IReadOnlyList<Location> Places, IReadOnlyList<Npc> Npcs) In(string? text, Func<Location, bool>? places = null, Func<Npc, bool>? npcs = null)
        {
            if (string.IsNullOrWhiteSpace(text))
                return ([], []);
            var tokens = Regex.Matches(text, @"[\p{L}\p{N}]+").Select(m => (Word: TextKeys.Normalize(m.Value), Capital: char.IsUpper(m.Value[0])))
                .Where(t => t.Word.Length > 0).ToList();
            var capitalized = tokens.Where(t => t.Capital).Select(t => t.Word).ToHashSet(StringComparer.Ordinal);
            if (capitalized.Count == 0)
                return ([], []);

            bool Named(List<string> words)
            {
                if (words.Count == 0)
                    return false;
                for (int start = 0; start + words.Count <= tokens.Count; start++)
                {
                    int same = 0;
                    while (same < words.Count && tokens[start + same].Word == words[same])
                        same++;
                    if (same < words.Count)
                        continue;
                    // The first word of the name that is not an article or a title must be written with a capital letter.
                    int first = words.FindIndex(w => !GmPrompts.CommonWords.Contains(w));
                    if (tokens[start + Math.Max(first, 0)].Capital)
                        return true;
                }
                return words.Any(w => w.Length >= MinDistinctiveWord && !w.All(char.IsAsciiDigit) && !GmPrompts.CommonWords.Contains(w)
                    && Owners.GetValueOrDefault(w) == 1 && capitalized.Contains(w));
            }

            return ([.. _places.Where(p => (places?.Invoke(p.Place) ?? true) && Named(p.Words)).Select(p => p.Place)],
                [.. _npcs.Where(n => (npcs?.Invoke(n.Npc) ?? true) && Named(n.Words)).Select(n => n.Npc)]);
        }
    }

    /// <summary>The note telling the player what entered the glossary.</summary>
    public static LocalizedText Note(IReadOnlyList<string> learned) =>
        new($"Glossaire de campagne : {string.Join(", ", learned)}", $"Campaign glossary: {string.Join(", ", learned)}");
}

/// <summary>A place of the campaign glossary.</summary>
/// <param name="Visited">The character has been there; false: they only know of it.</param>
/// <param name="Here">The character is there now.</param>
/// <param name="Within">The known place containing it.</param>
/// <param name="Ways">The known places reachable from it, with the travel when known.</param>
/// <param name="Contains">The known places inside it.</param>
/// <param name="Npcs">The NPCs met who were last seen there.</param>
/// <param name="Facts">Facts recorded about it during the game.</param>
public sealed record GlossaryPlace(string Id, string Name, string Description, LocationKind Kind, bool Visited, bool Here, bool Destroyed,
    string? Within, IReadOnlyList<GlossaryWay> Ways, IReadOnlyList<string> Contains, IReadOnlyList<string> Npcs, IReadOnlyList<string> Facts);

/// <param name="Travel">Travel time and means, null when unknown.</param>
public sealed record GlossaryWay(string Place, string? Travel);

/// <summary>An NPC of the campaign glossary.</summary>
/// <param name="Met">The character has met them; false: they only heard of them.</param>
/// <param name="Attitude">Toward the character, once met.</param>
/// <param name="WithCharacter">They go along with the character.</param>
/// <param name="SeenAt">The known place where the character last saw them.</param>
/// <param name="Told">What they told the character.</param>
/// <param name="Facts">Facts recorded about them during the game.</param>
public sealed record GlossaryNpc(string Id, string Name, string Description, bool Met, NpcAttitude? Attitude, NpcStatus Status, bool WithCharacter,
    bool Companion, string? SeenAt, IReadOnlyList<string> Told, IReadOnlyList<string> Facts);
