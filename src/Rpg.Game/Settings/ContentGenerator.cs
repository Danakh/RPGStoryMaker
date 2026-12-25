using System.Text.Json;
using Rpg.AI;
using Rpg.Game.Rules;

namespace Rpg.Game.Settings;

/// <summary>Content written by a configured model, and how many answers it took.</summary>
/// <param name="Text">The model's last answer (the content's JSON).</param>
/// <param name="Attempts">Model calls made (1 = valid at once).</param>
public sealed record ContentGeneration(ContentImport Import, string Text, int Attempts);

/// <summary>
/// Automatic writing of a world, campaign or adventure by a configured model (<see cref="ClaudeCodeProvider"/> with a
/// Claude subscription, a local model…): the same instructions as for a chatbot (<see cref="ContentAuthoring.Prompt"/>),
/// the answer constrained by the content's JSON schema, then the engine's checks; errors are sent back to the model
/// (<see cref="ContentImport.Correction"/>) until the content is valid or <c>maxCorrections</c> is reached.
/// Nothing is saved: the caller shows the result and saves it (<see cref="ContentAuthoring.Save"/>).
/// </summary>
public static class ContentGenerator
{
    public const int DefaultMaxCorrections = 2;

    /// <param name="useSchema">Constrain the answer with the JSON schema (structured output); off for servers whose strict mode refuses it.</param>
    /// <param name="attempted">Called after each answer with its number and check (progress display).</param>
    public static async Task<ContentGeneration> GenerateAsync(ILlmProvider model, AuthoringRequest request, IGameRules rules, SettingLibrary library,
        bool useSchema = true, int maxCorrections = DefaultMaxCorrections, Action<int, ContentImport>? attempted = null,
        CancellationToken cancellationToken = default)
    {
        var messages = new List<LlmMessage> { LlmMessage.User(ContentAuthoring.Prompt(request, rules, library)) };
        var schema = useSchema
            ? new LlmJsonSchema(request.Kind.ToString().ToLowerInvariant(), JsonSerializer.SerializeToElement(ContentAuthoring.Schema(request.Kind, rules)))
            : null;
        for (int attempt = 1; ; attempt++)
        {
            var response = await model.CompleteAsync(new LlmRequest([.. messages]) { JsonSchema = schema }, cancellationToken);
            var import = ContentAuthoring.Import(request.Kind, response.Content, request.Language, rules, library, request.Campaign);
            attempted?.Invoke(attempt, import);
            if (import.IsValid || attempt > maxCorrections)
                return new ContentGeneration(import, response.Content, attempt);
            messages.Add(LlmMessage.Assistant(response.Content));
            messages.Add(LlmMessage.User(import.Correction!));
        }
    }
}
