using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.Core.Dice;

namespace Rpg.Game.Quests;

/// <summary>
/// A generic quest, tied to no town and no level: a written adventure with slots. <see cref="QuestFiller"/> fills them (places
/// and people of the world, foes, difficulties and rewards for the party) and gives an ordinary <see cref="Adventures.Adventure"/>.
/// Frames are content of a rule system (<see cref="IQuestRules.Frames"/>).
/// </summary>
/// <remarks>
/// A slot is written <c>{name}</c> in any string of <see cref="Adventure"/>, of the pools and of the values themselves. A string
/// that is only a slot takes the value whole (a number, a list of foes…; a list inside a list is merged into it). In French,
/// <c>{de:name}</c> and <c>{a:name}</c> write the preposition before a name (« d'Aerindor », « au Gué »).
/// Slots of the core: <c>start</c>, <c>destination</c> (<c>.id</c>, <c>.name</c>), <c>travel</c>, each person's <c>.id</c>, <c>.name</c>,
/// <c>.place</c>, <c>.placeName</c>, and each pool's values (<c>pool.value</c>). The rule system adds its own (<see cref="IQuestRules.Values"/>).
/// </remarks>
public sealed record QuestFrame
{
    public required string Id { get; init; }
    public int MinLevel { get; init; } = 1;
    public int MaxLevel { get; init; } = 20;
    /// <summary>The quest leads to another settlement by a known way; false: it stays around the one where it starts.</summary>
    public bool Travels { get; init; }
    /// <summary>Lands the way may not cross (a cart does not go by sea).</summary>
    public IReadOnlyList<string> AvoidTerrains { get; init; } = [];
    /// <summary>Days on the road at most, when the quest <see cref="Travels"/>.</summary>
    public int MaxDays { get; init; } = 6;
    /// <summary>People the quest needs, by slot name: someone of the world who suits, else someone of a pool.</summary>
    public IReadOnlyDictionary<string, QuestPerson> People { get; init; } = new Dictionary<string, QuestPerson>();
    /// <summary>
    /// What changes from one quest of this frame to another (the twist, the cargo, the names…): one entry of each pool is drawn, and
    /// its values fill the slots <c>pool.value</c>. An entry may keep to some lands (<c>"terrains"</c>); one with a <c>"name"</c>
    /// already borne in the world is passed over.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<JsonObject>> Pools { get; init; } = new Dictionary<string, IReadOnlyList<JsonObject>>();
    /// <summary>The planned fights, sized by the rule system for the party.</summary>
    public IReadOnlyList<QuestFight> Fights { get; init; } = [];
    /// <summary>The adventure with its slots, in the format of <see cref="Adventures.Adventure"/>, without id, world, level nor party size.</summary>
    public required JsonObject Adventure { get; init; }

    /// <summary>Errors of the frame itself (developer-facing); what it gives once filled is checked as an adventure.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (!Settings.SettingIds.IsSlug(Id))
            errors.Add($"Quest frame id \"{Id}\" must be a lowercase slug.");
        if (MinLevel < 1 || MaxLevel > 20 || MinLevel > MaxLevel)
            errors.Add($"{Id}: levels {MinLevel} to {MaxLevel} are not a range within 1 to 20.");
        foreach (var (name, entries) in Pools)
            if (!entries.Any(e => e["terrains"] is null))
                errors.Add($"{Id}: the pool \"{name}\" needs an entry for any land.");
        foreach (var fight in Fights)
            if (fight.Pool is null ? fight.Leaders is not { Count: > 0 } : !Pools.TryGetValue(fight.Pool, out var foes) || foes.Any(e => e["leaders"] is not JsonArray { Count: > 0 }))
                errors.Add($"{Id}: the fight \"{fight.Id}\" has no leader.");
        foreach (var (name, person) in People)
        {
            if (!Pools.ContainsKey(person.Pool))
                errors.Add($"{Id}: \"{name}\" is taken from the unknown pool \"{person.Pool}\".");
            if (person.At == QuestPlace.Destination && !Travels)
                errors.Add($"{Id}: \"{name}\" is at the destination of a quest that does not travel.");
        }
        return errors;
    }
}

public enum QuestPlace
{
    Start,
    Destination,
}

/// <param name="At">The settlement the person lives in.</param>
/// <param name="Pool">Who they are when nobody of the world suits: a pool whose entries have an <c>id</c>, a <c>name</c> and a <c>description</c>.</param>
/// <param name="Newcomer">Always someone of the pool: the frame says things of them (a fraud, an office held) that nobody of the world should inherit.</param>
public sealed record QuestPerson(QuestPlace At, string Pool, bool Newcomer = false);

/// <summary>A planned fight of a frame: whom it may set against the party; how many and which is the rule system's to say.</summary>
/// <param name="Strength">"low", "moderate" or "high", for the party.</param>
/// <param name="Leaders">Creatures one of which leads (count 1).</param>
/// <param name="Troops">Creatures one kind of which follows the leader, when the party is a match for them.</param>
/// <param name="Npc">Id of the adventure's NPC the leader is; null: nobody in particular.</param>
/// <param name="Pool">The pool whose drawn entry gives <c>leaders</c> and <c>troops</c> instead (another kind of beast each time).</param>
public sealed record QuestFight(string Id, string Strength, IReadOnlyList<string>? Leaders = null, IReadOnlyList<string>? Troops = null, string? Npc = null, string? Distance = null, string? Pool = null);

/// <summary>What a rule system brings to the generic quests: its frames, and the figures that fit a party.</summary>
public interface IQuestRules
{
    IReadOnlyList<QuestFrame> Frames { get; }

    /// <summary>
    /// The system's slots for a party of these levels (difficulties, foes, rewards), by name: a bilingual text
    /// <c>{ "fr", "en" }</c>, a number, a string or a list.
    /// </summary>
    IReadOnlyDictionary<string, JsonNode> Values(QuestFrame frame, IReadOnlyList<int> levels, IRandomSource random);

    /// <summary>What a quest written for one game may contain; null: this system has none.</summary>
    ITailoredQuestRules? Tailored => null;
}
