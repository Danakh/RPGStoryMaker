namespace Rpg.AI;

public enum LlmProviderKind
{
    /// <summary>Any server implementing the OpenAI chat completions API: Ollama, LM Studio, llama.cpp, vLLM, OpenRouter, OpenAI…</summary>
    OpenAiCompatible,
}

public sealed record LlmProviderOptions
{
    public LlmProviderKind Kind { get; init; } = LlmProviderKind.OpenAiCompatible;
    public string BaseUrl { get; init; } = LlmPresets.Ollama.BaseUrl;
    /// <summary>Model id; empty means "let the caller pick" (e.g. first model listed by the server).</summary>
    public string Model { get; init; } = "";
    public string? ApiKey { get; init; }
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(5);
}

public sealed record LlmPreset(string Id, string DisplayName, string BaseUrl, bool IsLocal, bool RequiresApiKey);

public static class LlmPresets
{
    public static readonly LlmPreset Ollama = new("ollama", "Ollama (local)", "http://localhost:11434/v1", IsLocal: true, RequiresApiKey: false);
    public static readonly LlmPreset LmStudio = new("lmstudio", "LM Studio (local)", "http://localhost:1234/v1", IsLocal: true, RequiresApiKey: false);
    public static readonly LlmPreset LlamaCpp = new("llamacpp", "llama.cpp server (local)", "http://localhost:8080/v1", IsLocal: true, RequiresApiKey: false);
    public static readonly LlmPreset OpenRouter = new("openrouter", "OpenRouter (en ligne)", "https://openrouter.ai/api/v1", IsLocal: false, RequiresApiKey: true);
    public static readonly LlmPreset OpenAi = new("openai", "OpenAI (en ligne)", "https://api.openai.com/v1", IsLocal: false, RequiresApiKey: true);

    public static IReadOnlyList<LlmPreset> All { get; } = [Ollama, LmStudio, LlamaCpp, OpenRouter, OpenAi];

    public static LlmPreset? Find(string id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
}

public static class LlmProviderFactory
{
    /// <summary>Builds a provider. The caller owns <paramref name="httpClient"/>; its timeout is set from the options.</summary>
    public static ILlmProvider Create(LlmProviderOptions options, HttpClient httpClient)
    {
        httpClient.Timeout = options.Timeout;
        return options.Kind switch
        {
            LlmProviderKind.OpenAiCompatible => new OpenAiCompatibleProvider(httpClient, options),
            _ => throw new NotSupportedException($"Fournisseur LLM non pris en charge : {options.Kind}."),
        };
    }
}
