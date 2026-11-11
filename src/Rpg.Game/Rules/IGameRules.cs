using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Settings;
using Rpg.Localization;

namespace Rpg.Game.Rules;

/// <summary>
/// What a rule system contributes to the game master loop: rules guidance for the GM prompt, the system's own
/// GM actions (checks, items, experience…) and the player character. The generic engine (<see cref="GameEngine"/>)
/// handles the story, the world state and the GM conversation; everything mechanical is delegated here.
/// </summary>
public interface IGameRules
{
    /// <summary>Id of the <c>IRuleSystem</c> these rules belong to.</summary>
    string SystemId { get; }

    /// <summary>System name as shown to the GM, e.g. "SRD 5.2.1".</summary>
    LocalizedText Name { get; }

    /// <summary>Rules reminders for the GM prompt (difficulty scale, when to ask for which roll…).</summary>
    LocalizedText GmGuidelines { get; }

    /// <summary>
    /// Short system-specific reminder appended to the end of the conversation, after the generic one
    /// (small models follow recent instructions better). Empty by default.
    /// </summary>
    LocalizedText GmReminder => LocalizedText.Empty;

    /// <summary>
    /// GM actions provided by the system, described in <paramref name="language"/>
    /// (enum values of the parameters use the system's official terms in that language).
    /// </summary>
    IReadOnlyList<GmActionDefinition> Actions(Language language);

    /// <summary>
    /// Required fields the system adds to every GM answer (e.g. whether the character rests), in <paramref name="language"/>.
    /// Empty by default.
    /// </summary>
    IReadOnlyList<GmDecision> Decisions(Language language) => [];

    /// <summary>
    /// The travel paces the GM may choose for a journey (the travel action's "pace" parameter, offered when there are several),
    /// the first being the default. By default one: the durations written on the links, 8 hours a day.
    /// </summary>
    IReadOnlyList<TravelPace> TravelPaces => [TravelPace.Normal];

    /// <summary>Restores a player character saved with <see cref="IPlayerCharacter.Save"/>.</summary>
    IPlayerCharacter LoadCharacter(JsonElement state);

    /// <summary>The characters saved in <paramref name="systemSavesDirectory"/> ("&lt;saves&gt;/&lt;system id&gt;"), to start games.</summary>
    ICharacterStore Characters(string systemSavesDirectory);

    /// <summary>Written adventures shipped with the system (validated), to start a game with.</summary>
    IReadOnlyList<Adventure> Adventures => [];

    /// <summary>Worlds shipped with the system (validated). Players' own worlds are in their saves (<see cref="SettingLibrary"/>).</summary>
    IReadOnlyList<WorldDefinition> Worlds => [];

    /// <summary>Campaigns shipped with the system (validated), in its worlds, playing its adventures.</summary>
    IReadOnlyList<CampaignDefinition> Campaigns => [];

    /// <summary>
    /// For authors of worlds, campaigns and adventures (a chatbot given <see cref="Settings.ContentAuthoring.Prompt"/>): the
    /// system's part of the format, in its official terms — creatures with their strength, how to write a planned roll,
    /// distances, encounter balance. Empty by default.
    /// </summary>
    LocalizedText AuthoringGuide => LocalizedText.Empty;

    /// <summary>
    /// Error in the values of a planned roll of an adventure (<see cref="AdventureCheck.Roll"/>: unknown skill, DC out of range…),
    /// checked without a character. Null when valid or not checked.
    /// </summary>
    LocalizedText? ValidateRoll(GmAction roll) => null;

    /// <summary>
    /// Error in an action granted by a planned reward of an adventure (<see cref="AdventureReward.Grants"/>: an action that is
    /// not a reward, an amount out of range…), checked without a character. Null when valid or not checked.
    /// </summary>
    LocalizedText? ValidateReward(GmAction grant) => null;

    /// <summary>
    /// A system action written in the content, in words for the library (SRD: a hazard, "Danger : 1d6 contondants"); null when
    /// the system does not describe it.
    /// </summary>
    LocalizedText? DescribeAction(GmAction action) => null;

    /// <summary>
    /// Error in an action applied when a planned check fails (<see cref="AdventureCheck.OnFailure"/>: SRD, a hazard), checked
    /// without a character. Null when valid; by default no action is accepted.
    /// </summary>
    LocalizedText? ValidateConsequence(GmAction consequence) =>
        new($"Ce système ne prévoit pas de conséquence d'échec ({consequence.Type}).", $"This system has no consequence on failure ({consequence.Type}).");

