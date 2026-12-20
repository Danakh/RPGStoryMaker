using System.Text.Json;
using Rpg.Localization;

namespace Rpg.AI;

public enum LlmRole
{
    System,
    User,
    Assistant,
}

public sealed record LlmMessage(LlmRole Role, string Content)
{
    public static LlmMessage System(string content) => new(LlmRole.System, content);
    public static LlmMessage User(string content) => new(LlmRole.User, content);
    public static LlmMessage Assistant(string content) => new(LlmRole.Assistant, content);
}

/// <summary>Constrains the answer to a JSON document matching <see cref="Schema"/> (structured output).</summary>
public sealed record LlmJsonSchema(string Name, JsonElement Schema);

public sealed record LlmRequest(IReadOnlyList<LlmMessage> Messages)
{
    public double? Temperature { get; init; }
    public int? MaxTokens { get; init; }
    public LlmJsonSchema? JsonSchema { get; init; }
    /// <summary>
    /// Length of the start of the system prompt that stays the same from one call to the next (rules, action catalog):
    /// providers with prompt caching cache it (the Anthropic provider); null: nothing marked.
    /// </summary>
    public int? StableSystemPrefix { get; init; }
    /// <summary>MCP servers whose tools the model may call while answering; ignored by providers without tool support.</summary>
    public IReadOnlyList<McpServerSpec> McpServers { get; init; } = [];
    /// <summary>
    /// Told the usage the server reported for this call, streamed or not (prompt tokens: lets the engine see a prompt the server
    /// cut to fit the model's context); providers that report nothing never call it.
    /// </summary>
    public Action<LlmUsage>? OnUsage { get; init; }
}

/// <summary>A local MCP server started over standard input and output.</summary>
/// <param name="Name">Server name (tools are called "mcp__&lt;name&gt;__&lt;tool&gt;").</param>
public sealed record McpServerSpec(string Name, string Command, IReadOnlyList<string> Arguments);

public sealed record LlmUsage(int PromptTokens, int CompletionTokens);

public sealed record LlmResponse(string Content, string? FinishReason, LlmUsage? Usage);

/// <summary>
/// A chat model, local or remote. Every game component talks to models through this interface only,
/// so a local server can be swapped for an online API by configuration.
/// </summary>
public interface ILlmProvider
{
    Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default);

    /// <summary>Streams the answer as text chunks (for live narration).</summary>
    IAsyncEnumerable<string> StreamAsync(LlmRequest request, CancellationToken cancellationToken = default);

    /// <summary>Models exposed by the endpoint. Also used as a connectivity check.</summary>
    Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// How many tokens the model's context holds (prompt and answer together), as set in its options or found on its server
    /// (LM Studio); null when unknown (hosted models with a large context, servers that do not say).
    /// </summary>
    Task<int?> ContextTokensAsync(CancellationToken cancellationToken = default) => Task.FromResult<int?>(null);

    /// <summary>
    /// The player declared that this model's terms of use allow adult content (<see cref="LlmProviderOptions.AdultContent"/>): the
    /// game option adult content works only with such a game master. Never Server Test Model.
    /// </summary>
    bool AllowsAdultContent => false;
}

/// <summary>What kind of failure an <see cref="LlmException"/> is, so callers can tell the player how to fix it.</summary>
public enum LlmFailure
{
    Other,
    /// <summary>The server cannot be reached (refused connection, unknown host…).</summary>
    Unreachable,
    /// <summary>No answer in time.</summary>
    Timeout,
    /// <summary>API key missing or rejected (HTTP 401/403).</summary>
    Unauthorized,
    /// <summary>Unknown model or wrong URL (HTTP 404).</summary>
    NotFound,
    /// <summary>Usage limit reached (HTTP 429).</summary>
    RateLimited,
    /// <summary>The service is down (HTTP 5xx).</summary>
    Unavailable,
    /// <summary>The command (Claude Code) cannot be found or started.</summary>
    CannotRun,
    /// <summary>
    /// A safety classifier of the model declined the request (Claude: a normal answer with <c>stop_reason: "refusal"</c> and a
    /// <c>stop_details.category</c>). Sending the same request to the same model is declined again: only another model, or
    /// another wording, can answer.
    /// </summary>
    Refused,
}

public sealed class LlmException(LocalizedText text, Exception? innerException = null, LlmFailure failure = LlmFailure.Other)
    : LocalizedException(text, innerException)
{
    public LlmException(string french, string english, Exception? innerException = null, LlmFailure failure = LlmFailure.Other)
        : this(new LocalizedText(french, english), innerException, failure)
    {
    }

    public LlmFailure Failure { get; } = failure;
}
