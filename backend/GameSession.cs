using StoryMaker.Agents;
using StoryMaker.Games;
using StoryMaker.Localization;
using StoryMaker.RawData;

// Holds the story currently being played (one at a time) and bridges HTTP calls
// to the StoryEngine. The story file is saved after every mutation.
public class GameSession
{
    private readonly DataStore _store;
    private readonly LocalizedStrings _loc;
    private StoryEngine? _engine;

    public GameSession(DataStore store, LocalizedStrings localized)
    {
        _store = store;
        _loc = localized;
    }

    public bool IsActive => _engine != null;
    public string? ActiveStoryId => _engine?.Story.Id;

    // Opens (or resumes) a story. Generates the opening narration if the story is new.
    public async Task<StoryStateResponse> OpenStory(string storyId, LLMModel model)
    {
        var story = _store.GetStory(storyId)
            ?? throw new InvalidOperationException("Histoire introuvable.");

        _engine = new StoryEngine(story, model, _loc);
        if (story.Chapters.Count == 0)
            await _engine.StartStory();
        else
            _engine.Resume();

        Save();
        return BuildState();
    }

    public StoryStateResponse GetState()
    {
        EnsureActive();
        return BuildState();
    }

    public async Task<GameTurnResponse> Advance()
    {
        EnsureActive();
        if (_engine!.IsWaitingForHuman)
            return new GameTurnResponse { WaitingForHuman = true, PlayerName = _engine.CurrentActor!.Name };

        var turn = await _engine.NextTurn();
        Save();
        return TurnResponse(turn);
    }

    public GameTurnResponse SubmitHumanAction(string action)
    {
        EnsureActive();
        var turn = _engine!.SubmitHumanAction(action);
        Save();
        return TurnResponse(turn);
    }

    public StoryStateResponse SetProtagonistControl(bool controlledByHuman)
    {
        EnsureActive();
        _engine!.SetProtagonistControl(controlledByHuman);
        Save();
        return BuildState();
    }

    public async Task<SkipSceneResponse> SkipScene()
    {
        EnsureActive();
        var result = await _engine!.SkipScene();
        Save();
        return new SkipSceneResponse
        {
            Conclusion = result.Conclusion,
            SceneSummary = result.SceneSummary,
            ChapterEnded = result.ChapterEnded,
            ChapterSummary = result.ChapterSummary,
            NewCharacters = result.NewCharacters,
            SuggestionType = result.Suggestion.Type,
            SuggestionTitle = result.Suggestion.Title,
            SuggestionDescription = result.Suggestion.Description,
            NewChapter = result.Suggestion.NewChapter,
            NextChapterTitle = result.Suggestion.NextChapterTitle
        };
    }

