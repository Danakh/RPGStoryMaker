using Rpg.Game.AutoPlay;
using Rpg.Game.Rules;

namespace Rpg.Game.Evaluation;

/// <summary>
/// Plays the inputs of a <see cref="BenchCase"/> in order, whatever the GM answers; <see cref="BenchCase.Follow"/> asks
/// <paramref name="fallback"/> instead. Rolls, fights and pending choices stay automatic (<see cref="AutoPlayer"/>). The next
/// input is the one after the inputs already in the game's log, so a turn replayed after a model failure sends the same.
/// </summary>
public sealed class ReplayPolicy(BenchCase bench, IAutoPlayerPolicy fallback) : IAutoPlayerPolicy
{
    /// <summary>Source of the inputs taken from the case (<see cref="AutoPlayInputRecord.Source"/>).</summary>
    public const string Source = "bench";

    /// <summary>Inputs of the case still to send in this game.</summary>
    public static int Left(BenchCase bench, GameSession session) => Math.Max(0, bench.Inputs.Count - session.Log.OfType<PlayerActed>().Count());

    public Task<AutoPlayerInput?> ChooseInputAsync(GameEngine engine, CancellationToken cancellationToken = default)
    {
        int sent = engine.Session.Log.OfType<PlayerActed>().Count();
        if (sent >= bench.Inputs.Count || bench.Inputs[sent] == BenchCase.Follow)
            return fallback.ChooseInputAsync(engine, cancellationToken);
        return Task.FromResult<AutoPlayerInput?>(new AutoPlayerInput(bench.Inputs[sent], Source));
    }

    public IReadOnlyList<IReadOnlyList<string>>? AnswerChoices(GameEngine engine, ICharacterChoices choices) => fallback.AnswerChoices(engine, choices);
}
