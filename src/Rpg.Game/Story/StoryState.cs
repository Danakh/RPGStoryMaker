namespace Rpg.Game.Story;

public enum TranscriptRole
{
    /// <summary>What the player typed.</summary>
    Player,
    /// <summary>The GM's answer, as the normalized JSON document { narration, actions }.</summary>
    GameMaster,
    /// <summary>Messages from the engine to the GM: roll results, applied or rejected actions, instructions.</summary>
    Engine,
}

public sealed record TranscriptEntry(TranscriptRole Role, string Content);

/// <summary>A note the player wrote in their journal, at game time <paramref name="Time"/>.</summary>
public sealed record PlayerNote(string Text, long Time);

/// <summary>A continuous stretch of play. Only the current scene is sent verbatim to the GM; ended scenes are summarized.</summary>
public sealed class Scene
{
    public required int Number { get; init; }
    public string? Title { get; set; }
    public string? Summary { get; set; }
    public List<TranscriptEntry> Transcript { get; init; } = [];

    /// <summary>Game time when the scene started (<see cref="StoryState.Time"/>); null in older saves.</summary>
    public long? StartedAt { get; set; }

    /// <summary>
    /// Minutes the engine already moved the clock during the scene (rests, journeys): the scene lasts at least that long.
    /// Once ended, its whole duration.
    /// </summary>
    public int Elapsed { get; set; }

    /// <summary>
    /// Where the scene took place: ids of the world's places where the character ended a turn of it, in order (recorded by the
    /// engine; empty in older saves). Read by the world chronicle (<see cref="Chronicle.GameChronicle"/>).
    /// </summary>
    public List<string> Places { get; init; } = [];

    /// <summary>
    /// Who took part: ids of the NPCs met who were with the character at the end of a turn of the scene (at the same place or
    /// following them), in order of first appearance (recorded by the engine; empty in older saves).
    /// </summary>
    public List<string> People { get; init; } = [];

    /// <summary>The written adventure the scene belonged to (<see cref="Adventures.AdventureProgress.AdventureId"/>); null outside one.</summary>
    public string? AdventureId { get; set; }

    public bool IsEnded => Summary is not null;
}

/// <summary>A group of scenes. Once ended, its scenes are replaced in the GM prompt by the chapter summary.</summary>
public sealed class Chapter
{
    public required int Number { get; init; }
    public string? Title { get; set; }
    public string? Summary { get; set; }
    public List<Scene> Scenes { get; init; } = [];
    /// <summary>
    /// Condensed summary of the first <see cref="DigestedScenes"/> scenes of a long chapter (<see cref="StoryMemory"/>):
    /// the GM prompt shows it instead of their own summaries. Null: none folded.
    /// </summary>
    public string? Digest { get; set; }
    public int DigestedScenes { get; set; }

    public bool IsEnded => Summary is not null;
}

public sealed class StoryState
{
    public List<Chapter> Chapters { get; init; } = [new Chapter { Number = 1, Scenes = [new Scene { Number = 1, StartedAt = World.GameTime.StartMinutes }] }];

    /// <summary>
    /// Condensed story of the first <see cref="ChronicledChapters"/> chapters (<see cref="StoryMemory"/>): the GM prompt
    /// shows it instead of their own summaries. Null: none folded.
    /// </summary>
    public string? Chronicle { get; set; }
    public int ChronicledChapters { get; set; }

    /// <summary>
    /// Game time, in minutes since midnight of day 1 (<see cref="World.GameTime"/>): moved by the scenes, the rests and the journeys.
    /// </summary>
    public long Time { get; set; } = World.GameTime.StartMinutes;

    /// <summary>
    /// Chaos factor of the solo oracle (<see cref="Oracle"/>), <see cref="Oracle.MinChaos"/> to <see cref="Oracle.MaxChaos"/>: the
    /// higher, the likelier a random event when the oracle is asked. Moved at the end of each scene (<see cref="Oracle.AdjustChaos"/>).
    /// </summary>
    public int Chaos { get; set; } = Oracle.DefaultChaos;

    /// <summary>The beginnings of the narrations the player struck with the X card: their subjects never come back (told to the GM).</summary>
    public List<string> XCards { get; init; } = [];

    /// <summary>The player's own notes (the journal, <see cref="PlayerKnowledge.WriteNote"/>): the GM never reads them.</summary>
    public List<PlayerNote> Notes { get; init; } = [];

    /// <summary>
    /// Inputs the model declined to answer (<see cref="Rpg.AI.LlmFailure.Refused"/>, <see cref="GameEngine.RecordRefusedInput"/>):
    /// the same text sent to the same model is declined again, so the engine never offers them to the player again. The GM never
    /// reads them. At most <see cref="MaxRefusedInputs"/>, oldest dropped first.
    /// </summary>
    public List<string> RefusedInputs { get; init; } = [];

    /// <summary>Refused inputs kept in <see cref="RefusedInputs"/>; a game that reaches it has a bigger problem than this list.</summary>
    public const int MaxRefusedInputs = 50;

    public Chapter CurrentChapter => Chapters[^1];

    public Scene CurrentScene => CurrentChapter.Scenes[^1];

    /// <summary>Number of scenes played so far, across chapters.</summary>
    public int SceneCount => Chapters.Sum(c => c.Scenes.Count);

    public void StartScene() =>
        CurrentChapter.Scenes.Add(new Scene { Number = SceneCount + 1, StartedAt = Time });

    public void StartChapter() =>
        Chapters.Add(new Chapter { Number = Chapters.Count + 1, Scenes = [new Scene { Number = SceneCount + 1, StartedAt = Time }] });
}
