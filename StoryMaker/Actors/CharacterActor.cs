using LLama.Common;
using StoryMaker.Agents;
using StoryMaker.Games;
using StoryMaker.Localization;
using StoryMaker.RawData;

namespace StoryMaker.Players;

// Runtime wrapper around a character taking part in the story.
// Every character can be played by the LLM; the protagonist may instead be
// controlled by the human player (decided turn by turn by the StoryEngine).
public class CharacterActor
{
    private readonly LLMModel _model;
    private readonly LocalizedStrings _loc;
    private LLMAgent? _agent;

    public CharacterData Data { get; }
    public bool IsProtagonist { get; }
    public string Name => Data.Name;

    public CharacterActor(CharacterData data, bool isProtagonist, LLMModel model, LocalizedStrings localized)
    {
        Data = data;
        IsProtagonist = isProtagonist;
        _model = model;
        _loc = localized;
    }

    // Called at the start of each scene (or when resuming a scene in progress)
    // to rebuild the agent with the accumulated story context.
    public void ResetForScene(StoryData story, bool includeSceneTranscript)
    {
        _agent = new LLMAgent(_model);
        var chatHistory = new ChatHistory();
        chatHistory.AddMessage(AuthorRole.System,
            PromptBuilder.CharacterSystemPrompt(Data, story, _loc, includeSceneTranscript));
        _agent.StartSession(chatHistory);
    }

    public async Task<string> GenerateAction(string narration)
    {
        if (_agent == null || !_agent.IsInitialized)
            throw new InvalidOperationException(
                $"Character '{Name}' not initialized for the current scene. Call ResetForScene before use.");
        return await _agent.GenerateAnswer(narration);
    }
}
