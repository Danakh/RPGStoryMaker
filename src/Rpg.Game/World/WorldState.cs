using System.Text.Json;
using Rpg.Localization;

namespace Rpg.Game.World;

/// <summary>
/// Structured state of the story world, maintained by the engine from the GM's actions and injected into every GM prompt.
/// Names and descriptions are written by the GM in the game's language.
/// </summary>
public sealed class WorldState
{
    public string? CurrentLocationId { get; set; }
    public List<Location> Locations { get; init; } = [];
    public List<Npc> Npcs { get; init; } = [];
    public List<Quest> Quests { get; init; } = [];
    public List<Faction> Factions { get; init; } = [];
    /// <summary>Established facts the GM must stay consistent with.</summary>
    public List<string> Facts { get; init; } = [];

    /// <summary>Deep copy (used to validate a batch of actions without touching the real state).</summary>
    public WorldState Clone() => JsonSerializer.Deserialize<WorldState>(JsonSerializer.Serialize(this))!;

    public Location? CurrentLocation => Locations.FirstOrDefault(l => l.Id == CurrentLocationId);

    public Location? LocationById(string? id) => id is null ? null : Locations.FirstOrDefault(l => l.Id == id);

    /// <summary>The places containing <paramref name="location"/>, from the closest one.</summary>
    public IEnumerable<Location> Ancestors(Location location)
    {
        var seen = new HashSet<string> { location.Id };
        for (var parent = LocationById(location.ParentId); parent is not null && seen.Add(parent.Id); parent = LocationById(parent.ParentId))
            yield return parent;
    }

    /// <summary>Places reachable from <paramref name="location"/> (links in both directions) and the places it contains, with the travel when known.</summary>
    public IEnumerable<(Location Place, string? Travel)> Nearby(Location location)
    {
        var seen = new HashSet<string> { location.Id };
        foreach (var link in location.Links)
        {
            if (LocationById(link.To) is { } other && seen.Add(other.Id))
                yield return (other, link.Travel);
        }
        foreach (var other in Locations)
        {
            if (other.Links.FirstOrDefault(k => k.To == location.Id) is { } back && seen.Add(other.Id))
                yield return (other, back.Travel);
        }
        foreach (var child in Locations.Where(c => c.ParentId == location.Id))
        {
            if (seen.Add(child.Id))
                yield return (child, null);
        }
    }

    public Location? FindLocation(string name) => Locations.FirstOrDefault(l => SameName(l.Name, name));

    public Npc? FindNpc(string name) => Npcs.FirstOrDefault(n => SameName(n.Name, name));

    public Quest? FindQuest(string title) => Quests.FirstOrDefault(q => SameName(q.Title, title));

    /// <summary>Names match regardless of case, accents, spaces and punctuation.</summary>
    public static bool SameName(string a, string b) => TextKeys.Normalize(a) == TextKeys.Normalize(b);

    /// <summary>
    /// The initial state of a game in <paramref name="setting"/>: its places, factions, NPCs (unmet) and facts in
    /// <paramref name="language"/>; the campaign's starting place is the current one.
    /// </summary>
    public static WorldState From(Settings.ResolvedSetting setting, Language language)
    {
        var world = new WorldState
        {
            Locations = [.. setting.Locations.Select(l => new Location
            {
                Id = l.Id,
                SourceId = l.Id,
                Name = l.Name[language],
                Description = l.Description[language],
                Kind = l.Kind,
                ParentId = l.Parent,
                Links = [.. l.Links.Select(k => new LocationLink(k.To, k.Travel[language]))],
                Secret = l.Secret?[language],
                Visited = false,
            })],
            Factions = [.. setting.Factions.Select(f => new Faction
            {
                Id = f.Id,
                SourceId = f.Id,
                Name = f.Name[language],
                Description = f.Description[language],
                Secret = f.Secret?[language],
            })],
            Npcs = [.. setting.Npcs.Select(n => new Npc
            {
                Id = n.Id,
                SourceId = n.Id,
                Name = n.Name[language],
                Description = n.Description[language],
                Attitude = n.Attitude,
                Status = n.Status,
                LocationId = n.Location,
                Factions = [.. n.Factions],
                Secret = n.Secret?[language],
                Creature = n.Creature,
                Met = false,
                Relations = [.. n.Relations.Select(r => new NpcRelation(r.Npc, r.Relation[language]))],
            })],
            Facts = [.. setting.Facts.Select(f => f[language])],
        };
        if (setting.Campaign?.Start is { } start && world.LocationById(start) is { } here)
        {
            world.CurrentLocationId = here.Id;
            here.Visited = true;
        }
        return world;
    }