    /// <summary>Error when an adventure's foe does not exist in this system (unknown creature, invalid distance). Null when valid.</summary>
    LocalizedText? ValidateFoe(AdventureFoe foe) => null;

    /// <summary>
    /// A foe of an adventure for the GM prompt, in the system's terms: name, strength and how to start the fight
    /// (e.g. the parameters of the system's combat action).
    /// </summary>
    LocalizedText DescribeFoe(AdventureFoe foe) => LocalizedText.Invariant($"{foe.Count} × {foe.Creature}");

    /// <summary>A creature of the system for the player reading content (name and strength, e.g. "Wolf (CR 1/4, 50 XP)"); its id by default.</summary>
    LocalizedText DescribeCreature(string creature) => LocalizedText.Invariant(creature);

    /// <summary>
    /// The system's GM action starting a fight against an adventure's foe (e.g. start_combat), with parameters in
    /// <paramref name="language"/>; null when the system cannot start one (the GM then handles the fight itself).
    /// </summary>
    /// <param name="name">
    /// Name of the NPC the foe is (<see cref="AdventureFoe.Npc"/>): the fight shows it, and reports it in
    /// <see cref="IEncounter.Defeated"/> when it kills the NPC.
    /// </param>
    /// <param name="surprise">Who the fight catches off guard (<see cref="AdventureProgress.FightSurprise"/>); null: nobody.</param>
    GmAction? FoeAction(AdventureFoe foe, Language language, string? name = null, Surprised? surprise = null) => null;

    /// <summary>
    /// A fight emitted by the GM (e.g. start_combat) against <paramref name="creature"/>, the creature of an NPC who is here:
    /// the actions that start it with one of those foes being that NPC (named <paramref name="name"/>, as with
    /// <see cref="FoeAction"/>, so that its death is recorded). Null when <paramref name="action"/> is not such a fight or
    /// already names its foes.
    /// </summary>
    IReadOnlyList<GmAction>? NameFoe(GmAction action, string creature, string name) => null;

    /// <summary>
    /// Ready-made tactics for the player character's companions (<see cref="Companion"/>), the first being the default;
    /// empty when the system has no companions.
    /// </summary>
    IReadOnlyList<CompanionTacticsOption> CompanionTactics => [];

    /// <summary>Error in a companion's tactics (a preset id or the system's own format), or null when valid.</summary>
    LocalizedText? ValidateTactics(string tactics) => CompanionTactics.Any(t => t.Id == tactics)
        ? null
        : LocalizedText.Create(l => l.Pick($"Tactique inconnue : « {tactics} ».", $"Unknown tactics: \"{tactics}\"."));
}

/// <summary>Ready-made tactics of a companion (<see cref="IGameRules.CompanionTactics"/>).</summary>
public sealed record CompanionTacticsOption(string Id, LocalizedText Name, LocalizedText Description);

/// <summary>
/// A companion of the player character: another character of the same rule system, with its own sheet, who goes along
/// with them and fights at their side, played by the system's tactics (no language model). Companions never decide for the
/// player; the GM may have them speak and act in the story.
/// </summary>
/// <param name="Id">Id of the companion in the game (a slug).</param>
/// <param name="Tactics">How it fights: a preset id of <see cref="IGameRules.CompanionTactics"/> or the system's own format; null: the default.</param>
public sealed record Companion(string Id, IPlayerCharacter Character, string? Tactics);

/// <summary>A saved character, as listed when starting a game.</summary>
/// <param name="Summary">One line, e.g. "Dwarf level 1 Fighter".</param>
/// <param name="Pregenerated">Shipped with the system, listed after the player's own characters; it cannot be changed nor deleted.</param>
public sealed record CharacterSummary(string Id, string Name, LocalizedText Summary, bool Pregenerated = false);

/// <summary>The character repository of a rule system, as seen by the generic applications (web, CLI <c>play</c>).</summary>
public interface ICharacterStore
{
    IReadOnlyList<CharacterSummary> List();

    /// <summary>A copy of a saved character for a new game (playing never changes the saved character). Throws <see cref="LocalizedException"/> when not found.</summary>
    IPlayerCharacter Load(string idOrName);

