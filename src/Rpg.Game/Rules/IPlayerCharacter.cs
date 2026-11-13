using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Settings;
using Rpg.Localization;

namespace Rpg.Game.Rules;

/// <summary>
/// A companion of the player character: another character of the same rule system, with its own sheet, who goes along
/// with them and fights at their side, played by the system's tactics (no language model). Companions never decide for the
/// player; the GM may have them speak and act in the story.
/// </summary>
/// <param name="Id">Id of the companion in the game (a slug).</param>
/// <param name="Tactics">How it fights: a preset id of <see cref="IGameRules.CompanionTactics"/> or the system's own format; null: the default.</param>
public sealed record Companion(string Id, IPlayerCharacter Character, string? Tactics);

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
    /// What happens on the way of <paramref name="journey"/>, asked before the party sets out: the system draws it stage by
    /// stage from the land crossed (<see cref="JourneyStage.Terrain"/>; SRD: a table per terrain) and stops at the first
    /// encounter — the journey ends at that stage and the fight starts. None by default.
    /// </summary>
    IReadOnlyList<TravelEvent> TravelEvents(Journey journey, IRandomSource random) => [];

    /// <summary>
    /// Travel paces this character's party adds to the system's (<see cref="IGameRules.TravelPaces"/>): ways of travelling
    /// of its own (a vehicle that sets its own speed). None by default.
    /// </summary>
    IReadOnlyList<TravelPace> TravelPaces => [];

    /// <summary>
    /// <paramref name="pace"/> as the party goes, asked when a journey is planned: what it rides changes it (SRD: every member
    /// mounted → <see cref="TravelPace.GallopMinutes"/>). The pace unchanged by default.
    /// </summary>
    TravelPace Ride(TravelPace pace) => pace;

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
