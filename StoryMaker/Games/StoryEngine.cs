using StoryMaker.Agents;
using StoryMaker.Localization;
using StoryMaker.Players;
using StoryMaker.RawData;

namespace StoryMaker.Games;

public record SceneEndResult(
    string Conclusion,
    string SceneSummary,
    bool ChapterEnded,
    string? ChapterSummary,
    List<CharacterData> NewCharacters,
    SceneSuggestion Suggestion);

// Orchestrates one story: turn loop, scene/chapter lifecycle, protagonist control.
// All durable state lives in StoryData; the engine only holds live LLM agents.
public class StoryEngine
{
    private readonly LLMModel _model;
    private readonly LocalizedStrings _loc;
    private readonly Narrator _narrator;
    private readonly List<CharacterActor> _party; // protagonist first, then companions
    private readonly List<string> _pendingActions = new();
    private int _actorIndex;
    private string? _nextChapterTitle;

    public StoryData Story { get; }

    public StoryEngine(StoryData story, LLMModel model, LocalizedStrings localized)
    {
        Story = story;
        _model = model;
        _loc = localized;
        _narrator = new Narrator(story, model, localized);
        _party = new List<CharacterActor> { new(story.Protagonist, isProtagonist: true, model, localized) };
        _party.AddRange(story.Companions.Select(c => new CharacterActor(c, isProtagonist: false, model, localized)));
    }

    public SceneData? OpenScene =>
        Story.CurrentScene is { IsEnded: false } scene ? scene : null;

    public CharacterActor? CurrentActor =>
        OpenScene != null && _actorIndex < _party.Count ? _party[_actorIndex] : null;

    public bool IsNarratorTurn => OpenScene != null && _actorIndex >= _party.Count;

    public bool IsWaitingForHuman =>
        CurrentActor is { IsProtagonist: true } && Story.ProtagonistControlledByHuman;

    public string LastNarration =>
        OpenScene?.Turns.LastOrDefault(t => t.IsNarration)?.Content ?? "";

    public void SetProtagonistControl(bool controlledByHuman)
    {
        bool wasHuman = Story.ProtagonistControlledByHuman;
        Story.ProtagonistControlledByHuman = controlledByHuman;

        // The protagonist's agent received nothing while the human was playing:
        // rebuild it with the full scene transcript before the AI takes over.
        if (wasHuman && !controlledByHuman && OpenScene != null)
            _party[0].ResetForScene(Story, includeSceneTranscript: true);

        Touch();
    }

    // ── Scene lifecycle ───────────────────────────────────────────────────────

    // Opens chapter 1 and the first scene of a brand-new story.
    public async Task<TurnData> StartStory()
    {
        if (Story.Chapters.Count > 0)
            throw new InvalidOperationException("Story already started.");
        string type = Story.SceneTypes.FirstOrDefault()?.Name ?? "";
        return await StartNextScene(type, _loc.DefaultFirstSceneTitle);
    }

    // Starts a new scene (and a new chapter first if the narrator closed the previous one).
    public async Task<TurnData> StartNextScene(string sceneType, string sceneTitle)
    {
        if (OpenScene != null)
            throw new InvalidOperationException("A scene is already in progress.");

        var chapter = Story.CurrentChapter;
        if (chapter == null || chapter.IsEnded)
        {
            int number = Story.Chapters.Count + 1;
            chapter = new ChapterData
            {
                Number = number,
                Title = string.IsNullOrWhiteSpace(_nextChapterTitle)
                    ? string.Format(_loc.DefaultChapterTitleFormat, number)
                    : _nextChapterTitle!
            };
            _nextChapterTitle = null;
            Story.Chapters.Add(chapter);
        }

        var scene = new SceneData { Type = sceneType, Title = sceneTitle };
        chapter.Scenes.Add(scene);
        _actorIndex = 0;
        _pendingActions.Clear();

        foreach (var actor in _party)
            actor.ResetForScene(Story, includeSceneTranscript: false);

        string opening = await _narrator.StartScene(scene);
        var turn = AddNarration(scene, opening);
        Touch();
        return turn;
    }

    // Rebuilds all agents for a story reloaded from disk, mid-scene if needed.
    public void Resume()
    {
        var scene = OpenScene;
        if (scene == null) return;

        _narrator.ResumeScene();
        foreach (var actor in _party)
            actor.ResetForScene(Story, includeSceneTranscript: true);

        // Reconstruct the position within the current round: the turns since the
        // last narration are the actions already collected for this round.
        var sinceNarration = scene.Turns
            .SkipWhile(t => !t.IsNarration)
            .Reverse()
            .TakeWhile(t => !t.IsNarration)
            .Reverse()
            .ToList();
        _pendingActions.Clear();
        _pendingActions.AddRange(sinceNarration.Select(t =>
            string.Format(_loc.ActionFormat, t.CharacterName, t.Content)));
        _actorIndex = sinceNarration.Count;
    }

