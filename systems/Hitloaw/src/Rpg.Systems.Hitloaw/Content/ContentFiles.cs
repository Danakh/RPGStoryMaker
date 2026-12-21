using System.Text.Json;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Game.Settings;

namespace Rpg.Systems.Hitloaw.Content;

/// <summary>The worlds and adventures embedded in this assembly, checked against the rules when loaded.</summary>
internal static class ContentFiles
{
    public static IReadOnlyList<Adventure> LoadAdventures(IGameRules rules) =>
        [.. Load<Adventure>("Adventures", a => a.Language is null ? a.Validate(rules, id => rules.Worlds.FirstOrDefault(w => w.Id == id)) : [$"{a.Id}: shipped content must be bilingual."])
            .OrderBy(a => a.Level).ThenBy(a => a.Id, StringComparer.Ordinal)];

    public static IReadOnlyList<WorldDefinition> LoadWorlds(IGameRules rules) =>
        Load<WorldDefinition>("Worlds", w => w.Language is null ? w.Validate(rules) : [$"{w.Id}: shipped content must be bilingual."]);

    private static List<T> Load<T>(string folder, Func<T, IReadOnlyList<string>> validate)
    {
        var prefix = $"Rpg.Systems.Hitloaw.{folder}.";
        var assembly = typeof(ContentFiles).Assembly;
        var items = new List<T>();
        var errors = new List<string>();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            try
            {
                var item = JsonSerializer.Deserialize<T>(stream, Adventure.JsonOptions) ?? throw new InvalidDataException("Empty file.");
                errors.AddRange(validate(item));
                items.Add(item);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"{name[prefix.Length..]}: {ex.Message}", ex);
            }
        }
        if (errors.Count > 0)
            throw new InvalidDataException($"Invalid {folder.ToLowerInvariant()}:\n- " + string.Join("\n- ", errors));
        return items;
    }
}
