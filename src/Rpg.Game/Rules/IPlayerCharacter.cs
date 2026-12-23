using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Settings;
using Rpg.Localization;

namespace Rpg.Game.Rules;

/// <summary>
/// One character sheet of a game — the player character or a companion (<see cref="PartyMember"/>) —, owned by the rule system.
/// Mutated only through GM actions, rolls and the player's commands. What concerns the party as a whole (what it sees, time,
/// travel, encounters) is asked of <see cref="IPartyRules"/>.
/// </summary>
public interface IPlayerCharacter
{
    string Name { get; }

    /// <summary>The character died: the game is over (<see cref="GameEngine.IsOver"/>).</summary>
    bool IsDead => false;

    /// <summary>The character's level, in systems that have levels (reports of automatic games); null by default.</summary>
    int? Level => null;

    /// <summary>Where the character comes from, chosen at creation (<see cref="HeroOrigin.Ask"/>); null when never asked.</summary>
    HeroOrigin? Origin => null;

    /// <summary>Serialized state, stored in the game save.</summary>
    JsonElement Save();

    /// <summary>Compact character sheet for the GM prompt (and the player's "sheet" command).</summary>
    LocalizedText Describe();

    /// <summary>One line about the character (e.g. "Human Cleric level 1, 9/9 HP"), for the GM's view of a companion; the name by default.</summary>
    LocalizedText Summary => LocalizedText.Invariant(Name);

    /// <summary>
    /// Who the character is, for a story told about them (<see cref="Story.StoryMaker"/>): no game figures (e.g. "Human, level 3
    /// Cleric"); <see cref="Summary"/> by default.
    /// </summary>
    LocalizedText Portrait => Summary;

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
    /// Choices the character still has to make in play (e.g. new spells after gaining a level), asked like a creation;
    /// null when there is none. Answered through <see cref="ICharacterChoices.Apply"/>, which changes the character.
    /// </summary>
    ICharacterChoices? PendingChoices => null;
}
