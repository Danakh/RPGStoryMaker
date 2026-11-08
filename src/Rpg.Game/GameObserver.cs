using System.Collections.ObjectModel;

namespace Rpg.Game;

/// <summary>
/// Follows a turn while it is being played (e.g. to stream it to the web client). The final <see cref="TurnOutcome"/>
/// still holds every output: an observer only gets them earlier.
/// </summary>
public interface IGameObserver
{
    /// <summary>A piece of the GM's narration, as the model generates it.</summary>
    void NarrationDelta(string text);

    /// <summary>
    /// The narration streamed since the last <see cref="Output"/> is dropped: the answer was rejected and the GM is asked again.
    /// A kept narration always comes as a <see cref="GameOutputKind.Narration"/> output, which replaces the streamed text.
    /// </summary>
    void NarrationDiscarded();

    /// <summary>
    /// Like <see cref="NarrationDiscarded"/>, but the answer was rejected and the GM is asked again right away: its new
    /// narration often repeats the dropped one, so a display may keep showing the dropped text while the new one matches it.
    /// </summary>
    void NarrationRetried() => NarrationDiscarded();

    /// <summary>
    /// The answer being generated announced a roll or a fight before its narration: that narration will be dropped before
    /// the dice, so it is not streamed (a display may say that a roll is coming). Nothing by default.
    /// </summary>
    void NarrationWithheld() { }

    /// <summary>An output of the turn (narration, note, roll…), as soon as it is produced.</summary>
    void Output(GameOutput output);
}

/// <summary>The outputs of a turn, forwarded to the observer as they are added.</summary>
internal sealed class TurnOutputs(IGameObserver? observer) : Collection<GameOutput>
{
    protected override void InsertItem(int index, GameOutput item)
    {
        base.InsertItem(index, item);
        observer?.Output(item);
    }

    public void AddRange(IEnumerable<GameOutput> outputs)
    {
        foreach (var output in outputs)
            Add(output);
    }
}
