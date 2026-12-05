namespace Rpg.AI;

public enum LlmProviderKind
{
    /// <summary>Any server implementing the OpenAI chat completions API: Ollama, LM Studio, llama.cpp, vLLM, OpenRouter, OpenAI…</summary>
    OpenAiCompatible,
    /// <summary>The Claude Code command line (<c>claude -p</c>) with the user's login; the URL is the command.</summary>
    ClaudeCode,
    /// <summary>The Anthropic Messages API with an API key (<see cref="AnthropicProvider"/>).</summary>
    Anthropic,
    /// <summary>
    /// "Server Test Model": whatever model is loaded in LM Studio on the game server's machine, looked up on every call
    /// (<see cref="ServerTestModelProvider"/>); the URL is LM Studio's OpenAI-compatible URL, the model is optional.
    /// </summary>
    ServerTestModel,
    /// <summary>OpenAI's Codex command line (<c>codex exec</c>) with the user's login (ChatGPT plan); the URL is the command.</summary>
    Codex,
}

public sealed record LlmProviderOptions
{
    public LlmProviderKind Kind { get; init; } = LlmProviderKind.OpenAiCompatible;
    /// <summary>Server URL; for <see cref="LlmProviderKind.ClaudeCode"/> and <see cref="LlmProviderKind.Codex"/>, the command ("claude", "codex" or the executable's path).</summary>
    public string BaseUrl { get; init; } = LlmPresets.Ollama.BaseUrl;
    /// <summary>Model id; empty means "let the caller pick" (e.g. first model listed by the server).</summary>
    public string Model { get; init; } = "";
    public string? ApiKey { get; init; }
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(5);
    /// <summary>
    /// Tokens the model's context holds, as loaded on its server (<see cref="ILlmProvider.ContextTokensAsync"/>); null: unknown,
    /// or found on the server when it says (LM Studio).
    /// </summary>
    public int? ContextTokens { get; init; }
}

/// <param name="BaseUrl">Server URL, or the command for <see cref="LlmProviderKind.ClaudeCode"/>.</param>
public sealed record LlmPreset(string Id, string DisplayName, string BaseUrl, bool IsLocal, bool RequiresApiKey,
    LlmProviderKind Kind = LlmProviderKind.OpenAiCompatible);

public static class LlmPresets
{
    public static readonly LlmPreset Ollama = new("ollama", "Ollama", "http://localhost:11434/v1", IsLocal: true, RequiresApiKey: false);
    /// <summary>127.0.0.1 rather than localhost: see <see cref="PreferIpv4"/>.</summary>
    public static readonly LlmPreset LmStudio = new("lmstudio", "LM Studio", "http://127.0.0.1:1234/v1", IsLocal: true, RequiresApiKey: false);
    public static readonly LlmPreset LlamaCpp = new("llamacpp", "llama.cpp server", "http://localhost:8080/v1", IsLocal: true, RequiresApiKey: false);
    public static readonly LlmPreset OpenRouter = new("openrouter", "OpenRouter", "https://openrouter.ai/api/v1", IsLocal: false, RequiresApiKey: true);
    public static readonly LlmPreset OpenAi = new("openai", "OpenAI", "https://api.openai.com/v1", IsLocal: false, RequiresApiKey: true);

    public static readonly LlmPreset ClaudeCode = new("claude-code", "Claude Code", ClaudeCodeProvider.DefaultCommand, IsLocal: false, RequiresApiKey: false, LlmProviderKind.ClaudeCode);

    public static readonly LlmPreset Codex = new("codex", "Codex (OpenAI)", CodexProvider.DefaultCommand, IsLocal: false, RequiresApiKey: false, LlmProviderKind.Codex);

    public static readonly LlmPreset Anthropic = new("anthropic", "Anthropic (API)", AnthropicProvider.DefaultBaseUrl, IsLocal: false, RequiresApiKey: true, LlmProviderKind.Anthropic);

    /// <summary>The model loaded in LM Studio on this machine (offered by the web settings only while one is loaded).</summary>
    public static readonly LlmPreset ServerTestModel = new("server-test", "Server Test Model", LmStudio.BaseUrl, IsLocal: true, RequiresApiKey: false, LlmProviderKind.ServerTestModel);

    public static IReadOnlyList<LlmPreset> All { get; } = [Ollama, LmStudio, LlamaCpp, OpenRouter, OpenAi, ClaudeCode, Codex, Anthropic, ServerTestModel];

    public static LlmPreset? Find(string id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>LM Studio's port, used to recognize its URLs.</summary>
    public const int LmStudioPort = 1234;

    /// <summary>
    /// An LM Studio URL on "localhost" goes to 127.0.0.1: LM Studio listens on IPv4 only and, on Windows, "localhost" is tried
    /// in IPv6 first, whose refused connection costs about two seconds on every call. Other URLs are returned as they are.
    /// </summary>
    public static string PreferIpv4(string baseUrl)
    {
        if (!Uri.TryCreate(baseUrl?.Trim(), UriKind.Absolute, out var uri) || uri.Port != LmStudioPort
                || !string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase))
            return baseUrl ?? "";
        var ipv4 = new UriBuilder(uri) { Host = "127.0.0.1" }.Uri.ToString();
        // UriBuilder adds a trailing slash to a bare authority; keep the original form.
        return baseUrl!.Trim().EndsWith('/') ? ipv4 : ipv4.TrimEnd('/');
    }

    /// <summary><see cref="PreferIpv4"/> applied to the options' URL (commands of Claude Code and Codex are left alone).</summary>
    public static LlmProviderOptions PreferIpv4(LlmProviderOptions options) =>
        options.Kind is LlmProviderKind.OpenAiCompatible or LlmProviderKind.ServerTestModel
            ? options with { BaseUrl = PreferIpv4(options.BaseUrl) }
            : options;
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
            LlmProviderKind.ServerTestModel => new ServerTestModelProvider(httpClient, options),
            LlmProviderKind.Codex => new CodexProvider(options),
            _ => throw new NotSupportedException($"Unsupported LLM provider: {options.Kind}."),
        };
    }
}
