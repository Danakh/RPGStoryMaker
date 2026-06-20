using LLama.Common;
using StoryMaker.Agents;
using StoryMaker.Localization;
using StoryMaker.Players;

namespace StoryMaker.Games;

public class Narrator
{
    private readonly LLMModel _model;
    private readonly LocalizedStrings _localized;
    private LLMAgent? _agent;

    public World World { get; }
    public List<Player> Players { get; }

    public Narrator(World world, List<Player> players, LLMModel model, LocalizedStrings localized)
    {
        World = world;
        Players = players;
        _model = model;
        _localized = localized;
    }

    // Creates a fresh agent for the scene and returns the opening narration.
    public async Task<string> StartScene(Scene scene, StoryContext context)
    {
        _agent = new LLMAgent(_model);
        var chatHistory = new ChatHistory();
        chatHistory.AddMessage(AuthorRole.System, BuildSystemPrompt(context));
        _agent.StartSession(chatHistory);

        string prompt = string.Format(_localized.NarratorSceneStartPrompt,
            _localized.GetSceneTypeName(scene.Type), scene.Title);
        return await _agent.GenerateAnswer(prompt);
    }

    public async Task<string> ContinueScene(string playerActions)
    {
        EnsureActiveScene();
        return await _agent!.GenerateAnswer(
            string.Format(_localized.NarratorContinueScenePrompt, playerActions));
    }

    // Generates a quick dramatic conclusion for the current scene.
    public async Task<string> FastEndScene()
    {
        EnsureActiveScene();
        return await _agent!.GenerateAnswer(_localized.NarratorFastEndScenePrompt);
    }

    // Asks the narrator (which has full scene context) to produce an archivable summary.
    public async Task<string> SummarizeScene()
    {
        EnsureActiveScene();
        return await _agent!.GenerateAnswer(_localized.NarratorSummarizeScenePrompt);
    }

    // Asks the narrator to propose the next scene. Returns a parsed suggestion.
    public async Task<SceneSuggestion> SuggestNextScene()
    {
        EnsureActiveScene();
        string raw = await _agent!.GenerateAnswer(_localized.NarratorSuggestNextScenePrompt);
        return ParseSceneSuggestion(raw);
    }

    private string BuildSystemPrompt(StoryContext context)
    {
        string playersInfo = string.Join(", ", Players.Select(p =>
            string.Format(_localized.PlayerInfoFormat, p.Name, p.Description, p.Class)));

        string pastSection = "";
        string pastSummary = context.BuildPastSummary();
        if (!string.IsNullOrEmpty(pastSummary))
            pastSection = string.Format(_localized.NarratorContextSummarySection, pastSummary);

        return string.Format(_localized.NarratorSystemPrompt, World.Description, playersInfo, pastSection);
    }

    private void EnsureActiveScene()
    {
        if (_agent == null || !_agent.IsInitialized)
            throw new InvalidOperationException("No active scene. Call StartScene first.");
    }

    private SceneSuggestion ParseSceneSuggestion(string raw)
    {
        var type = SceneType.Other;
        var title = "New Scene";
        var description = "";

        foreach (var line in raw.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = line.IndexOf(':');
            if (colon < 0) continue;
            var key = line[..colon].Trim().ToUpperInvariant();
            var value = line[(colon + 1)..].Trim();

            if (key == "TYPE") type = ParseSceneType(value);
            else if (key is "TITLE" or "TITRE") title = value;
            else if (key == "DESCRIPTION") description = value;
        }

        return new SceneSuggestion(type, title, description);
    }

    private static SceneType ParseSceneType(string value) =>
        value.ToLowerInvariant() switch
        {
            "combat" => SceneType.Combat,
            "romance" => SceneType.Romance,
            "trial" or "épreuve" or "epreuve" => SceneType.Trial,
            "exploration" => SceneType.Exploration,
            "dialogue" => SceneType.Dialogue,
            _ => SceneType.Other
        };
}
