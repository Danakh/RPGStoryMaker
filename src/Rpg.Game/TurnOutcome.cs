using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game;

public enum GameOutputKind
{
    /// <summary>The GM's narration (written in the game's language).</summary>
    Narration,
    /// <summary>An effect applied by the engine (item gained, new place…).</summary>
    Note,
    /// <summary>A resolved roll, with dice and modifiers.</summary>
    Roll,
    /// <summary>Something went wrong but the game goes on (rejected action, GM answer not understood…).</summary>
    Warning,
    /// <summary>What happens in an encounter (attacks, damage…), resolved by the rule system.</summary>
    Encounter,
    /// <summary>The player's own input (only in <see cref="GameHistory"/>: the engine never outputs it).</summary>
    Player,
}

public sealed record GameOutput(GameOutputKind Kind, LocalizedText Text);

/// <summary>
/// What happened during one engine call. When <see cref="PendingRolls"/> is not empty, the player must confirm the rolls
/// (<see cref="GameEngine.RollAsync"/>) before acting again; when <see cref="InEncounter"/>, the player's inputs are
/// encounter commands (<see cref="GameEngine.ActAsync"/>).
/// </summary>
/// <param name="Remaining">What the GM left for later in the player's input, to offer again (empty while rolls are pending,
/// during an encounter or once the game is over).</param>
/// <param name="Suggestions">Short actions the GM suggests to the player (<see cref="GameEngineOptions.SuggestActions"/>), not
/// repeating <paramref name="Remaining"/>; empty when the player may not act freely.</param>
public sealed record TurnOutcome(IReadOnlyList<GameOutput> Outputs, IReadOnlyList<PendingRoll> PendingRolls, bool InEncounter = false,
    IReadOnlyList<string>? Remaining = null, IReadOnlyList<string>? Suggestions = null)
{
    /// <summary>What the player may pick next: what was left for later first, then the GM's suggestions.</summary>
    public IReadOnlyList<string> Choices => [.. Remaining ?? [], .. Suggestions ?? []];
}
