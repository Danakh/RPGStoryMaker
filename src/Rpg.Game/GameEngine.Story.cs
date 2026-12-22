using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using Rpg.AI;
using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game;

// Scenes and chapters ending, summaries and condensation, game time and journeys.
public sealed partial class GameEngine
{
    /// <summary>What the GM is opening, if anything: its answer then carries the opening conditions (<see cref="OpeningConditions"/>).</summary>
    private enum Opening { None, NewGame, NextAdventure, Scene }

    public const string OpeningType = "opening";

    /// <summary>The GM presents an opening (already in the transcript): its first answer sets the conditions it starts in.</summary>
    private async Task OpeningStepAsync(TurnOutputs outputs, Opening opening, CancellationToken cancellationToken)
    {
        _opening = opening;
        try
        {
            await GmStepAsync(outputs, 0, cancellationToken);
        }
        finally
        {
            _opening = Opening.None;
        }
    }

    /// <summary>
    /// Applies the opening conditions the GM read from the opening text, once (the answers that follow are ordinary ones): the
    /// clock goes to the moment it chose — set on a new game, where nothing has happened yet, else moved on to the next such hour.
    /// </summary>
    private void ApplyOpening(GmResponse response, TurnOutputs outputs)
    {
        var opening = _opening;
        _opening = Opening.None;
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
            ended = PassTime((int)(start - now), inScene: false);
        var moment = LocalizedText.Create(l => l.Pick("Moment : ", "Time: ") + World.GameTime.Describe(start)[l] + ".");
        var note = ended == LocalizedText.Empty ? moment : LocalizedText.Create(l => moment[l] + "\n" + ended[l]);
        outputs.Add(new GameOutput(GameOutputKind.Note, note));
        Log(new ActionApplied(OpeningType, note));
    }

    /// <summary>Engine message opening the scene that follows <paramref name="scene"/>, cut for its length.</summary>
    private string SceneCarryOver(Scene scene)
    {
        var input = scene.Transcript.LastOrDefault(e => e.Role == TranscriptRole.Player)?.Content;
        string? narration = null;
        for (int i = scene.Transcript.Count - 1; i >= 0 && narration is null; i--)
            if (scene.Transcript[i].Role == TranscriptRole.GameMaster && GmResponse.TryParse(scene.Transcript[i].Content, out var answer, out _)
                && !string.IsNullOrWhiteSpace(answer.Narration))
                narration = answer.Narration;
        return GmPrompts.SceneCarryOver(Language, input, narration, Session.World.CurrentLocation?.Name);
    }

    /// <summary>Ends the current chapter unless it was just started (nothing played in it yet).</summary>
    private async Task EndChapterAsync(TurnOutputs outputs, string? title, CancellationToken cancellationToken)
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
    private async Task EndSceneAsync(TurnOutputs outputs, string? title, bool endChapter, CancellationToken cancellationToken, int? duration = null)
    {
        var scene = Scene;
        int lasted = Math.Max(duration ?? GameTime.DefaultSceneMinutes, scene.Elapsed);
        if (lasted > scene.Elapsed && PassTime(lasted - scene.Elapsed, uncertain: true) is { } ended && ended != LocalizedText.Empty)
            outputs.Add(new GameOutput(GameOutputKind.Note, ended));
        // Without a title (a scene grown too long): the written adventure's current scene names it, else its number.
        if (string.IsNullOrWhiteSpace(title) && Adventure is not null && Session.Adventure is { Completed: false } progress)
            title = Adventure.FindScene(progress.SceneId)?.Title[Language];
        scene.Title = string.IsNullOrWhiteSpace(title) ? Language.Pick($"Scène {scene.Number}", $"Scene {scene.Number}") : title.Trim();
        TraceScene();
        scene.Summary = await SummarizeAsync(GmPrompts.SceneToSummarize(Language, scene, Character.Name), cancellationToken);
        AdjustChaos();
        Log(new SceneEnded(scene.Number, scene.Title, scene.Summary));
        outputs.Add(new GameOutput(GameOutputKind.Note, new($"Fin de la scène « {scene.Title} ».", $"End of scene \"{scene.Title}\".")));

        if (endChapter)
            await EndChapterOfEndedSceneAsync(outputs, Session.Story.CurrentChapter, scene.Title, cancellationToken);
        else
        {
            Session.Story.StartScene();
            DrawSceneEvent(outputs);
            await CondenseScenesAsync(cancellationToken);
        }
    }

