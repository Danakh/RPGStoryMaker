using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game;

/// <summary>The solo oracle (<see cref="Oracle"/>): the engine answers the player's closed questions, the GM narrates with it.</summary>
public sealed partial class GameEngine
{
    /// <summary>
    /// Answers an oracle question of the player's input with the game's dice: the answer (and a random event on a double within
    /// the chaos factor) is shown, logged, recorded as a fact of the world and given to the GM as the truth to narrate.
    /// </summary>
    private void AnswerOracle(OracleQuestion question, TurnOutputs outputs)
    {
        int roll = _random.NextInt(1, 100);
        var answer = Oracle.Answer(question.Likelihood, roll);
        var drawn = Oracle.TriggersEvent(roll, Session.Story.Chaos) ? Oracle.DrawEvent(_random) : null;
        Session.Random = _random.GetState();

        var note = Oracle.Note(question.Likelihood, roll, answer);
        outputs.Add(new GameOutput(GameOutputKind.Roll, note));
        var eventNote = drawn is null ? null : Oracle.EventNote(drawn);
        if (eventNote is not null)
            outputs.Add(new GameOutput(GameOutputKind.Note, eventNote));
        Log(new OracleAnswered(question.Question, question.Likelihood, roll, answer, note) { RandomEvent = eventNote });

        var fact = Oracle.Fact(Language, question.Question, answer);
        if (!Session.World.Facts.Any(f => WorldState.SameName(f.Text, fact)))
            Session.World.Facts.Add(new Fact(fact, [], Session.Story.CurrentChapter.Number));
        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, Oracle.Instruction(Language, question, answer, drawn)));
    }

    /// <summary>
    /// Moves the chaos factor at the end of a scene (<see cref="Oracle.AdjustChaos"/>) from the rolls resolved since the
    /// previous scene ended. No die is rolled.
    /// </summary>
    private void AdjustChaos()
    {
        int successes = 0, failures = 0;
        for (int index = Session.Log.Count - 1; index >= 0 && Session.Log[index] is not (SceneEnded or ChapterEnded); index--)
            if (Session.Log[index] is RollResolved { Success: { } success })
            {
                if (success) successes++; else failures++;
            }
        Session.Story.Chaos = Oracle.AdjustChaos(Session.Story.Chaos, successes, failures);
    }
}