    public async Task<GameTurnResponse> StartNextScene(string sceneType, string sceneTitle)
    {
        EnsureActive();
        var turn = await _engine!.StartNextScene(sceneType, sceneTitle);
        Save();
        return TurnResponse(turn);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private void Save() => _store.SaveStory(_engine!.Story);

    private void EnsureActive()
    {
        if (_engine == null) throw new InvalidOperationException("Aucune histoire ouverte.");
    }

    private GameTurnResponse TurnResponse(TurnData turn)
    {
        var story = _engine!.Story;
        return new GameTurnResponse
        {
            CharacterName = turn.CharacterName,
            Content = turn.Content,
            IsNarration = turn.IsNarration,
            WaitingForHuman = _engine.IsWaitingForHuman,
            PlayerName = _engine.IsWaitingForHuman ? _engine.CurrentActor!.Name : null,
            ChapterNumber = story.CurrentChapter?.Number ?? 0,
            ChapterTitle = story.CurrentChapter?.Title ?? "",
            SceneType = story.CurrentScene?.Type ?? "",
            SceneTitle = story.CurrentScene?.Title ?? ""
        };
    }

    private StoryStateResponse BuildState()
    {
        var story = _engine!.Story;
        return new StoryStateResponse
        {
            StoryId = story.Id,
            Title = story.Title,
            ProtagonistName = story.Protagonist.Name,
            ProtagonistControlledByHuman = story.ProtagonistControlledByHuman,
            SceneTypes = story.SceneTypes,
            SecondaryCharacters = story.SecondaryCharacters,
            Chapters = story.Chapters.Select(c => new ChapterStateDto
            {
                Number = c.Number,
                Title = c.Title,
                Summary = c.Summary,
                IsEnded = c.IsEnded,
                Scenes = c.Scenes.Select(s => new SceneStateDto
                {
                    Type = s.Type,
                    Title = s.Title,
                    Summary = s.Summary,
                    IsEnded = s.IsEnded
                }).ToList()
            }).ToList(),
            CurrentSceneTurns = _engine.OpenScene?.Turns ?? new List<TurnData>(),
            SceneEnded = _engine.OpenScene == null,
            WaitingForHuman = _engine.IsWaitingForHuman,
            ChapterNumber = story.CurrentChapter?.Number ?? 0,
            ChapterTitle = story.CurrentChapter?.Title ?? "",
            SceneType = story.CurrentScene?.Type ?? "",
            SceneTitle = story.CurrentScene?.Title ?? ""
        };
    }
}

// ── Request / Response DTOs ───────────────────────────────────────────────────

public class CreateStoryRequest
{
    public string Title { get; set; } = "";
    public string WorldId { get; set; } = "";
    public string ProtagonistId { get; set; } = "";
    public List<string> CompanionIds { get; set; } = new();
    public List<string> Traits { get; set; } = new();
    public List<SceneTypeData> SceneTypes { get; set; } = new();
    public bool ProtagonistControlledByHuman { get; set; } = true;
}

public class GameTurnResponse
{
    public string? CharacterName { get; set; }
    public string? Content { get; set; }
    public bool IsNarration { get; set; }
    public bool WaitingForHuman { get; set; }
    public string? PlayerName { get; set; }
    public int ChapterNumber { get; set; }
    public string ChapterTitle { get; set; } = "";
    public string SceneType { get; set; } = "";
    public string SceneTitle { get; set; } = "";
}

public class SkipSceneResponse
{
    public string Conclusion { get; set; } = "";
    public string SceneSummary { get; set; } = "";
    public bool ChapterEnded { get; set; }
    public string? ChapterSummary { get; set; }
    public List<CharacterData> NewCharacters { get; set; } = new();
    public string SuggestionType { get; set; } = "";
    public string SuggestionTitle { get; set; } = "";
    public string SuggestionDescription { get; set; } = "";
    public bool NewChapter { get; set; }
    public string? NextChapterTitle { get; set; }
}

public class HumanActionRequest { public string Action { get; set; } = ""; }
public class NextSceneRequest { public string SceneType { get; set; } = ""; public string SceneTitle { get; set; } = ""; }
public class ControlRequest { public bool ControlledByHuman { get; set; } = true; }

public class StoryStateResponse
{
    public string StoryId { get; set; } = "";
    public string Title { get; set; } = "";
    public string ProtagonistName { get; set; } = "";
    public bool ProtagonistControlledByHuman { get; set; }
    public List<SceneTypeData> SceneTypes { get; set; } = new();
    public List<CharacterData> SecondaryCharacters { get; set; } = new();
    public List<ChapterStateDto> Chapters { get; set; } = new();
    public List<TurnData> CurrentSceneTurns { get; set; } = new();
    public bool SceneEnded { get; set; }
    public bool WaitingForHuman { get; set; }
    public int ChapterNumber { get; set; }
    public string ChapterTitle { get; set; } = "";
    public string SceneType { get; set; } = "";
    public string SceneTitle { get; set; } = "";
}

public class ChapterStateDto
{
    public int Number { get; set; }
    public string Title { get; set; } = "";
    public string? Summary { get; set; }
    public bool IsEnded { get; set; }
    public List<SceneStateDto> Scenes { get; set; } = new();
}

public class SceneStateDto
{
    public string Type { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Summary { get; set; }
    public bool IsEnded { get; set; }
}
