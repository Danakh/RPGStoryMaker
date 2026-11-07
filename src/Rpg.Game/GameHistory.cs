using Rpg.Localization;

namespace Rpg.Game;

/// <summary>Rebuilds what the player saw during a game from its event log, to show a saved game again.</summary>
public static class GameHistory
{
    public static IReadOnlyList<GameOutput> Replay(GameSession session)
    {
        var outputs = new List<GameOutput>();
        foreach (var gameEvent in session.Log)
        {
            switch (gameEvent)
            {
                case PlayerActed acted:
                    outputs.Add(new(GameOutputKind.Player, LocalizedText.Invariant(acted.Text)));
                    break;
                case GmNarrated narrated:
                    outputs.Add(new(GameOutputKind.Narration, LocalizedText.Invariant(narrated.Narration)));
                    break;
                case ActionApplied applied:
                    outputs.Add(new(GameOutputKind.Note, applied.Note));
                    break;
                case ActionRejected rejected:
                    outputs.Add(new(GameOutputKind.Warning, rejected.Reason));
                    break;
                case RollResolved roll:
                    outputs.Add(new(GameOutputKind.Roll, roll.Detail));
                    break;
                case SceneEnded scene:
                    outputs.Add(new(GameOutputKind.Note, new($"Fin de la scène « {scene.Title} ».", $"End of scene \"{scene.Title}\".")));
                    break;
                case ChapterEnded chapter:
                    outputs.Add(new(GameOutputKind.Note, new($"Fin du chapitre « {chapter.Title} ».", $"End of chapter \"{chapter.Title}\".")));
                    break;
                case EncounterStarted started:
                    outputs.AddRange(started.Descriptions.Select(d => new GameOutput(GameOutputKind.Note, d)));
                    outputs.AddRange(started.Lines.Select(line => new GameOutput(GameOutputKind.Encounter, line)));
                    break;
                case EncounterActed acted:
                    // The command itself ("attack 1 2") is not shown: the encounter's lines describe what was done.
                    outputs.AddRange(acted.Lines.Select(line => new GameOutput(GameOutputKind.Encounter, line)));
                    break;
                case ChoicesMade made:
                    outputs.Add(new(GameOutputKind.Note, made.Note));
                    break;
                case CharacterCommanded commanded:
                    outputs.Add(new(GameOutputKind.Note, commanded.Note));
                    break;
                case ItemsFound found:
                    outputs.Add(new(GameOutputKind.Note, found.Note));
                    break;
                case InputDeferred deferred:
                    outputs.Add(new(GameOutputKind.Note, GameMaster.GmPrompts.Deferred(deferred.Remaining)));
                    break;
                // Requested rolls show up as pending or resolved; rejected GM answers and encounter reports are for the GM.
            }
        }
        return outputs;
    }
}
