using StoryMaker.Agents;

// Simple manager that encapsulates the LLM instance and provides higher-level operations.
public class LLMManager
{
    public LLMLlamaWrapper? Wrapper { get; }

    public LLMManager()
    {
        // Construct the default model. In future this can be extended to support multiple models.
        Wrapper = LLMFactory.CreateDarkChampion();
        LLMFactory.ConfigureAsAssistant(Wrapper);
    }

    public async System.Threading.Tasks.Task<string> GenerateAnswer(string prompt, int maxTokens = 256)
    {
        if (Wrapper == null)
            throw new System.InvalidOperationException("LLM not initialized.");
        return await Wrapper.GenerateAnswer(prompt, maxTokens);
    }
}
