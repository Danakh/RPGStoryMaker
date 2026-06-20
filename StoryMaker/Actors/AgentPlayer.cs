using LLama.Common;
using StoryMaker.Agents;
using StoryMaker.Games;
using StoryMaker.Localization;
using StoryMaker.RawData;

namespace StoryMaker.Players;

public class AgentPlayer : Player
{
    private readonly LLMModel _model;
    private readonly LocalizedStrings _localized;
    private LLMAgent? _agent;

    public AgentPlayer(CharacterData characterData, LLMModel model, LocalizedStrings localized)
    {
        Name = characterData.Name;
        Description = characterData.Description;
        Class = characterData.Class;
        _model = model;
        _localized = localized;
    }

    public override void ResetForScene(StoryContext context)
    {
        _agent = new LLMAgent(_model);
        var chatHistory = new ChatHistory();

        chatHistory.AddMessage(AuthorRole.System,
            string.Format(_localized.AgentPlayerSystemPrompt, Name, Description, Class));

        string pastSummary = context.BuildPastSummary();
        if (!string.IsNullOrEmpty(pastSummary))
            chatHistory.AddMessage(AuthorRole.System,
                string.Format(_localized.PlayerContextSummarySection, pastSummary));

        _agent.StartSession(chatHistory);
    }

    public override async Task<string> RequestAction(string narration)
    {
        if (_agent == null || !_agent.IsInitialized)
            throw new InvalidOperationException(
                $"Player '{Name}' not initialized for the current scene. Call ResetForScene before use.");
        return await _agent.GenerateAnswer(narration);
    }
}
