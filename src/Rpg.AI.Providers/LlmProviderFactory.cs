namespace Rpg.AI;

/// <summary>
/// Builds the provider of a model's settings. In Rpg.AI.Providers with the Anthropic SDK, so that what only plays with the
/// engine (the browser demo) does not ship it.
/// </summary>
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
