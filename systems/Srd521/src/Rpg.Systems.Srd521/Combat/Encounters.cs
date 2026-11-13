using System.Text.RegularExpressions;
using Rpg.Localization;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>Finding monsters by id or name and parsing enemy lists such as "2 goblin-warrior, wolf:far" or "2 Combattant gobelin, Loup".</summary>
public static partial class Encounters
{
    /// <summary>Monster by id or by name in either language (case, accents and spacing ignored), singular or plural ("loups").</summary>
    public static MonsterDefinition? FindMonster(RulesCatalog catalog, string text)
    {
        var key = RulesText.Normalize(text);
        if (key.Length == 0)
            return null;
        bool Matches(MonsterDefinition m, string k) =>
            RulesText.Normalize(m.Id) == k || RulesText.Normalize(m.Name.French) == k || RulesText.Normalize(m.Name.English) == k;
        // Summoned stat blocks (Find Steed's steed) are never foes.
        var foes = catalog.Monsters.Values.Where(m => !m.Summoned).ToList();
        return foes.FirstOrDefault(m => Matches(m, key))
            ?? (key.EndsWith('s') || key.EndsWith('x') ? foes.FirstOrDefault(m => Matches(m, key[..^1])) : null);
    }

    /// <summary>
    /// Comma-separated groups: "[count] monster[:range]", e.g. "2 goblin-warrior, wolf:far", "2x squelette:loin".
    /// <paramref name="defaultRange"/> applies to groups without a range.
    /// </summary>
    public static IReadOnlyList<EnemyGroup> Parse(RulesCatalog catalog, string text, CombatRange defaultRange = CombatRange.Near)
    {
        var groups = new List<EnemyGroup>();
        foreach (var part in text.Split([',', ';', '+'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var match = GroupPattern().Match(part);
            var name = match.Groups["name"].Value.Trim();
            var range = defaultRange;
            if (match.Groups["range"].Success && !CombatRanges.TryParse(match.Groups["range"].Value, out range))
                throw new LocalizedException($"Distance inconnue : « {match.Groups["range"].Value} » (contact, proche ou loin).",
                    $"Unknown distance: \"{match.Groups["range"].Value}\" (melee, near or far).");
            int count = match.Groups["count"].Success ? int.Parse(match.Groups["count"].Value, System.Globalization.CultureInfo.InvariantCulture) : 1;
            if (count is < 1 or > 20)
                throw new LocalizedException("Entre 1 et 20 adversaires par groupe.", "Between 1 and 20 enemies per group.");
            var monster = FindMonster(catalog, name) ?? throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"Monstre inconnu : « {name} ». Monstres : {string.Join(", ", catalog.Monsters.Values.Select(m => m.Name[l]))}.",
                $"Unknown monster: \"{name}\". Monsters: {string.Join(", ", catalog.Monsters.Values.Select(m => m.Name[l]))}.")));
            groups.Add(new EnemyGroup(monster.Id, count, range));
        }
        if (groups.Count == 0)
            throw new LocalizedException("Aucun adversaire indiqué.", "No enemy given.");
        return groups;
    }

    [GeneratedRegex(@"^(?:(?<count>\d+)\s*[x×*]?\s+|(?<count>\d+)\s*[x×*])?(?<name>[^:]+?)(?:\s*:\s*(?<range>.+))?$", RegexOptions.IgnoreCase)]
    private static partial Regex GroupPattern();
}