    /// <summary>
    /// Records in the current scene where the character is, who is with them (NPCs met at the same place or following them)
    /// and the adventure followed: what the world chronicle links (<see cref="Chronicle.GameChronicle"/>). Called at the end
    /// of every turn and before a scene ends.
    /// </summary>
    private void TraceScene()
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

    /// <summary>Summarizes and ends <paramref name="chapter"/> (its last scene is ended), then starts the next chapter.</summary>
    private async Task EndChapterOfEndedSceneAsync(TurnOutputs outputs, Chapter chapter, string? title, CancellationToken cancellationToken)
    {
        chapter.Title = string.IsNullOrWhiteSpace(title) ? chapter.Scenes[^1].Title : title.Trim();
        chapter.Summary = await SummarizeAsync(GmPrompts.ChapterToSummarize(Language, chapter), cancellationToken);
        Log(new ChapterEnded(chapter.Number, chapter.Title!, chapter.Summary));
        outputs.Add(new GameOutput(GameOutputKind.Note, new($"Fin du chapitre « {chapter.Title} ».", $"End of chapter \"{chapter.Title}\".")));
        Session.Story.StartChapter();
        DrawSceneEvent(outputs);
        await CondenseChaptersAsync(cancellationToken);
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
            Temperature = _options.SummaryTemperature,
            MaxTokens = _options.SummaryMaxTokens,
        };
        var condensed = (await _models.For(ModelRole.Summarizer).CompleteAsync(request, cancellationToken)).Content.Trim();
        return condensed.Length > 0 ? condensed : null;
    }

    private async Task<string> SummarizeAsync(string text, CancellationToken cancellationToken)
    {
        var request = new LlmRequest([LlmMessage.System(GmPrompts.SummarizerSystem(Language)), LlmMessage.User(text)])
        {
            Temperature = _options.SummaryTemperature,
            MaxTokens = _options.SummaryMaxTokens,
        };
        var summary = (await _models.For(ModelRole.Summarizer).CompleteAsync(request, cancellationToken)).Content.Trim();
        return summary.Length > 0 ? summary : Language.Pick("(résumé indisponible)", "(summary unavailable)");
    }

    /// <summary>
    /// Moves the game clock by <paramref name="minutes"/> (counted in the current scene's duration unless
    /// <paramref name="inScene"/> is false) and lets the character's effects run out (<see cref="IPartyRules.TimePasses"/>).
    /// Returns what ended.
    /// </summary>
    /// <param name="uncertain">The rest of a scene's duration, when it ends (<see cref="IPartyRules.TimePasses"/>).</param>
    private LocalizedText PassTime(int minutes, bool inScene = true, bool uncertain = false)
    {
        if (minutes <= 0)
            return LocalizedText.Empty;
        var light = CurrentLight;
        long before = Session.Story.Time;
        Session.Story.Time += minutes;
        if (inScene)
            Scene.Elapsed += minutes;
        var ended = PartyRules.TimePasses(minutes, uncertain, _random);
        AdvanceThreats(minutes);
        // Dawn: what comes back "at dawn", once however many dawns went by.
        if (World.GameTime.DawnsBetween(before, Session.Story.Time) > 0 && PartyRules.Dawn(_random) is var dawn && dawn != LocalizedText.Empty)
            ended = ended == LocalizedText.Empty ? dawn : LocalizedText.Create(l => ended[l] + "\n" + dawn[l]);
        // Under the sky the hour changes the light: the character is told as when arriving somewhere.
        var now = CurrentLight;
        var notice = Perceive();
        Sync();
        if (now == light)
            return ended;
        var change = LocalizedText.Create(l => (now, light) switch
            {
                (LightLevel.Darkness, _) => l.Pick("La nuit est tombée", "Night has fallen"),
                (LightLevel.Dim, LightLevel.Bright) => l.Pick("Le jour décline", "The daylight is fading"),
                (LightLevel.Dim, _) => l.Pick("Le jour se lève", "Day is breaking"),
                _ => l.Pick("Il fait jour", "It is daylight"),
            } + l.Pick($" ({now.Label()[l]}).", $" ({now.Label()[l]}).") + (notice[l].Length > 0 ? " " + notice[l] : ""));
        return ended == LocalizedText.Empty ? change : LocalizedText.Create(l => ended[l] + "\n" + change[l]);
    }

    /// <summary>The journey of a travel action, planned along the known way from the current place (before the move).</summary>
    private Journey? PlanJourney(GmAction action)
    {
        if (Session.World.CurrentLocation is not { } here || action.GetText("to") is not { } to || Session.World.FindLocation(to) is not { } target
            || Session.World.Route(here, target) is not { } stages)
            return null;
        var terrains = new List<string?>();
        var from = here;
        foreach (var (place, _) in stages)
        {
            terrains.Add(Session.World.TerrainBetween(from, place));
            from = place;
        }
        return Journey.Plan(stages, PaceOf(action), terrains, _rules.Terrains, _paces, here) with { Departure = Session.Story.Time };
    }

    /// <summary>The pace of a travel action as the party goes (riding its mounts: <see cref="IPartyRules.Ride"/>).</summary>
    private TravelPace PaceOf(GmAction action) => PartyRules.Ride(WorldActions.PaceOf(action, _paces) ?? _paces[0]);

    /// <summary>
    /// The journey of a change_location to a place no known way leads to, when the GM gives how long the way takes
    /// (<see cref="WorldActions.LeapTravel"/>): one stage at the system's first pace, across the land of the place reached.
    /// </summary>
    private Journey? PlanLeap(GmAction action)
    {
        var world = Session.World;
        if (WorldActions.LeapTravel(action, world) is not { } travel || WorldActions.Validate(action, world, terrains: _rules.Terrains) is not null)
            return null;
        var name = action.GetText("location")!;
        var target = WorldActions.Destination(action, world);
        var terrain = target is not null ? world.TerrainOf(target) : WorldActions.TerrainOf(action, _rules.Terrains, out _);
        var stage = target ?? new Location { Id = "", Name = name, Description = "" };
        return Journey.Plan([(stage, travel)], PaceOf(action), [terrain], _rules.Terrains, _paces) with { Departure = Session.Story.Time };
    }

    /// <summary>
    /// What happened on the way (<see cref="IPartyRules.TravelEvents"/>), for the player and the GM: each event with the
    /// stage it happened on, and the journey cut short by an encounter (<paramref name="destination"/>: where it was going).
    /// </summary>
    private List<LocalizedText> TravelEvents(Journey journey, IReadOnlyList<TravelEvent> events, string? destination)
    {
        var lines = new List<LocalizedText>();
        foreach (var happened in events.Where(e => e.Stage < journey.Stages.Count))
        {
            var stage = journey.Stages[happened.Stage].Place;
            lines.Add(LocalizedText.Create(l => l.Pick($"En chemin vers {stage} : ", $"On the way to {stage}: ") + happened.Description[l]));
            Log(new TravelEventHappened(stage, happened.Description, happened.Encounter.Count > 0));
        }
        if (destination is not null)
            lines.Add(LocalizedText.Create(l => l.Pick(
                $"Le voyage s'arrête ici, avant {destination} : il reprendra après la rencontre (nouvelle action travel).",
                $"The journey stops here, short of {destination}: it resumes after the encounter (a new travel action).")));
        return lines;
    }

    /// <summary>
    /// The character made <paramref name="journey"/>: what it is (duration, pace), what it cost the party (the rule system's
    /// nights of rest, fatigue), then the clock moves. Returns the lines for the player and the GM.
    /// </summary>
    private List<LocalizedText> Travel(Journey journey)
    {
        var lines = new List<LocalizedText>();
        if (journey.Describe() is { } text && text[Language].Length > 0)
            lines.Add(text);
        if (journey.Elapsed == 0)
            return lines;
        if (PartyRules.Travel(journey, _random) is { } cost && cost[Language].Length > 0)
            lines.Add(cost);
        Sync();
        long arrival = Session.Story.Time + journey.Elapsed;
        lines.Add(LocalizedText.Create(l => l.Pick("Arrivée : ", "Arrival: ") + GameTime.Describe(arrival)[l] + "."));
        if (PassTime(journey.Elapsed) is { } ended && ended != LocalizedText.Empty)
            lines.Add(ended);
        return lines;
    }
}
