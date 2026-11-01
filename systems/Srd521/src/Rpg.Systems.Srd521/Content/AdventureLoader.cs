using Rpg.Game.Adventures;
using Rpg.Game.Rules;

namespace Rpg.Systems.Srd521.Content;

/// <summary>Loads the adventures embedded in this assembly (Content/Adventures/*.json) and validates them against the rules.</summary>
public static class AdventureLoader
{
    private const string Prefix = "Rpg.Systems.Srd521.Adventures.";

    public static IReadOnlyList<Adventure> LoadEmbedded(IGameRules rules)
    {
        var assembly = typeof(AdventureLoader).Assembly;
        var adventures = new List<Adventure>();
        var errors = new List<string>();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            Adventure adventure;
            try
            {
                adventure = Adventure.Parse(stream);
            }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidDataException)
            {
                throw new InvalidDataException($"{name[Prefix.Length..]}: {ex.Message}", ex);
            }
            errors.AddRange(adventure.Validate(rules));
            adventures.Add(adventure);
        }
        foreach (var id in adventures.GroupBy(a => a.Id).Where(g => g.Count() > 1).Select(g => g.Key))
            errors.Add($"Duplicate adventure id \"{id}\".");
        if (errors.Count > 0)
            throw new InvalidDataException("Invalid adventures:\n- " + string.Join("\n- ", errors));
        return adventures;
    }
}
