using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Settings;
using Rpg.Localization;

namespace Rpg.Game.Rules;

/// <summary>One parameter of a GM action: its JSON schema (all parameters are required) and what it means.</summary>
/// <param name="Optional">Written content (an adventure's planned rolls, consequences and grants) may leave it out; the GM's
/// answers still give it (the schema requires every parameter).</param>
public sealed record GmActionParameter(string Name, JsonObject Schema, LocalizedText Description, bool Optional = false);

/// <summary>An action the GM may emit in the "actions" array of its answer.</summary>
/// <param name="Declared">Something the character does as the player declares it (e.g. casting a spell): applied even when the
/// same answer requests a roll or starts a fight during an adventure, whereas other system actions (rewards…) wait for the result.</param>
/// <param name="PlannedOnly">
/// During an adventure with planned rewards (<see cref="AdventureReward"/>), the GM may not emit this action itself: it only
/// comes from the planned rewards (and the engine), e.g. the SRD's award_xp.
/// </param>
/// <param name="GrantsItem">The action gives the character the item named by its "item" parameter (e.g. the SRD's give_item).</param>
/// <param name="CompanionsMayAct">
/// A companion may do it instead of the character (a check, a spell, an item…): in a game with companions the engine adds the
/// required parameter <see cref="GmAction.ActorParameter"/> (who acts) and has the action validated, applied and rolled by
/// that companion's character, with their own abilities.
/// </param>
/// <param name="GroupMayAct">
/// With <paramref name="CompanionsMayAct"/>, the whole party may do it together (a group check): the actor parameter also
/// offers <see cref="Party.GroupName"/>, and the action goes to the hero, whose rule system lets every member take part.
/// </param>
/// <param name="Peaceful">
/// Only done in peace (e.g. the SRD's rest): an answer applying it while a hostile creature is here is sent back once
/// (net <see cref="GmAnswerRejected.PeacefulNearFoe"/>).
/// </param>
public sealed record GmActionDefinition(string Type, LocalizedText Description, IReadOnlyList<GmActionParameter> Parameters, bool Declared = false,
    bool PlannedOnly = false, bool GrantsItem = false, bool CompanionsMayAct = false, bool GroupMayAct = false, bool Peaceful = false);

/// <summary>Helpers to write parameter schemas.</summary>
public static class GmSchema
{
    public static JsonObject String() => new() { ["type"] = "string" };

    public static JsonObject Integer(int minimum, int maximum) =>
        new() { ["type"] = "integer", ["minimum"] = minimum, ["maximum"] = maximum };

    public static JsonObject Enum(IEnumerable<string> values) =>
        new() { ["type"] = "string", ["enum"] = new JsonArray(values.Distinct().Select(v => (JsonNode)JsonValue.Create(v)!).ToArray()) };
}

/// <summary>An action emitted by the GM: its type and the whole JSON object (including "type").</summary>
public sealed record GmAction(string Type, JsonElement Arguments)
{
    /// <summary>Parameter naming who does an action a companion may do (<see cref="GmActionDefinition.CompanionsMayAct"/>).</summary>
    public const string ActorParameter = "by";

    public static GmAction Create(string type, object arguments)
    {
        var node = JsonSerializer.SerializeToNode(arguments)?.AsObject() ?? [];
        node["type"] = type;
        return new GmAction(type, JsonSerializer.SerializeToElement(node));
    }

    public string? GetString(string name) =>
        Arguments.ValueKind == JsonValueKind.Object && Arguments.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    public int? GetInt(string name) =>
        Arguments.ValueKind == JsonValueKind.Object && Arguments.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number
            : null;

    /// <summary>Non-blank string parameter, trimmed; null if missing or blank.</summary>
    public string? GetText(string name) => GetString(name) is { } text && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;
}

public abstract record GmActionResult;

