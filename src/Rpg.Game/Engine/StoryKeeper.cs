using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Settings;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// The story as it is kept: scenes and chapters that end, their summaries and the condensation of the oldest ones, the
/// conditions an opening starts in.
/// </summary>
internal sealed class StoryKeeper(GameEngine engine) : EnginePart(engine)
{
    /// <summary>
    /// Applies the opening conditions the GM read from the opening text, once (the answers that follow are ordinary ones): the
    /// clock goes to the moment it chose — set on a new game, where nothing has happened yet, else moved on to the next such hour.
    /// </summary>
    public void ApplyOpening(GmResponse response, Opening opening, TurnOutputs outputs)
    {
        if (opening == Opening.None || response.Opening?.GetValueOrDefault(OpeningConditions.TimeField) is not { } value
            || OpeningConditions.Time(value, Language) is not { } minutes)
            return;
        long now = Session.Story.Time;
        long start = OpeningConditions.StartTime(now, minutes, opening == Opening.NewGame);
        if (start == now || opening == Opening.Scene && start - now > OpeningConditions.MaxSceneWait)
            return;
        var ended = LocalizedText.Empty;
        if (opening == Opening.NewGame)
        {
            Session.Story.Time = start;
            Scene.StartedAt = start;
            Perceive();
            Sync();
        }
        else
            ended = Clock.PassTime((int)(start - now), inScene: false);
        var moment = LocalizedText.Create(l => l.Pick("Moment : ", "Time: ") + GameTime.Describe(start)[l] + ".");
        var note = ended == LocalizedText.Empty ? moment : LocalizedText.Create(l => moment[l] + "\n" + ended[l]);
        outputs.Note(note);
        Log(new ActionApplied(EngineActions.Opening, note));
    }

    /// <summary>Ends the current chapter unless it was just started (nothing played in it yet).</summary>
    public async Task EndChapterAsync(TurnOutputs outputs, string? title, CancellationToken cancellationToken)
    {
        var chapter = Session.Story.CurrentChapter;
        if (Scene.Transcript.Count > 0)
        {
            await EndSceneAsync(outputs, title, endChapter: true, cancellationToken);
            return;
        }
        if (chapter.Scenes.Count == 1)
            return;
        // The GM ended the last scene but not the chapter: the empty scene that followed is dropped.
        chapter.Scenes.RemoveAt(chapter.Scenes.Count - 1);
        await EndChapterOfEndedSceneAsync(outputs, chapter, title, cancellationToken);
    }

    /// <param name="duration">How long the scene lasted according to the GM (end_scene's "duration"), in minutes; null: an
    /// hour (<see cref="GameTime.DefaultSceneMinutes"/>). The scene lasts at least what the engine counted in it (rests, journeys).</param>
    public async Task EndSceneAsync(TurnOutputs outputs, string? title, bool endChapter, CancellationToken cancellationToken, int? duration = null)
    {
        var scene = Scene;
        // The night slept as the last scene ended, counted again as the length of the one that opens on the morning: 2 pm on waking.
        if (duration >= NightCounted && scene.Elapsed == 0 && RestedJustBefore())
            duration = null;
        int lasted = Math.Max(duration ?? GameTime.DefaultSceneMinutes, scene.Elapsed);
        if (lasted > scene.Elapsed && Clock.PassTime(lasted - scene.Elapsed, uncertain: true) is { } ended && ended != LocalizedText.Empty)
            outputs.Note(ended);
        // Without a title (a scene grown too long): the written adventure's current scene names it, else its number.
        if (string.IsNullOrWhiteSpace(title) && Adventure is not null && Session.Adventure is { Completed: false } progress)
            title = Adventure.FindScene(progress.SceneId)?.Title[Language];
        scene.Title = string.IsNullOrWhiteSpace(title) ? Language.Pick($"Scène {scene.Number}", $"Scene {scene.Number}") : title.Trim();
        TraceScene();
        scene.Summary = await SummarizeAsync(GmPrompts.SceneToSummarize(Language, scene, Character.Name), cancellationToken);
        SoloOracle.AdjustChaos();
        Log(new SceneEnded(scene.Number, scene.Title, scene.Summary));
        outputs.Note(new($"Fin de la scène « {scene.Title} ».", $"End of scene \"{scene.Title}\"."));

        if (endChapter)
            await EndChapterOfEndedSceneAsync(outputs, Session.Story.CurrentChapter, scene.Title, cancellationToken);
        else
        {
            Session.Story.StartScene();
            SoloOracle.DrawSceneEvent(outputs);
            if (Session.Adventure is null)
                Events.Reach(Town.InTown ? EventMoment.Town : EventMoment.Free, outputs);
            await CondenseScenesAsync(cancellationToken);
        }
    }

    /// <summary>A scene said to last this long or more, just after a night, is taken to count that night.</summary>
    private const int NightCounted = 6 * 60;

    /// <summary>Whether the party rested in answer to the player's last input but one, or to the last one.</summary>
    private bool RestedJustBefore()
    {
        var log = Session.Log;
        int latest = log.FindLastIndex(e => e is PlayerActed), before = latest > 0 ? log.FindLastIndex(latest - 1, e => e is PlayerActed) : -1;
        return log.Skip(Math.Max(0, before)).Any(e => e is ActionApplied { Type: Rpg.Game.Rules.GmActionNames.Rest });
    }

