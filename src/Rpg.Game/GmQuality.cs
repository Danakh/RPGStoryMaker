using Rpg.AI;

namespace Rpg.Game;

/// <summary>
/// How much the engine asks of the GM model (<see cref="GameEngineOptions.Quality"/>). What helps a hosted model may hurt a
/// small local one: a longer prompt in a 24k context, more answers sent back at 13 s each, more fields to fill.
/// </summary>
public enum GmQuality
{
    /// <summary>Small local models (Qwen3-14B in 24k of context): the base prompt and nets only.</summary>
    Low,
    /// <summary>
    /// Hosted models (Claude Haiku and up): a longer reminder (the player's freedom, what is still to discover in the scene, the
    /// state of the NPCs with the character, the engine's report only when narrating a fight), and
    /// the moment of the day a new adventure scene starts at (<c>start_time</c> field, as for an opening).
    /// </summary>
    Medium,
}

public static class GmQualities
{
    /// <summary>
    /// The quality for a game master served by <paramref name="kind"/>: low for an OpenAI-compatible server (mostly a local
    /// model) and LM Studio's server test model, medium for the hosted ones.
    /// </summary>
    public static GmQuality Default(LlmProviderKind kind) =>
        kind is LlmProviderKind.OpenAiCompatible or LlmProviderKind.ServerTestModel ? GmQuality.Low : GmQuality.Medium;

    /// <summary>
    /// Whether the applications have the GM read its answers again by default (<see cref="GameEngineOptions.ReviewAnswers"/>):
    /// at the low quality, meant for small models (what was measured, and what was not: docs/GM_ISSUES.md).
    /// </summary>
    public static bool Reviews(GmQuality quality) => quality == GmQuality.Low;

    /// <summary>"low" or "medium" (case ignored); null for anything else.</summary>
    public static GmQuality? Parse(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "low" => GmQuality.Low,
        "medium" => GmQuality.Medium,
        _ => null,
    };

    public static string Name(GmQuality quality) => quality.ToString().ToLowerInvariant();
}
