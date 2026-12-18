using System.Text.Json;
using System.Text.Json.Serialization;
using Rpg.Localization;

namespace Rpg.AI.Configuration;

/// <summary>
/// The models the first-run assistant recommends (local Soroto, Tools page), as data: <c>recommendations.json</c>, embedded,
/// updated after each bench. Hosted models (subscriptions, API keys: any machine) and local models by tier of graphics memory
/// (<see cref="VideoMemory"/>), with the Ollama tag and the LM Studio search term.
/// </summary>
public sealed record ModelRecommendations(string Updated, IReadOnlyList<RecommendedModel> Hosted, IReadOnlyList<RecommendedTier> Tiers)
{
    private static readonly Lazy<ModelRecommendations> Embedded = new(Load);

    public static ModelRecommendations Current => Embedded.Value;

    private static ModelRecommendations Load()
    {
        using var stream = typeof(ModelRecommendations).Assembly.GetManifestResourceStream("Rpg.AI.Configuration.recommendations.json")
            ?? throw new InvalidOperationException("recommendations.json is not embedded.");
        var file = JsonSerializer.Deserialize<File>(stream, Options) ?? throw new InvalidDataException("recommendations.json is empty.");
        return new ModelRecommendations(file.Updated ?? "", [.. (file.Hosted ?? []).Select(Model)],
            [.. (file.Tiers ?? []).Select(t => new RecommendedTier(t.MinVideoMemoryGb, [.. (t.Models ?? []).Select(Model)]))]);
    }

    private static RecommendedModel Model(ModelEntry m) => new(
        m.Name ?? throw new InvalidDataException("recommendations.json: a model has no name."),
        m.Preset ?? throw new InvalidDataException($"recommendations.json: {m.Name} has no preset."),
        m.Model ?? "", m.Ollama, m.LmStudio, m.Context, m.Score, m.Link, m.NeedsKey,
        new LocalizedText(
            m.Note?.GetValueOrDefault("fr") ?? throw new InvalidDataException($"recommendations.json: {m.Name} has no French note."),
            m.Note?.GetValueOrDefault("en") ?? throw new InvalidDataException($"recommendations.json: {m.Name} has no English note.")))
    {
        LmStudioDownload = m.LmStudioDownload,
        LmStudioQuantization = m.LmStudioQuantization,
        DownloadGb = m.DownloadGb,
        Variants = m.Variants ?? [],
    };

    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip };

    private sealed record File(string? Updated, List<ModelEntry>? Hosted, List<TierEntry>? Tiers);

    private sealed record TierEntry(int MinVideoMemoryGb, List<ModelEntry>? Models);

    private sealed record ModelEntry(string? Name, string? Preset, string? Model, string? Ollama, string? LmStudio, int? Context, double? Score,
        string? Link, bool NeedsKey, Dictionary<string, string>? Note, string? LmStudioDownload, string? LmStudioQuantization, double? DownloadGb,
        List<string>? Variants);
}

/// <summary>Models that need at least <see cref="MinVideoMemoryGb"/> GB of graphics memory.</summary>
public sealed record RecommendedTier(int MinVideoMemoryGb, IReadOnlyList<RecommendedModel> Models);

/// <param name="Preset">The <see cref="LlmPresets"/> id it is set up with (a local model: "ollama" when it has an Ollama tag, else "lmstudio").</param>
/// <param name="Model">The model id for hosted ones (empty: the player picks).</param>
/// <param name="Ollama">Its Ollama tag (<c>ollama pull &lt;tag&gt;</c>).</param>
/// <param name="LmStudio">What to search in LM Studio's model catalog.</param>
/// <param name="Context">The context to load it with (tokens).</param>
/// <param name="Score">The judge's average on the bench (out of 5).</param>
/// <param name="NeedsKey">Set up with an API key.</param>
public sealed record RecommendedModel(string Name, string Preset, string Model, string? Ollama, string? LmStudio, int? Context, double? Score,
    string? Link, bool NeedsKey, LocalizedText Note)
{
    /// <summary>What LM Studio downloads it from: a catalog id or a Hugging Face link (null: not downloadable through LM Studio).</summary>
    public string? LmStudioDownload { get; init; }

    /// <summary>The quantization to download from a Hugging Face link.</summary>
    public string? LmStudioQuantization { get; init; }

    /// <summary>About how much the download weighs (GB), told before it starts.</summary>
    public double? DownloadGb { get; init; }

    /// <summary>The models of a subscription the player ticks (Claude Code: haiku, sonnet, opus), each set up once; empty: one "Add" button.</summary>
    public IReadOnlyList<string> Variants { get; init; } = [];
}
