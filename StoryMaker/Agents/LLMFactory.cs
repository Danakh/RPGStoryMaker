using LLama.Common;

namespace StoryMaker.Agents;

public static class LLMFactory
{
    private static readonly Dictionary<string, LLMModel> _models = new();

    public static LLMModel GetDarkChampionModel()
    {
        const string key = "DarkChampion";
        if (!_models.TryGetValue(key, out var model))
        {
            var modelFile = Path.Combine(GetModelsDirectory(),
                "Llama Dark Champion\\L3.2-8X3B-MOE-Dark-Champion-Inst-18.4B-uncen-ablit_D_AU-Q4_k_s.gguf");
            model = new LLMModel(modelFile);
            _models[key] = model;
        }
        return model;
    }

    public static LLMModel GetGemmaModel()
    {
        const string key = "Gemma";
        if (!_models.TryGetValue(key, out var model))
        {
            var modelFile = Path.Combine(GetModelsDirectory(), "Gemma\\gemma-3-4b-it-Q4_K_M.gguf");
            model = new LLMModel(modelFile);
            _models[key] = model;
        }
        return model;
    }

    // Backward-compat helpers used by tests
    public static LLMAgent CreateDarkChampion() => new LLMAgent(GetDarkChampionModel());
    public static LLMAgent CreateGemma() => new LLMAgent(GetGemmaModel());

    public static void ConfigureAsAssistant(LLMAgent agent)
    {
        var chatHistory = new ChatHistory();
        chatHistory.AddMessage(AuthorRole.System,
            "Transcript of a dialog where the User interacts with an Assistant named Bob. Bob is helpful, kind, honest, and never fails to answer immediately and with precision.");
        chatHistory.AddMessage(AuthorRole.User, "Hello, Bob.");
        chatHistory.AddMessage(AuthorRole.Assistant, "Hello. How may I help you today?");
        agent.StartSession(chatHistory);
    }

    public static string GetModelsDirectory() => "C:\\DEV\\RPGStoryMaker\\models\\";
}
