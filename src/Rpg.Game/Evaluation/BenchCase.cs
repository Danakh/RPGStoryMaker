using System.Text.Json;
using System.Text.Json.Serialization;
using Rpg.Localization;

namespace Rpg.Game.Evaluation;

/// <summary>
/// A reference game of the GM evaluation bench: the same character, setting, seed and player inputs replayed on every model
/// (<see cref="ReplayPolicy"/>), so their games differ only by the model. Written as JSON (comments allowed) in
/// <c>systems/&lt;Name&gt;/bench/</c>.
/// </summary>
public sealed record BenchCase
{
    /// <summary>Slug, unique among the cases of a system; names the result files.</summary>
    public string Id { get; init; } = "";

    /// <summary>The rule system id (<see cref="Core.Systems.IRuleSystem.Id"/>).</summary>
    public string System { get; init; } = "";

    public string Title { get; init; } = "";

    /// <summary>What the case puts to the test (for the reader of the comparison table).</summary>
    public string Description { get; init; } = "";

    /// <summary>"fr" or "en".</summary>
    [JsonPropertyName("language")]
    public string LanguageCode { get; init; } = "fr";

    /// <summary>The character (a pregenerated one: the same on every machine).</summary>
    public string Character { get; init; } = "";

    /// <summary>Companions going along with the character (ids or names), optional.</summary>
    public IReadOnlyList<string> Companions { get; init; } = [];

    public string? World { get; init; }
    public string? Campaign { get; init; }
    public string? Adventure { get; init; }
    public string? Premise { get; init; }

    public ulong Seed { get; init; } = 1;

    /// <summary>
    /// The player's inputs, in order. <see cref="Follow"/> lets the automatic player choose that one (the GM's suggestion, an
    /// exit…): the case then depends on the model's suggestions, which is sometimes the point (reaching the next scene at all).
    /// </summary>
    public IReadOnlyList<string> Inputs { get; init; } = [];

    /// <summary>An input chosen by the automatic player (<see cref="AutoPlay.SuggestionPolicy"/>) instead of a fixed text.</summary>
    public const string Follow = "@follow";

    [JsonIgnore]
    public Language Language => LanguageCode == "en" ? Language.English : Language.French;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    /// <summary>Reads and checks a case; <see cref="InvalidDataException"/> lists what is wrong.</summary>
    public static BenchCase Parse(string json)
    {
        var bench = JsonSerializer.Deserialize<BenchCase>(json, Options) ?? throw new InvalidDataException("Empty bench case.");
        var errors = bench.Validate();
        return errors.Count == 0 ? bench : throw new InvalidDataException($"Bench case \"{bench.Id}\": {string.Join("; ", errors)}");
    }

    public static BenchCase Load(string path)
    {
        try
        {
            return Parse(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            throw new InvalidDataException($"{path}: {ex.Message}", ex);
        }
    }

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (!Settings.SettingIds.IsSlug(Id))
            errors.Add("id must be a slug (lowercase letters, digits, dashes)");
        if (string.IsNullOrWhiteSpace(System))
            errors.Add("system is required");
        if (string.IsNullOrWhiteSpace(Character))
            errors.Add("character is required");
        if (LanguageCode is not ("fr" or "en"))
            errors.Add("language must be \"fr\" or \"en\"");
        if (Inputs.Count == 0)
            errors.Add("at least one input is required");
        if (Inputs.Any(string.IsNullOrWhiteSpace))
            errors.Add("inputs may not be empty");
        if (Campaign is not null && Adventure is not null)
            errors.Add("a campaign or an adventure, not both");
        return errors;
    }
}
