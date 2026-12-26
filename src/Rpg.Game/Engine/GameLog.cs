namespace Rpg.Game.Engine;

/// <summary>What happened since a moment of the game, read in its event log, oldest first; the whole log when that moment never came.</summary>
internal static class GameLog
{
    /// <summary>What was logged after the latest event <paramref name="moment"/> matches.</summary>
    public static IReadOnlyList<GameEvent> Since(this List<GameEvent> log, Predicate<GameEvent> moment)
    {
        int next = log.FindLastIndex(moment) + 1;
        return log.GetRange(next, log.Count - next);
    }

    /// <summary>Since the player's latest input.</summary>
    public static IReadOnlyList<GameEvent> SinceInput(this List<GameEvent> log) => log.Since(e => e is PlayerActed);

    /// <summary>Since the current scene began, whether the story or the adventure moved to it.</summary>
    public static IReadOnlyList<GameEvent> SinceScene(this List<GameEvent> log) => log.Since(e => e is SceneEnded or ChapterEnded or AdventureSceneStarted);

    /// <summary>Since the adventure's current scene started; its first one starts with the adventure.</summary>
    public static IReadOnlyList<GameEvent> SinceAdventureScene(this List<GameEvent> log) => log.Since(e => e is AdventureSceneStarted or AdventureStarted);

    /// <summary>Since the current adventure started.</summary>
    public static IReadOnlyList<GameEvent> SinceAdventure(this List<GameEvent> log) => log.Since(e => e is AdventureStarted);

    /// <summary>Since the latest adventure was over.</summary>
    public static IReadOnlyList<GameEvent> SinceAdventureEnd(this List<GameEvent> log) => log.Since(e => e is AdventureCompleted or AdventureFailed);

    /// <summary>Since the character came back to the town of the open world.</summary>
    public static IReadOnlyList<GameEvent> SinceTown(this List<GameEvent> log) => log.Since(e => e is TownStarted);
}
