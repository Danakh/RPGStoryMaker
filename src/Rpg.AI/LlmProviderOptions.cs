namespace Rpg.AI;

public enum LlmProviderKind
{
    /// <summary>Any server implementing the OpenAI chat completions API: Ollama, LM Studio, llama.cpp, vLLM, OpenRouter, OpenAI…</summary>
    OpenAiCompatible,
    /// <summary>The Claude Code command line (<c>claude -p</c>) with the user's login; the URL is the command.</summary>
    ClaudeCode,
    /// <summary>The Anthropic Messages API with an API key (<see cref="AnthropicProvider"/>).</summary>
    Anthropic,
}

public sealed record LlmProviderOptions
{
    public LlmProviderKind Kind { get; init; } = LlmProviderKind.OpenAiCompatible;
    /// <summary>Server URL; for <see cref="LlmProviderKind.ClaudeCode"/>, the command ("claude" or the executable's path).</summary>
    public string BaseUrl { get; init; } = LlmPresets.Ollama.BaseUrl;
    /// <summary>Model id; empty means "let the caller pick" (e.g. first model listed by the server).</summary>
    public string Model { get; init; } = "";
    public string? ApiKey { get; init; }
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(5);
}

/// <param name="BaseUrl">Server URL, or the command for <see cref="LlmProviderKind.ClaudeCode"/>.</param>
public sealed record LlmPreset(string Id, string DisplayName, string BaseUrl, bool IsLocal, bool RequiresApiKey,
    LlmProviderKind Kind = LlmProviderKind.OpenAiCompatible);

public static class LlmPresets
{
    public static readonly LlmPreset Ollama = new("ollama", "Ollama", "http://localhost:11434/v1", IsLocal: true, RequiresApiKey: false);
    public static readonly LlmPreset LmStudio = new("lmstudio", "LM Studio", "http://localhost:1234/v1", IsLocal: true, RequiresApiKey: false);
    public static readonly LlmPreset LlamaCpp = new("llamacpp", "llama.cpp server", "http://localhost:8080/v1", IsLocal: true, RequiresApiKey: false);
    public static readonly LlmPreset OpenRouter = new("openrouter", "OpenRouter", "https://openrouter.ai/api/v1", IsLocal: false, RequiresApiKey: true);
    public static readonly LlmPreset OpenAi = new("openai", "OpenAI", "https://api.openai.com/v1", IsLocal: false, RequiresApiKey: true);

    public static readonly LlmPreset ClaudeCode = new("claude-code", "Claude Code", ClaudeCodeProvider.DefaultCommand, IsLocal: false, RequiresApiKey: false, LlmProviderKind.ClaudeCode);

    public static readonly LlmPreset Anthropic = new("anthropic", "Anthropic (API)", AnthropicProvider.DefaultBaseUrl, IsLocal: false, RequiresApiKey: true, LlmProviderKind.Anthropic);

    public static IReadOnlyList<LlmPreset> All { get; } = [Ollama, LmStudio, LlamaCpp, OpenRouter, OpenAi, ClaudeCode, Anthropic];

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
            LlmProviderKind.ClaudeCode => new ClaudeCodeProvider(options),
            LlmProviderKind.Anthropic => new AnthropicProvider(options, httpClient),
            _ => throw new NotSupportedException($"Unsupported LLM provider: {options.Kind}."),
        };
    }
}