    /// <summary>Creates characters into this store, or null when the system has no creation for graphical interfaces.</summary>
    ICharacterCreator? Creator => null;

    /// <summary>
    /// Ids of the companions the system suggests for the character <paramref name="heroId"/> (tests and automatic games,
    /// <c>--companions auto</c>); empty by default.
    /// </summary>
    IReadOnlyList<string> SuggestedCompanions(string heroId) => [];
}

/// <summary>The player character of a game, owned by the rule system. Mutated only through GM actions and rolls.</summary>
public interface IPlayerCharacter
{
    string Name { get; }

    /// <summary>The character died: the game is over (<see cref="GameEngine.IsOver"/>).</summary>
    bool IsDead => false;

    /// <summary>The character's level, in systems that have levels (reports of automatic games); null by default.</summary>
    int? Level => null;

    /// <summary>Serialized state, stored in the game save.</summary>
    JsonElement Save();

    /// <summary>Compact character sheet for the GM prompt (and the player's "sheet" command).</summary>
    LocalizedText Describe();

    /// <summary>One line about the character (e.g. "Human Cleric level 1, 9/9 HP"), for the GM's view of a companion; the name by default.</summary>
    LocalizedText Summary => LocalizedText.Invariant(Name);

    /// <summary>
    /// The companions going along with the character, given by the engine after loading the game (the living ones of
    /// <see cref="GameSession.Companions"/>): the system makes them fight at the character's side and rest with them,
    /// and changes them in place (the engine saves them). Ignored by default (a system without companions).
    /// </summary>
    void JoinCompanions(IReadOnlyList<Companion> companions)
    {
    }

    /// <summary>
    /// Where the character is and how lit it is, told by the engine whenever it may have changed (loading, after the GM's
    /// actions, before prompts, rolls, commands and encounters). The system decides what the character sees (light sources,
    /// special senses) and what that changes. Returns a notice for the player and the GM when the change matters (e.g. "they
    /// take back the lamp set down", "they see nothing here"), shown when it follows a GM action; empty by default.
    /// </summary>
    LocalizedText Perceive(World.Surroundings surroundings) => LocalizedText.Empty;

    /// <summary>
    /// Inputs the system suggests to the player now (e.g. "I light my lamp" in a darkness they cannot see in), put before the
    /// GM's suggestions once the player may act. None by default.
    /// </summary>
    IReadOnlyList<LocalizedText> SuggestedInputs => [];

    /// <summary>
    /// A short note on the character's situation for the end of the GM conversation (e.g. "they see nothing: darkness"),
    /// where small models heed it; empty when there is nothing to stress. Empty by default.
    /// </summary>
    LocalizedText Situation => LocalizedText.Empty;

    /// <summary>Structured sheet for graphical interfaces.</summary>
    CharacterView View() => CharacterView.FromText(Describe());

