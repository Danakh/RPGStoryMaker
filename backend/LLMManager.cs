using StoryMaker.Agents;

public class LLMManager
{
    public LLMModel Model { get; }
    private readonly LLMAgent _assistantAgent;

    public bool IsInitialized => _assistantAgent.IsInitialized;

    public LLMManager()
    {
        Model = LLMFactory.GetDarkChampionModel();
        _assistantAgent = new LLMAgent(Model);
        LLMFactory.ConfigureAsAssistant(_assistantAgent);
    }

    public async Task<string> GenerateAnswer(string prompt, int maxTokens = 256)
        => await _assistantAgent.GenerateAnswer(prompt, maxTokens);
}
