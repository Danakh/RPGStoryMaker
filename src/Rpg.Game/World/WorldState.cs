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
    /// <summary>Established facts the GM must stay consistent with.</summary>
    public List<string> Facts { get; init; } = [];

    /// <summary>Deep copy (used to validate a batch of actions without touching the real state).</summary>
    public WorldState Clone() => JsonSerializer.Deserialize<WorldState>(JsonSerializer.Serialize(this))!;

    public Location? CurrentLocation => Locations.FirstOrDefault(l => l.Id == CurrentLocationId);

    public Location? FindLocation(string name) => Locations.FirstOrDefault(l => SameName(l.Name, name));

    public Npc? FindNpc(string name) => Npcs.FirstOrDefault(n => SameName(n.Name, name));

    public Quest? FindQuest(string title) => Quests.FirstOrDefault(q => SameName(q.Title, title));

    /// <summary>Names match regardless of case, accents, spaces and punctuation.</summary>
    public static bool SameName(string a, string b) => TextKeys.Normalize(a) == TextKeys.Normalize(b);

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
}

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