    /// <summary>
    /// A command of the player on their character outside encounters, without the GM (e.g. "equip longsword", from the
    /// <see cref="SheetCommand"/>s of <see cref="View"/>). Returns what changed; throws <see cref="LocalizedException"/>
    /// when it is invalid (nothing changes).
    /// </summary>
    LocalizedText Command(string command) =>
        throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Commande inconnue : « {command} ».", $"Unknown command: \"{command}\".")));

    /// <summary>
    /// <see cref="Command(string)"/> with the game's dice, for commands that roll (e.g. drinking a healing potion). The
    /// engine calls this one; by default it ignores the dice.
    /// </summary>
    LocalizedText Command(string command, IRandomSource random) => Command(command);

    /// <summary>Checks a system action against the current state without applying it. Null when valid.</summary>
    LocalizedText? Validate(GmAction action);

    /// <summary>Applies a system action that <see cref="Validate"/> accepted.</summary>
    GmActionResult Apply(GmAction action);

    /// <summary>Rolls an action for which <see cref="Apply"/> returned <see cref="GmRollRequired"/>.</summary>
    GmRollResolution Roll(GmAction action, IRandomSource random);

    /// <summary>
    /// Starts the encounter requested by the actions of one GM answer for which <see cref="Apply"/> returned
    /// <see cref="GmEncounterRequired"/> (e.g. one action per group of enemies). The encounter updates this character when it ends.
    /// </summary>
    IEncounter StartEncounter(IReadOnlyList<GmAction> actions, IRandomSource random) =>
        throw new NotSupportedException("This rule system has no encounters.");

    /// <summary>
    /// Like <see cref="StartEncounter(IReadOnlyList{GmAction}, IRandomSource)"/>, just after an encounter the character lost:
    /// <paramref name="survivors"/> (<see cref="IEncounter.Survivors"/>) are the foes still standing, which the system may
    /// bring back into the new encounter instead of fresh foes. Null: a fresh encounter.
    /// </summary>
    IEncounter StartEncounter(IReadOnlyList<GmAction> actions, IRandomSource random, JsonElement? survivors) =>
        StartEncounter(actions, random);

    /// <summary>Restores an encounter saved with <see cref="IEncounter.Save"/>.</summary>
    IEncounter LoadEncounter(JsonElement state, IRandomSource random) =>
        throw new NotSupportedException("This rule system has no encounters.");

    /// <summary>
    /// Deterministic check of the GM's first answer to a player input: something the player clearly asked for (e.g. casting a
    /// spell the character knows) that the answer neither handles with <paramref name="actions"/> nor leaves for later in
    /// <paramref name="remaining"/>. Sent back once to the GM as a remark, which may keep its answer. Null when nothing is missing.
    /// </summary>
    /// <param name="actions">The answer's actions, including those the engine derives from it (planned checks and fights).</param>
    LocalizedText? MissedIntent(string playerInput, IReadOnlyList<GmAction> actions, IReadOnlyList<string> remaining) => null;

    /// <summary>
    /// The items the character carries (equipped or not), for the engine's checks of the GM's answers (an item the player puts
    /// down without the action that takes it away). Empty by default (a system without inventory).
    /// </summary>
    IReadOnlyList<LocalizedText> CarriedItems => [];

    /// <summary>
    /// Whether the character can hand over <paramref name="quantity"/> <paramref name="item"/> (the generic leave_item action:
    /// the item stays in the place). Null when it can; by default always (a system without inventory).
    /// </summary>
    LocalizedText? CanRelease(string item, int quantity) => null;

    /// <summary>Takes items accepted by <see cref="CanRelease"/> from the character; returns the item's name.</summary>
    LocalizedText Release(string item, int quantity) => LocalizedText.Invariant(item);

    /// <summary>Gives items to the character (the generic pick_up_item action); returns the item's name.</summary>
    LocalizedText Receive(string item, int quantity) => LocalizedText.Invariant(item);

    /// <summary>
    /// Time passes between two adventures of a campaign (days of travel and quiet): the system lets the character recover as
    /// its rules allow (SRD: a Long Rest). Returns what changed, for the player and the GM; null when nothing does (default).
    /// </summary>
    LocalizedText? Downtime() => null;

    /// <summary>
    /// The character (and the party) made <paramref name="journey"/> (the travel action): the system applies what it costs —
    /// SRD: a Long Rest each night on the way, Constitution saves for the hours of a forced march past 8 a day — and returns
    /// it for the player and the GM; empty when nothing (default). The engine then moves the clock (<see cref="TimePasses"/>).
    /// </summary>
    LocalizedText Travel(Journey journey, IRandomSource random) => LocalizedText.Empty;

    /// <summary>
    /// <paramref name="minutes"/> of game time went by (a scene, a rest, a journey; <see cref="World.GameTime"/>): effects
    /// lasting a number of minutes or hours are counted down, and those that run out end (the party's too). Returns what
    /// ended, for the player; empty when nothing did (default).
    /// </summary>
    /// <param name="uncertain">The rest of a scene's duration, given when it ends: an effect started since the previous call
    /// (cast during the scene, maybe just before it ended) ran for part of it only — the SRD counts half.</param>
    LocalizedText TimePasses(int minutes, bool uncertain = false) => LocalizedText.Empty;

    /// <summary>
    /// Choices the character still has to make in play (e.g. new spells after gaining a level), asked like a creation;
    /// null when there is none. Answered through <see cref="ICharacterChoices.Apply"/>, which changes the character.
    /// </summary>
    ICharacterChoices? PendingChoices => null;
}

