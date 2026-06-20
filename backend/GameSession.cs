using StoryMaker.Agents;
using StoryMaker.Games;
using StoryMaker.Localization;
using StoryMaker.Players;
using StoryMaker.RawData;

public class GameSession
{
    private Coordinator? _coordinator;

    public bool IsActive => _coordinator != null;

    public async Task<GameTurnResponse> StartGame(GameStartRequest req, LLMModel model, LocalizedStrings localized)
    {
        var world = new World { Name = req.World.Name, Description = req.World.Description };

        var players = req.Characters.Select<CharacterRequest, Player>(c =>
            c.IsHuman
                ? (Player)new HumanPlayer(c.Name, c.Description, c.Class)
                : new AgentPlayer(
                    new CharacterData { Name = c.Name, Description = c.Description, Class = c.Class },
                    model, localized))
            .ToList();

        var narrator = new Narrator(world, players, model, localized);
        _coordinator = new Coordinator(world, narrator, players, localized);

        var sceneType = Enum.TryParse<SceneType>(req.FirstSceneType, ignoreCase: true, out var st)
            ? st : SceneType.Exploration;
        string opening = await _coordinator.StartScene(sceneType, req.FirstSceneTitle);

        return NarrationTurn(opening);
    }

    public async Task<GameTurnResponse> Advance()
    {
        EnsureActive();

        if (_coordinator!.CurrentPlayer is HumanPlayer hp)
        {
            string lastNarration = _coordinator.CurrentScene!.Turns
                .LastOrDefault(t => t.IsNarration)?.Content ?? "";
            return new GameTurnResponse { WaitingForHuman = true, PlayerName = hp.Name, LastNarration = lastNarration };
        }

        string content = await _coordinator.NextTurn();
        bool isNarration = _coordinator.CurrentScene!.Turns.Last().IsNarration;
        return new GameTurnResponse
        {
            Content = content,
            IsNarration = isNarration,
            SceneType = _coordinator.CurrentScene.Type.ToString(),
            SceneTitle = _coordinator.CurrentScene.Title
        };
    }

    public GameTurnResponse SubmitHumanAction(string action)
    {
        EnsureActive();
        string content = _coordinator!.SubmitHumanAction(action);
        return new GameTurnResponse { Content = content, IsNarration = false };
    }

    public async Task<FastEndResponse> FastEndScene()
    {
        EnsureActive();
        var (conclusion, suggestion) = await _coordinator!.FastEndScene();
        return new FastEndResponse
        {
            Conclusion = conclusion,
            SuggestionType = suggestion.Type.ToString(),
            SuggestionTitle = suggestion.Title,
            SuggestionDescription = suggestion.Description
        };
    }

    public async Task<GameTurnResponse> StartNextScene(string sceneType, string sceneTitle)
    {
        EnsureActive();
        var type = Enum.TryParse<SceneType>(sceneType, ignoreCase: true, out var st) ? st : SceneType.Exploration;
        string opening = await _coordinator!.StartScene(type, sceneTitle);
        return NarrationTurn(opening);
    }

    private GameTurnResponse NarrationTurn(string content) => new GameTurnResponse
    {
        Content = content,
        IsNarration = true,
        SceneType = _coordinator!.CurrentScene!.Type.ToString(),
        SceneTitle = _coordinator.CurrentScene.Title
    };

    private void EnsureActive()
    {
        if (_coordinator == null) throw new InvalidOperationException("No active game.");
    }
}

// ── Request / Response DTOs ───────────────────────────────────────────────────

public class GameStartRequest
{
    public WorldRequest World { get; set; } = new();
    public List<CharacterRequest> Characters { get; set; } = new();
    public string FirstSceneType { get; set; } = "Exploration";
    public string FirstSceneTitle { get; set; } = "Le début de l'aventure";
}

public class WorldRequest
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
}

public class CharacterRequest
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Class { get; set; } = "";
    public bool IsHuman { get; set; }
}

public class GameTurnResponse
{
    public string? Content { get; set; }
    public bool IsNarration { get; set; }
    public bool WaitingForHuman { get; set; }
    public string? PlayerName { get; set; }
    public string? LastNarration { get; set; }
    public string? SceneType { get; set; }
    public string? SceneTitle { get; set; }
}

public class FastEndResponse
{
    public string Conclusion { get; set; } = "";
    public string SuggestionType { get; set; } = "";
    public string SuggestionTitle { get; set; } = "";
    public string SuggestionDescription { get; set; } = "";
}

public class NextSceneRequest
{
    public string SceneType { get; set; } = "Exploration";
    public string SceneTitle { get; set; } = "";
}

public class HumanActionRequest
{
    public string Action { get; set; } = "";
}
