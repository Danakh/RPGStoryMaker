using Rpg.Localization;

namespace Rpg.Game;

/// <summary>Rebuilds what the player saw during a game from its event log, to show a saved game again.</summary>
public static class GameHistory
{
    public static IReadOnlyList<GameOutput> Replay(GameSession session) => [.. ReplayEvents(session).Select(e => e.Output)];

    /// <summary>The same, each output with the event it comes from (its turn and game time).</summary>
    public static IReadOnlyList<(GameEvent Event, GameOutput Output)> ReplayEvents(GameSession session) => ReplayEvents(session.Log);

    /// <summary>The same for a part of the log.</summary>
    public static IReadOnlyList<(GameEvent Event, GameOutput Output)> ReplayEvents(IEnumerable<GameEvent> log)
    {
        var all = new List<(GameEvent, GameOutput)>();
        foreach (var gameEvent in log)
        {
            var outputs = new List<GameOutput>();
            switch (gameEvent)
            {
                case PlayerActed acted:
                    outputs.Add(new(GameOutputKind.Player, LocalizedText.Invariant(acted.Text)));
                    break;
                case GmNarrated narrated:
                    outputs.Add(new(GameOutputKind.Narration, LocalizedText.Invariant(narrated.Narration)));
                    break;
                case NarrationReplaced replaced:
                    // The narration it rewrites leaves what the player sees.
                    if (all.FindLastIndex(o => o.Item2.Kind == GameOutputKind.Narration) is var last and >= 0)
                        all.RemoveAt(last);
                    outputs.Add(new(GameOutputKind.Narration, LocalizedText.Invariant(replaced.Narration)));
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
                case ProgressForced forced:
                    outputs.Add(new(GameOutputKind.Note, forced.Note));
                    break;
                case ItemsFound found:
                    outputs.Add(new(GameOutputKind.Note, found.Note));
                    break;
                case OracleAnswered oracle:
                    outputs.Add(new(GameOutputKind.Roll, oracle.Note));
                    if (oracle.RandomEvent is { } drawn)
                        outputs.Add(new(GameOutputKind.Note, drawn));
                    break;
                case RandomEventDrawn drawnEvent:
                    outputs.Add(new(GameOutputKind.Note, drawnEvent.Note));
                    break;
                case AdventureFailed failed:
                    outputs.Add(new(GameOutputKind.Note, failed.Note));
                    break;
                case StoryEventBegun begun:
                    outputs.Add(new(GameOutputKind.Note, begun.Note));
                    break;
                case MemoryCorrected corrected:
                    outputs.Add(new(GameOutputKind.Note, corrected.Note));
                    break;
                case ReputationChanged reputation:
                    outputs.Add(new(GameOutputKind.Note, reputation.Note));
                    break;
                case HeroSpared spared:
                    outputs.Add(new(GameOutputKind.Note, spared.Note));
                    break;
                case NewsTold told:
                    outputs.Add(new(GameOutputKind.Note, told.Note));
                    break;
                case OptionChanged changed:
                    outputs.Add(new(GameOutputKind.Note, changed.Note));
                    break;
                case InputDeferred deferred:
                    outputs.Add(new(GameOutputKind.Note, GameMaster.GmPrompts.Deferred(deferred.Remaining)));
                    break;
                // Requested rolls show up as pending or resolved; rejected GM answers and encounter reports are for the GM.
            }
            all.AddRange(outputs.Select(o => (gameEvent, o)));
        }
        return all;
    }

    /// <summary>Scene summaries of the current chapter shown in a recap (the latest).</summary>
    public const int RecapScenes = 3;

    /// <summary>Ended chapters shown in a recap (the latest), after the chronicle of the older ones.</summary>
    public const int RecapChapters = 2;

    /// <summary>
    /// "Previously…": where a long game stands, for a player coming back to it — the chronicle and the last chapters'
    /// summaries, the last scenes of the current chapter, then the place, the time, the adventure scene and the open quests.
    /// Only what the player saw (summaries of what was played, known places and quests). Empty before the first scene ends.
    /// </summary>
    public static LocalizedText Recap(GameSession session) => LocalizedText.Create(l =>
    {
        var story = session.Story;
        var lines = new List<string>();
        var ended = story.Chapters.Where(c => c.IsEnded).ToList();
        var scenes = story.CurrentChapter.Scenes.Where(s => s.IsEnded).ToList();
        if (ended.Count == 0 && scenes.Count == 0)
            return "";
        if (story.Chronicle is { Length: > 0 } chronicle && ended.Count > RecapChapters)
            lines.Add(chronicle.Trim());
        foreach (var chapter in ended.TakeLast(RecapChapters))
            lines.Add($"{l.Pick("Chapitre", "Chapter")} {chapter.Number}{(chapter.Title is { Length: > 0 } title ? $" — {title}" : "")}{l.Pick(" : ", ": ")}{chapter.Summary!.Trim()}");
        if (scenes.Count > RecapScenes && story.CurrentChapter.Digest is { Length: > 0 } digest)
            lines.Add(digest.Trim());
        foreach (var scene in scenes.TakeLast(RecapScenes))
            lines.Add($"{l.Pick("Scène", "Scene")} {scene.Number}{(scene.Title is { Length: > 0 } title ? $" — {title}" : "")}{l.Pick(" : ", ": ")}{scene.Summary!.Trim()}");

        var now = new List<string> { l.Pick("Moment : ", "Time: ") + World.GameTime.Describe(story.Time)[l] };
        if (session.World.CurrentLocation is { } place)
            now.Add(l.Pick("Lieu : ", "Place: ") + place.Name);
        if (session.Adventure is { Completed: false } progress && session.Setting?.FindAdventure(progress.AdventureId) is { } adventure
            && adventure.FindScene(progress.SceneId) is { } current)
            now.Add(l.Pick($"Aventure : {adventure.Title[l]}, « {current.Title[l]} »", $"Adventure: {adventure.Title[l]}, \"{current.Title[l]}\""));
        var quests = session.World.Quests.Where(q => q.Status == World.QuestStatus.Active).Select(q => q.Title).ToList();
        if (quests.Count > 0)
            now.Add(l.Pick("Quêtes en cours : ", "Open quests: ") + string.Join(", ", quests));
        lines.Add(string.Join(l.Pick(" ; ", "; "), now) + ".");
        return string.Join("\n\n", lines);
    });
}