/// <summary>
/// A mechanical sequence run by the rule system (a fight), during which the player's inputs are commands
/// handled by the system instead of messages to the GM. When it is over, its <see cref="Report"/> is sent to the GM, who narrates.
/// </summary>
/// <summary>A line of an encounter's log.</summary>
/// <param name="Highlight">
/// Set on decisive moments (killing blow, critical hit, character down…): a short statement the GM narrates
/// while the encounter goes on (see <see cref="GameEngineOptions.NarrateEncounterHighlights"/>).
/// </param>
public sealed record EncounterLine(LocalizedText Text, LocalizedText? Highlight = null);

public interface IEncounter
{
    bool IsOver { get; }

    /// <summary>What happened since the previous call (attacks, damage, the other side's turns…).</summary>
    IReadOnlyList<EncounterLine> TakeNewLines();

    /// <summary>Situation and options, shown before the player's command.</summary>
    LocalizedText Status { get; }

    /// <summary>List of the commands.</summary>
    LocalizedText Help { get; }

    /// <summary>Structured state and the commands available now, for graphical interfaces.</summary>
    EncounterView View => EncounterView.FromText(Status);

    /// <summary>Runs a player command. Returns false when the command only asked for help; throws <see cref="LocalizedException"/> when it is invalid.</summary>
    bool Act(string command);

    /// <summary>
    /// The command (for <see cref="Act"/>) that has the rule system play the character's current turn by itself (an automatic
    /// player, a "play this turn for me" button); null when the system cannot.
    /// </summary>
    string? AutoCommand => null;

    /// <summary>For the GM once the encounter is over: outcome, state of the participants, consequences.</summary>
    LocalizedText Report { get; }

    /// <summary>
    /// Once the encounter is over: the names of the named foes it killed (the NPCs given to <see cref="IGameRules.FoeAction"/>);
    /// the engine records their death in the world.
    /// </summary>
    IReadOnlyList<string> Defeated => [];

    /// <summary>
    /// Once the encounter is over, when the character lost it and is still alive: the foes left standing (with their wounds),
    /// in the system's own format. A fight the GM starts again in the same scene and place resumes against them
    /// (<see cref="IPlayerCharacter.StartEncounter(IReadOnlyList{GmAction}, IRandomSource, JsonElement?)"/>). Null otherwise.
    /// </summary>
    JsonElement? Survivors => null;

    /// <summary>Serialized state, stored in the game save while the encounter goes on.</summary>
    JsonElement Save();
}

/// <summary>One parameter of a GM action: its JSON schema (all parameters are required) and what it means.</summary>
public sealed record GmActionParameter(string Name, JsonObject Schema, LocalizedText Description);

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
public sealed record GmActionDefinition(string Type, LocalizedText Description, IReadOnlyList<GmActionParameter> Parameters, bool Declared = false,
    bool PlannedOnly = false, bool GrantsItem = false, bool CompanionsMayAct = false);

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

    /// <summary>Minutes of game time the action took (e.g. a rest), counted in the scene's duration; 0 by default.</summary>
    public int Elapsed { get; init; }
}

/// <summary>A quantity of an item, named in both languages (story items: the same name).</summary>
public sealed record ItemCount(LocalizedText Name, int Quantity);

/// <summary>The action needs a roll, which the player confirms before the engine resolves it with <see cref="IPlayerCharacter.Roll"/>.</summary>
/// <param name="Description">What is rolled, e.g. "Wisdom (Perception) check, DC 15".</param>
public sealed record GmRollRequired(LocalizedText Description) : GmActionResult;

public sealed record GmActionRejected(LocalizedText Reason) : GmActionResult;

/// <summary>The action starts an encounter (see <see cref="IPlayerCharacter.StartEncounter"/>), once every action of the answer is applied.</summary>
/// <param name="Description">What starts, e.g. "Fight: 2 × Goblin Warrior (near)".</param>
public sealed record GmEncounterRequired(LocalizedText Description) : GmActionResult;

/// <param name="Detail">Shown to the player: dice, modifiers, total, outcome.</param>
/// <param name="GmReport">Sent back to the GM: what was rolled and whether it succeeded.</param>
public sealed record GmRollResolution(LocalizedText Detail, LocalizedText GmReport, bool? Success)
{
    /// <summary>Minutes of game time the rolled action took (e.g. a Short Rest spending Hit Point Dice); 0 by default.</summary>
    public int Elapsed { get; init; }
}
