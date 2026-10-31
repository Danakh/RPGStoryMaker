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
}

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
}

public sealed class LlmException(LocalizedText text, Exception? innerException = null) : LocalizedException(text, innerException)
{
    public LlmException(string french, string english, Exception? innerException = null)
        : this(new LocalizedText(french, english), innerException)
    {
    }
}