    /// <summary>Unique id derived from a name.</summary>
    public static string NewId(string name, IEnumerable<string> existing)
    {
        var taken = existing.ToHashSet(StringComparer.Ordinal);
        var slug = TextKeys.Normalize(name);
        if (slug.Length == 0)
            slug = "x";
        var id = slug;
        for (int i = 2; taken.Contains(id); i++)
            id = $"{slug}-{i}";
        return id;
    }
}

public sealed class Location
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; set; }
    /// <summary>Id of the place in the world or campaign it comes from (<see cref="Settings.SettingLocation"/>); null when created during play.</summary>
    public string? SourceId { get; init; }
    public Settings.LocationKind Kind { get; set; }
    public string? ParentId { get; set; }
    public List<LocationLink> Links { get; init; } = [];
    /// <summary>For the GM only.</summary>
    public string? Secret { get; set; }
    /// <summary>The character has been there. Places of the world start unvisited.</summary>
    public bool Visited { get; set; } = true;
    /// <summary>The place was destroyed during the game (burnt, collapsed…): it remains, as ruins.</summary>
    public bool Destroyed { get; set; }
}

/// <param name="To">Id of the other place.</param>
/// <param name="Travel">Narrative travel time and means.</param>
public sealed record LocationLink(string To, string Travel);

public sealed class Faction
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; set; }
    public string? SourceId { get; init; }
    public string? Secret { get; set; }
}

/// <summary>Whether a nonplayer character is still part of the story.</summary>
public enum NpcStatus
{
    Alive,
    Dead,
    Missing,
}

/// <summary>Attitude of a nonplayer character toward the player character.</summary>
public enum NpcAttitude
{
    Friendly,
    Indifferent,
    Hostile,
}

public sealed class Npc
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; set; }
    public NpcAttitude Attitude { get; set; } = NpcAttitude.Indifferent;
    /// <summary>Where the NPC was last seen.</summary>
    public string? LocationId { get; set; }
    public List<string> Notes { get; init; } = [];
    /// <summary>Id of the NPC in the world or campaign it comes from (<see cref="Settings.SettingNpc"/>); null when created during play.</summary>
    public string? SourceId { get; init; }
    public NpcStatus Status { get; set; } = NpcStatus.Alive;
    /// <summary>The character has met the NPC. NPCs of the world start unmet; the GM's create_npc or update_npc introduces them.</summary>
    public bool Met { get; set; } = true;
    public List<string> Factions { get; init; } = [];
    /// <summary>For the GM only: what the NPC knows or hides.</summary>
    public string? Secret { get; set; }
    /// <summary>Id of a creature of the rule system giving the NPC's statistics.</summary>
    public string? Creature { get; set; }
    /// <summary>What the NPC knows (learned during the game), for the GM: they can only say what they know.</summary>
    public List<string> Knows { get; init; } = [];
    /// <summary>What the NPC told the player character, with when: they remember it and do not contradict it.</summary>
    public List<NpcTold> Told { get; init; } = [];
    /// <summary>How the NPC relates to other NPCs.</summary>
    public List<NpcRelation> Relations { get; init; } = [];
}

/// <summary>Something an NPC told the player character, in chapter <paramref name="Chapter"/>, scene <paramref name="Scene"/> (0: unknown).</summary>
public sealed record NpcTold(string Text, int Chapter = 0, int Scene = 0);

/// <param name="Npc">Id of the other NPC.</param>
/// <param name="Relation">What links them, from this NPC's side ("her brother", "owes him money").</param>
public sealed record NpcRelation(string Npc, string Relation);

public enum QuestStatus
{
    Active,
    Completed,
    Failed,
}

public sealed class Quest
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public QuestStatus Status { get; set; } = QuestStatus.Active;
    public List<string> Notes { get; init; } = [];
}
