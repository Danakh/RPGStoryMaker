using System.Text.Json;
using Rpg.Contracts;

namespace Rpg.AI;

/// <summary>
/// Model requests, answers and errors to and from the DTOs of the ORACLE bridge protocol (<see cref="BridgeProtocol"/>):
/// the server sends a request to the player's bridge, the bridge runs it with its own provider and sends the result back.
/// MCP servers are not sent (the bridge has no world tools yet).
/// </summary>
public static class BridgeConversion
{
    public static BridgeRequestDto ToDto(LlmRequest request) => new(
        [.. request.Messages.Select(m => new BridgeMessageDto(m.Role.ToString().ToLowerInvariant(), m.Content))],
        request.Temperature,
        request.MaxTokens,
        request.JsonSchema?.Name,
        request.JsonSchema?.Schema.GetRawText(),
        request.StableSystemPrefix);

    public static LlmRequest ToRequest(BridgeRequestDto dto)
    {
        var messages = dto.Messages.Select(m => new LlmMessage(
            Enum.TryParse<LlmRole>(m.Role, ignoreCase: true, out var role) ? role : throw new ArgumentException($"Unknown message role: {m.Role}"),
            m.Content)).ToList();
        LlmJsonSchema? schema = null;
        if (dto.Schema is { Length: > 0 } text)
        {
            using var document = JsonDocument.Parse(text);
            schema = new LlmJsonSchema(dto.SchemaName ?? "answer", document.RootElement.Clone());
        }
        return new LlmRequest(messages)
        {
            Temperature = dto.Temperature,
            MaxTokens = dto.MaxTokens,
            JsonSchema = schema,
            StableSystemPrefix = dto.StableSystemPrefix,
        };
    }

    public static BridgeResultDto ToDto(LlmResponse response) =>
        new(response.Content, response.FinishReason, response.Usage?.PromptTokens, response.Usage?.CompletionTokens);

    public static BridgeResultDto ToDto(LlmException error) =>
        new(null, Failure: error.Failure.ToString(), ErrorFrench: error.Text.French, ErrorEnglish: error.Text.English);

    /// <summary>The answer of a result, or its error thrown as an <see cref="LlmException"/>.</summary>
    public static LlmResponse ToResponse(BridgeResultDto result)
    {
        if (result.IsError)
            throw ToException(result);
        return new LlmResponse(result.Content ?? "", result.FinishReason,
            result.PromptTokens is { } prompt && result.CompletionTokens is { } completion ? new LlmUsage(prompt, completion) : null);
    }

    public static LlmException ToException(BridgeResultDto result) => new(
        result.ErrorFrench ?? result.ErrorEnglish ?? "Erreur du modèle.",
        result.ErrorEnglish ?? result.ErrorFrench ?? "Model error.",
        failure: Enum.TryParse<LlmFailure>(result.Failure, out var failure) ? failure : LlmFailure.Other);
}