    /// <summary>Summarizes and ends <paramref name="chapter"/> (its last scene is ended), then starts the next chapter.</summary>
    private async Task EndChapterOfEndedSceneAsync(TurnOutputs outputs, Chapter chapter, string? title, CancellationToken cancellationToken)
    {
        chapter.Title = string.IsNullOrWhiteSpace(title) ? chapter.Scenes[^1].Title : title.Trim();
        chapter.Summary = await SummarizeAsync(GmPrompts.ChapterToSummarize(Language, chapter), cancellationToken);
        Log(new ChapterEnded(chapter.Number, chapter.Title!, chapter.Summary));
        outputs.Note(new($"Fin du chapitre « {chapter.Title} ».", $"End of chapter \"{chapter.Title}\"."));
        Session.Story.StartChapter();
        SoloOracle.DrawSceneEvent(outputs);
        // Leaving town ends its chapter too: what comes then is an adventure's.
        if (Session.Adventure is null && !Town.InTown)
            Events.Reach(EventMoment.Free, outputs);
        await CondenseChaptersAsync(cancellationToken);
    }

    /// <summary>
    /// Records in the current scene where the character is, who is with them (NPCs met at the same place or following them)
    /// and the adventure followed: what the world chronicle links (<see cref="Chronicle.GameChronicle"/>). Called at the end
    /// of every turn and before a scene ends.
    /// </summary>
    public void TraceScene()
    {
        var scene = Scene;
        var world = Session.World;
        scene.AdventureId ??= Session.Adventure is { Completed: false } progress ? progress.AdventureId : null;
        if (world.CurrentLocationId is { } here && !scene.Places.Contains(here))
            scene.Places.Add(here);
        foreach (var npc in world.Npcs)
            if (npc.Met && npc.Status != NpcStatus.Dead && (npc.Following || (npc.LocationId is not null && npc.LocationId == world.CurrentLocationId))
                && !scene.People.Contains(npc.Id))
                scene.People.Add(npc.Id);
    }

    /// <summary>Engine message opening the scene that follows <paramref name="scene"/>, cut for its length.</summary>
    public string SceneCarryOver(Scene scene)
    {
        var input = scene.Transcript.LastOrDefault(e => e.Role == TranscriptRole.Player)?.Content;
        string? narration = null;
        for (int i = scene.Transcript.Count - 1; i >= 0 && narration is null; i--)
            if (scene.Transcript[i].Role == TranscriptRole.GameMaster && GmResponse.TryParse(scene.Transcript[i].Content, out var answer, out _)
                && !string.IsNullOrWhiteSpace(answer.Narration))
                narration = answer.Narration;
        return GmPrompts.SceneCarryOver(Language, input, narration, Session.World.CurrentLocation?.Name);
    }

    /// <summary>Folds the oldest scene summaries of a long chapter into its digest (<see cref="StoryMemory"/>).</summary>
    private async Task CondenseScenesAsync(CancellationToken cancellationToken)
    {
        var chapter = Session.Story.CurrentChapter;
        var scenes = StoryMemory.ScenesToFold(chapter);
        if (scenes.Count == 0 || await CondenseAsync(GmPrompts.ScenesToCondense(Language, chapter.Digest, scenes), cancellationToken) is not { } digest)
            return;
        var first = scenes[0].Number;
        chapter.Digest = digest;
        chapter.DigestedScenes += scenes.Count;
        Log(new StoryCondensed(Chapters: false, first, scenes[^1].Number, digest));
    }

    /// <summary>Folds the oldest chapter summaries into the chronicle (<see cref="StoryMemory"/>).</summary>
    private async Task CondenseChaptersAsync(CancellationToken cancellationToken)
    {
        var story = Session.Story;
        var chapters = StoryMemory.ChaptersToFold(story);
        if (chapters.Count == 0 || await CondenseAsync(GmPrompts.ChaptersToCondense(Language, story.Chronicle, chapters), cancellationToken) is not { } chronicle)
            return;
        story.Chronicle = chronicle;
        story.ChronicledChapters += chapters.Count;
        Log(new StoryCondensed(Chapters: true, 1, chapters[^1].Number, chronicle));
    }

    /// <summary>The summarizer's condensed text, or null when it gave none (the summaries stay as they are).</summary>
    private async Task<string?> CondenseAsync(string text, CancellationToken cancellationToken)
    {
        var request = new LlmRequest([LlmMessage.System(GmPrompts.CondenseSystem(Language)), LlmMessage.User(text)])
        {
            Temperature = Options.SummaryTemperature,
            MaxTokens = Options.SummaryMaxTokens,
        };
        var condensed = (await Models.For(ModelRole.Summarizer).CompleteAsync(request, cancellationToken)).Content.Trim();
        return condensed.Length > 0 ? condensed : null;
    }

    private async Task<string> SummarizeAsync(string text, CancellationToken cancellationToken)
    {
        var request = new LlmRequest([LlmMessage.System(GmPrompts.SummarizerSystem(Language)), LlmMessage.User(text)])
        {
            Temperature = Options.SummaryTemperature,
            MaxTokens = Options.SummaryMaxTokens,
        };
        var summary = (await Models.For(ModelRole.Summarizer).CompleteAsync(request, cancellationToken)).Content.Trim();
        return summary.Length > 0 ? summary : Language.Pick("(résumé indisponible)", "(summary unavailable)");
    }
}