/// <param name="Note">Shown to the player, e.g. "Item gained: Rope". <see cref="LocalizedText.Empty"/> when nothing changed (nothing is shown or reported).</param>
/// <param name="GmReport">Sent back to the GM; defaults to <paramref name="Note"/>.</param>
/// <param name="NeedsFollowUp">The GM must react right away (e.g. a feature the engine does not handle yet).</param>
public sealed record GmActionApplied(LocalizedText Note, LocalizedText? GmReport = null, bool NeedsFollowUp = false) : GmActionResult
{
    /// <summary>
    /// Items the action gave the character (e.g. the SRD's give_item): the engine takes them out of the current place when
    /// they were left there (<see cref="World.Location.Items"/>), so that an item is never in two places.
    /// </summary>
    public IReadOnlyList<ItemCount> ItemsGained { get; init; } = [];

    /// <summary>A creature the action summons to follow the party (<see cref="SummonedFollower"/>); null: none.</summary>
    public SummonedFollower? Summons { get; init; }

    /// <summary>Minutes of game time the action took (e.g. a rest), counted in the scene's duration; 0 by default.</summary>
    public int Elapsed { get; init; }

    /// <summary>
    /// The action was a night's sleep of <see cref="Elapsed"/> minutes at least: begun by day, it lasts until the next dawn
    /// (<see cref="World.GameTime.NightMinutes"/>), and the engine says when the party wakes.
    /// </summary>
    public bool UntilMorning { get; init; }
}

/// <summary>A quantity of an item, named in both languages (story items: the same name).</summary>
public sealed record ItemCount(LocalizedText Name, int Quantity)
{
    /// <summary>
    /// The same items as the GM named them, when that name counts otherwise ("Ration (3 jours)" ×1 for "Rations" ×3): a place
    /// may hold them under it. Null when the name is the item's.
    /// </summary>
    public ItemCount? Told { get; init; }
}

/// <summary>
/// A creature an action summons to follow the party (SRD: Find Steed's steed): the engine makes it an NPC of the world who
/// follows the hero with <paramref name="Creature"/> — a follower who fights at the party's side —, replacing the one the same
/// <paramref name="Key"/> summoned before.
/// </summary>
/// <param name="Key">What summoned it, the same for its replacement ("find-steed:thorin").</param>
public sealed record SummonedFollower(string Key, LocalizedText Name, LocalizedText Description, string Creature);

/// <summary>The action needs a roll, which the player confirms before the engine resolves it with <see cref="IPlayerCharacter.Roll"/>.</summary>
/// <param name="Description">What is rolled, e.g. "Wisdom (Perception) check, DC 15".</param>
public sealed record GmRollRequired(LocalizedText Description) : GmActionResult;

public sealed record GmActionRejected(LocalizedText Reason) : GmActionResult;

/// <summary>The action starts an encounter (see <see cref="IPartyRules.StartEncounter"/>), once every action of the answer is applied.</summary>
/// <param name="Description">What starts, e.g. "Fight: 2 × Goblin Warrior (near)".</param>
public sealed record GmEncounterRequired(LocalizedText Description) : GmActionResult;

/// <param name="Detail">Shown to the player: dice, modifiers, total, outcome.</param>
/// <param name="GmReport">Sent back to the GM: what was rolled and whether it succeeded.</param>
public sealed record GmRollResolution(LocalizedText Detail, LocalizedText GmReport, bool? Success)
{
    /// <summary>Minutes of game time the rolled action took (e.g. a Short Rest spending Hit Point Dice); 0 by default.</summary>
    public int Elapsed { get; init; }

    /// <summary>
    /// The system holds this result until the player decides something about it (<see cref="IPlayerCharacter.PendingChoices"/>:
    /// SRD, reroll a failed check with Heroic Inspiration): it is shown but not sent to the GM, the roll stays pending, and
    /// the next <see cref="GameEngine.RollAsync"/> asks the system for it again — then final.
    /// </summary>
    public bool Held { get; init; }
}
