using System.Reflection;
using System.Text.Json;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;

namespace Rpg.Game.Settings;

/// <summary>
/// The adventures, worlds and campaigns a rule system ships in its assembly, as resources
/// "&lt;prefix&gt;.Adventures.&lt;file&gt;.json", "&lt;prefix&gt;.Worlds.…" and "&lt;prefix&gt;.Campaigns.…", validated against its rules when
/// loaded. Shipped content is bilingual. <see cref="IGameRules"/> loads it lazily: validating adventures reads the worlds.
/// </summary>
/// <param name="prefix">First part of the resource names, the root namespace of the system by convention.</param>
public sealed class EmbeddedContent(Assembly assembly, string prefix)
{
    /// <summary>By level then id, after <paramref name="authoringExample"/>: the first one is given to content authors as the example.</summary>
    public IReadOnlyList<Adventure> Adventures(IGameRules rules, string? authoringExample = null) =>
        [.. Load<Adventure>("Adventures", a => a.Id, a => a.Language, a => a.Validate(rules, id => rules.Worlds.FirstOrDefault(w => w.Id == id)))
            .OrderBy(a => a.Id != authoringExample).ThenBy(a => a.Level).ThenBy(a => a.Id, StringComparer.Ordinal)];

    public IReadOnlyList<WorldDefinition> Worlds(IGameRules rules) =>
        Load<WorldDefinition>("Worlds", w => w.Id, w => w.Language, w => w.Validate(rules));

    /// <summary>By level, the open worlds after the campaigns of their level, then by id (the first is the authoring example).</summary>
    public IReadOnlyList<CampaignDefinition> Campaigns(IGameRules rules) =>
        [.. Load<CampaignDefinition>("Campaigns", c => c.Id, c => c.Language,
                c => c.Validate(rules.Worlds.FirstOrDefault(w => w.Id == c.World), id => rules.Adventures.FirstOrDefault(a => a.Id == id), rules))
            .OrderBy(c => c.Level).ThenBy(c => c.OpenWorld is not null).ThenBy(c => c.Id, StringComparer.Ordinal)];

    /// <summary>The frames of the generic quests ("&lt;prefix&gt;.Quests.…"), by id.</summary>
    public IReadOnlyList<Quests.QuestFrame> QuestFrames() =>
        [.. Load<Quests.QuestFrame>("Quests", q => q.Id, _ => null, q => q.Validate()).OrderBy(q => q.Id, StringComparer.Ordinal)];

    private List<T> Load<T>(string folder, Func<T, string> id, Func<T, object?> language, Func<T, IReadOnlyList<string>> validate)
    {
        var start = $"{prefix}.{folder}.";
        var items = new List<T>();
        var errors = new List<string>();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(start, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            T item;
            try
            {
                item = JsonSerializer.Deserialize<T>(stream, Adventure.JsonOptions) ?? throw new InvalidDataException("Empty file.");
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException)
            {
                throw new InvalidDataException($"{name[start.Length..]}: {ex.Message}", ex);
            }
            errors.AddRange(language(item) is null ? validate(item) : [$"{id(item)}: shipped content must be bilingual (no \"language\")."]);
            items.Add(item);
        }
        foreach (var duplicate in items.GroupBy(id).Where(g => g.Count() > 1).Select(g => g.Key))
            errors.Add($"Duplicate id \"{duplicate}\".");
        if (errors.Count > 0)
            throw new InvalidDataException($"Invalid {folder.ToLowerInvariant()}:\n- " + string.Join("\n- ", errors));
        return items;
    }
}
