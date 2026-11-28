using Rpg.Localization;
using Rpg.Systems.Srd521.Combat;

namespace Rpg.Systems.Srd521.Features;

/// <summary>
/// Abilities of the Cleric and the Druid at levels 16 to 20: Nature Magician (Archdruid, level 20 — a Fight method, no
/// other target; a strategic trade-off left to the player, so the automatic turn does not use it).
/// </summary>
internal static class ClericDruid16To20Abilities
{
    private static LocalizedText T(string french, string english) => new(french, english);

    public static IReadOnlyList<AbilityDefinition> All { get; } =
    [
        new()
        {
            Id = "nature-magician",
            Name = T("Mage de dame Nature", "Nature Magician"),
            Scope = AbilityScope.Fight,
            Command = "mage nature",
            Aliases = ["magedamenature", "magenature", "naturemagician"],
            Summary = T("Pas d’action : convertit des utilisations de Forme sauvage en un emplacement de sort (2 niveaux par utilisation), une fois par Repos long",
                "No action: converts Wild Shape uses into one spell slot (2 spell levels per use), once per Long Rest"),
            ParseOption = words => words.FirstOrDefault(),
            Options = fight => [.. Enumerable.Range(1, fight.RemainingWildShapes).Select(n => n.ToString()).Where(n => fight.CanNatureMagician(n) is null)],
            Label = (_, option) => option is null ? T("Mage de dame Nature", "Nature Magician")
                : LocalizedText.Create(l => l.Pick($"Mage de dame Nature ({option} → emplacement niveau {int.Parse(option) * 2})", $"Nature Magician ({option} → level {int.Parse(option) * 2} slot)")),
            Hint = (_, _) => T("Pas d’action : convertit des utilisations de Forme sauvage en un emplacement de sort, une fois par Repos long",
                "No action: converts Wild Shape uses into one spell slot, once per Long Rest"),
            FightCheck = (fight, option) => fight.CanNatureMagician(option),
            FightRun = (fight, option) => fight.NatureMagician(option),
        },
    ];
}