    // ── Turn loop ─────────────────────────────────────────────────────────────

    // Advances one turn: an AI character acts, or the narrator narrates once
    // every party member has acted. Human turns go through SubmitHumanAction.
    public async Task<TurnData> NextTurn()
    {
        var scene = RequireOpenScene();
        if (IsWaitingForHuman)
            throw new InvalidOperationException("Waiting for the human player's action.");

        if (CurrentActor is { } actor)
        {
            // Include the actions already taken this round so each character
            // reacts to what the others (human included) just said or did.
            string prompt = _pendingActions.Count == 0
                ? LastNarration
                : string.Format(_loc.CharacterTurnWithActionsFormat,
                    LastNarration, string.Join(_loc.ActionsSeparator, _pendingActions));
            string action = await actor.GenerateAction(prompt);
            return RecordAction(scene, actor.Name, action);
        }

        string joined = string.Join(_loc.ActionsSeparator, _pendingActions);
        _pendingActions.Clear();
        _actorIndex = 0;
        string narration = await _narrator.ContinueScene(joined);
        var turn = AddNarration(scene, narration);
        Touch();
        return turn;
    }

    public TurnData SubmitHumanAction(string action)
    {
        var scene = RequireOpenScene();
        if (!IsWaitingForHuman)
            throw new InvalidOperationException("Not the human player's turn.");
        return RecordAction(scene, _party[_actorIndex].Name, action);
    }

    // Cuts the scene short: conclusion, summary, new-character extraction,
    // chapter-end decision by the narrator, and next-scene suggestion.
    public async Task<SceneEndResult> SkipScene()
    {
        var scene = RequireOpenScene();

        string conclusion = await _narrator.ConcludeScene();
        AddNarration(scene, conclusion);

        string summary = await _narrator.SummarizeScene();
        scene.Summary = summary;
        scene.IsEnded = true;

        var newCharacters = await ExtractNewCharacters();

        var suggestion = await _narrator.SuggestNextScene();

        bool chapterEnded = suggestion.NewChapter;
        string? chapterSummary = null;
        var chapter = Story.CurrentChapter!;
        if (chapterEnded)
        {
            chapterSummary = await _narrator.SummarizeChapter(chapter);
            chapter.Summary = chapterSummary;
            chapter.IsEnded = true;
            _nextChapterTitle = suggestion.NextChapterTitle;
        }

        Touch();
        return new SceneEndResult(conclusion, summary, chapterEnded, chapterSummary, newCharacters, suggestion);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private async Task<List<CharacterData>> ExtractNewCharacters()
    {
        var knownNames = new[] { Story.Protagonist.Name }
            .Concat(Story.Companions.Select(c => c.Name))
            .Concat(Story.SecondaryCharacters.Select(c => c.Name))
            .ToList();

        List<CharacterData> extracted;
        try
        {
            extracted = await _narrator.ExtractNewCharacters(knownNames);
        }
        catch
        {
            return new List<CharacterData>(); // extraction is best-effort
        }

        var added = new List<CharacterData>();
        foreach (var character in extracted)
        {
            bool known = knownNames.Any(n => string.Equals(n, character.Name, StringComparison.OrdinalIgnoreCase))
                || added.Any(a => string.Equals(a.Name, character.Name, StringComparison.OrdinalIgnoreCase));
            if (known) continue;
            Story.SecondaryCharacters.Add(character);
            added.Add(character);
        }
        return added;
    }

    private TurnData RecordAction(SceneData scene, string characterName, string action)
    {
        var turn = new TurnData { CharacterName = characterName, Content = action };
        scene.Turns.Add(turn);
        _pendingActions.Add(string.Format(_loc.ActionFormat, characterName, action));
        _actorIndex++;
        Touch();
        return turn;
    }

    private TurnData AddNarration(SceneData scene, string content)
    {
        var turn = new TurnData { CharacterName = _loc.NarratorName, Content = content, IsNarration = true };
        scene.Turns.Add(turn);
        return turn;
    }

    private SceneData RequireOpenScene() =>
        OpenScene ?? throw new InvalidOperationException("No scene in progress.");

    private void Touch() => Story.UpdatedAt = DateTime.UtcNow;
}
