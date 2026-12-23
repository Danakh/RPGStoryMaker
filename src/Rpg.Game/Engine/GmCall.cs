using Rpg.AI;
using Rpg.Game.GameMaster;

namespace Rpg.Game;

/// <summary>
/// What a call to the GM is for: an ordinary turn, or one of the moments that matter, answered by the model of
/// <see cref="ModelRole.KeyMoments"/> (the GM's own when the player gave none).
/// </summary>
public enum GmTurnKind
{
    /// <summary>An everyday turn: exploration, dialogue, a check.</summary>
    Ordinary,
    /// <summary>The first answer of a scene: the opening of a game, of an adventure, of a scene or of a stay in town.</summary>
    SceneStart,
    /// <summary>A fight told: its opening, its decisive moments, its outcome.</summary>
    Fight,
    /// <summary>The final scene of an adventure and its conclusion, the hero's death.</summary>
    Ending,
}

/// <summary>What the GM is opening, if anything: its answer then carries the opening conditions (<see cref="OpeningConditions"/>).</summary>
internal enum Opening { None, NewGame, NextAdventure, Scene }

/// <summary>What the engine knows of a call to the GM beyond the story so far.</summary>
/// <param name="Kind">What the call is for, where the engine knows (a fight's outcome, a conclusion, a death); null: read from the
/// story (<see cref="Engine.GmDialogue"/>).</param>
/// <param name="FollowUp">How many answers the engine asked for in a row, without an input of the player, before this one
/// (<see cref="GameEngineOptions.MaxFollowUps"/>).</param>
internal readonly record struct GmCall(GmTurnKind? Kind = null, Opening Opening = Opening.None, int FollowUp = 0);
