using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Settings;
using Rpg.Localization;

namespace Rpg.Game.Rules;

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
    /// Once the encounter is over: the names of the followers (NPCs following the hero, <see cref="Follower"/>) who fought at
    /// the party's side and died; the engine records their death in the world.
    /// </summary>
    IReadOnlyList<string> FallenFollowers => [];

    /// <summary>
    /// Once the encounter is over: the creatures summoned during it that stay with the party afterwards (a spell without
    /// Concentration, SRD Find Steed); the engine makes them followers (<see cref="GmActionApplied.Summons"/>). None by default.
    /// </summary>
    IReadOnlyList<SummonedFollower> Summoned => [];

    /// <summary>
    /// Once the encounter is over, when the character lost it and is still alive: the foes left standing (with their wounds),
    /// in the system's own format. A fight the GM starts again in the same scene and place resumes against them
    /// (<see cref="IPartyRules.StartEncounter"/>). Null otherwise.
    /// </summary>
    JsonElement? Survivors => null;

    /// <summary>Serialized state, stored in the game save while the encounter goes on.</summary>
    JsonElement Save();
}
