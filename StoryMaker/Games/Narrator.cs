using LLama.Common;
using StoryMaker.Agents;
using StoryMaker.Localization;
using StoryMaker.RawData;

namespace StoryMaker.Games;

public record SceneSuggestion(string Type, string Title, string Description, bool NewChapter, string? NextChapterTitle);

public class Narrator
{
    private readonly StoryData _story;
    private readonly LLMModel _model;
    private readonly LocalizedStrings _loc;
    private LLMAgent? _agent;

    public Narrator(StoryData story, LLMModel model, LocalizedStrings localized)
    {
        _story = story;
        _model = model;
        _loc = localized;
    }

    // Creates a fresh agent for the scene and returns the opening narration.
    public async Task<string> StartScene(SceneData scene)
    {
        CreateAgent(includeSceneTranscript: false);
        return await _agent!.GenerateAnswer(
            string.Format(_loc.NarratorSceneStartPrompt, scene.Type, scene.Title));
    }

    // Rebuilds the agent for a scene already in progress (story reloaded from disk).
    // The transcript of the open scene is injected into the system prompt.
    public void ResumeScene() => CreateAgent(includeSceneTranscript: true);

    public async Task<string> ContinueScene(string characterActions)
    {
        EnsureActiveScene();
        return await _agent!.GenerateAnswer(
            string.Format(_loc.NarratorContinueScenePrompt, characterActions));
    }

    // Quick wrap-up when the player asks to cut the scene short.
    public async Task<string> ConcludeScene()
    {
        EnsureActiveScene();
        return await _agent!.GenerateAnswer(_loc.NarratorFastEndScenePrompt);
    }

    public async Task<string> SummarizeScene()
    {
        EnsureActiveScene();
        return await _agent!.GenerateAnswer(_loc.NarratorSummarizeScenePrompt);
    }

    public async Task<string> SummarizeChapter(ChapterData chapter)
    {
        EnsureActiveScene();
        string sceneSummaries = string.Join("\n",
            chapter.Scenes.Select(s => $"({s.Type}) {s.Title} : {s.Summary}"));
        return await _agent!.GenerateAnswer(
            string.Format(_loc.NarratorSummarizeChapterPrompt, sceneSummaries));
    }

    public async Task<SceneSuggestion> SuggestNextScene()
    {
        EnsureActiveScene();
        string typeNames = string.Join(" | ", _story.SceneTypes.Select(t => t.Name));
        string raw = await _agent!.GenerateAnswer(
            string.Format(_loc.NarratorSuggestNextScenePrompt, typeNames));
        return ParseSceneSuggestion(raw);
    }

    // Asks the narrator which new important characters appeared in the scene.
    public async Task<List<CharacterData>> ExtractNewCharacters(IEnumerable<string> knownNames)
    {
        EnsureActiveScene();
        string raw = await _agent!.GenerateAnswer(
            string.Format(_loc.NarratorExtractCharactersPrompt, string.Join(_loc.ListSeparator, knownNames)));
        return ParseCharacters(raw);
    }

    private void CreateAgent(bool includeSceneTranscript)
    {
        _agent = new LLMAgent(_model);
        var chatHistory = new ChatHistory();
        chatHistory.AddMessage(AuthorRole.System,
            PromptBuilder.NarratorSystemPrompt(_story, _loc, includeSceneTranscript));
        _agent.StartSession(chatHistory);
    }

    private void EnsureActiveScene()
    {
        if (_agent == null || !_agent.IsInitialized)
            throw new InvalidOperationException("No active scene. Call StartScene or ResumeScene first.");
    }

    // ── Response parsing ──────────────────────────────────────────────────────

    internal SceneSuggestion ParseSceneSuggestion(string raw)
    {
        string type = _story.SceneTypes.FirstOrDefault()?.Name ?? "";
        string title = _loc.DefaultFirstSceneTitle;
        string description = "";
        bool newChapter = false;
        string? chapterTitle = null;

        foreach (var (key, value) in ParseKeyValueLines(raw))
        {
            if (MatchesKey(key, _loc.SuggestionTypeKeys)) type = MatchSceneType(value);
            else if (MatchesKey(key, _loc.SuggestionTitleKeys)) title = value;
            else if (MatchesKey(key, _loc.SuggestionDescriptionKeys)) description = value;
            else if (MatchesKey(key, _loc.SuggestionChapterKeys))
                newChapter = _loc.NewChapterValues.Any(v => value.Contains(v, StringComparison.OrdinalIgnoreCase));
            else if (MatchesKey(key, _loc.SuggestionChapterTitleKeys)) chapterTitle = value;
        }

        return new SceneSuggestion(type, title, description, newChapter, chapterTitle);
    }

    // Snaps a free-form LLM value onto one of the story's configured scene types.
    private string MatchSceneType(string value)
    {
        var exact = _story.SceneTypes.FirstOrDefault(t =>
            string.Equals(t.Name, value, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return exact.Name;

        var partial = _story.SceneTypes.FirstOrDefault(t =>
            value.Contains(t.Name, StringComparison.OrdinalIgnoreCase) ||
            t.Name.Contains(value, StringComparison.OrdinalIgnoreCase));
        return partial?.Name ?? (_story.SceneTypes.FirstOrDefault()?.Name ?? value);
    }

    internal List<CharacterData> ParseCharacters(string raw)
    {
        var characters = new List<CharacterData>();
        if (raw.Contains(_loc.ExtractNoneKeyword, StringComparison.OrdinalIgnoreCase) &&
            !ParseKeyValueLines(raw).Any(kv => MatchesKey(kv.Key, _loc.ExtractNameKeys)))
            return characters;

        CharacterData? current = null;
        foreach (var (key, value) in ParseKeyValueLines(raw))
        {
            if (MatchesKey(key, _loc.ExtractNameKeys))
            {
                current = new CharacterData { Name = value };
                characters.Add(current);
            }
            else if (current == null) continue;
            else if (MatchesKey(key, _loc.ExtractOccupationKeys)) current.Occupation = value;
            else if (MatchesKey(key, _loc.ExtractMotivationsKeys)) current.Motivations = value;
            else if (MatchesKey(key, _loc.ExtractTraitsKeys))
                current.Traits = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        }

        return characters.Where(c => !string.IsNullOrWhiteSpace(c.Name)).ToList();
    }

    private static IEnumerable<(string Key, string Value)> ParseKeyValueLines(string raw)
    {
        foreach (var line in raw.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            yield return (line[..colon].Trim().TrimStart('-', '*', ' '), line[(colon + 1)..].Trim());
        }
    }

    private static bool MatchesKey(string key, string[] candidates) =>
        candidates.Any(c => string.Equals(key, c, StringComparison.OrdinalIgnoreCase));
}
