using System.Text.Json;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Game.Settings;

namespace Rpg.Systems.Srd521.Content;

/// <summary>
/// Loads the adventures, worlds and campaigns embedded in this assembly (Content/Adventures, Content/Worlds,
/// Content/Campaigns) and validates them against the rules. Shipped content is bilingual.
/// </summary>
public static class AdventureLoader
{
    /// <summary>The adventure given to content authors as the example: the first of <see cref="LoadEmbedded"/>.</summary>
    public const string AuthoringExample = "willowford-shrine";

    /// <summary>The shipped adventures, by level then id, the example given to content authors first (<see cref="AuthoringExample"/>).</summary>
    public static IReadOnlyList<Adventure> LoadEmbedded(IGameRules rules) =>
        [.. Load<Adventure>("Adventures", a => a.Id, a => a.Language is null ? a.Validate(rules, id => rules.Worlds.FirstOrDefault(w => w.Id == id)) : [$"{a.Id}: shipped content must be bilingual (no \"language\")."])
            .OrderBy(a => a.Id != AuthoringExample).ThenBy(a => a.Level).ThenBy(a => a.Id, StringComparer.Ordinal)];

    public static IReadOnlyList<WorldDefinition> LoadWorlds(IGameRules rules) =>
        Load<WorldDefinition>("Worlds", w => w.Id, w => w.Language is null ? w.Validate(rules) : [$"{w.Id}: shipped content must be bilingual (no \"language\")."]);

    /// <summary>The shipped campaigns, by level, the open worlds after the campaigns of their level, then by id (the first is the authoring example).</summary>
    public static IReadOnlyList<CampaignDefinition> LoadCampaigns(IGameRules rules) =>
        [.. Load<CampaignDefinition>("Campaigns", c => c.Id, c => c.Language is null
            ? c.Validate(rules.Worlds.FirstOrDefault(w => w.Id == c.World), id => rules.Adventures.FirstOrDefault(a => a.Id == id), rules)
            : [$"{c.Id}: shipped content must be bilingual (no \"language\")."])
            .OrderBy(c => c.Level).ThenBy(c => c.OpenWorld is not null).ThenBy(c => c.Id, StringComparer.Ordinal)];

    private static IReadOnlyList<T> Load<T>(string folder, Func<T, string> id, Func<T, IReadOnlyList<string>> validate)
    {
        var prefix = $"Rpg.Systems.Srd521.{folder}.";
        var assembly = typeof(AdventureLoader).Assembly;
        var items = new List<T>();
        var errors = new List<string>();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            T item;
            try
            {
                item = JsonSerializer.Deserialize<T>(stream, Adventure.JsonOptions) ?? throw new InvalidDataException("Empty file.");
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException)
            {
                throw new InvalidDataException($"{name[prefix.Length..]}: {ex.Message}", ex);
            }
            errors.AddRange(validate(item));
            items.Add(item);
        }
        foreach (var duplicate in items.GroupBy(id).Where(g => g.Count() > 1).Select(g => g.Key))
            errors.Add($"Duplicate id \"{duplicate}\".");
        if (errors.Count > 0)
            throw new InvalidDataException($"Invalid {folder.ToLowerInvariant()}:\n- " + string.Join("\n- ", errors));
        return items;
    }
}
