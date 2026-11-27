using Rpg.Localization;
using Rpg.Systems.Srd521.Combat;

namespace Rpg.Systems.Srd521.Features;

/// <summary>Abilities of the Cleric and the Druid at levels 11 to 15: Nature's Sanctuary (a Fight method, no other target).</summary>
internal static class ClericDruid11To15Abilities
{
    private static LocalizedText T(string french, string english) => new(french, english);

    public static IReadOnlyList<AbilityDefinition> All { get; } =
    [
        new()
        {
            Id = "natures-sanctuary",
            Name = T("Sanctuaire de dame Nature", "Nature's Sanctuary"),
            Scope = AbilityScope.Fight,
            Command = "sanctuaire nature",
            Aliases = ["sanctuairedamenature", "sanctuairenature", "naturessanctuary"],
            Summary = T("Action Magie, Forme sauvage : Abri partiel et Résistance de Protégé de dame Nature pour le groupe dans sa bande, 1 minute",
                "Magic action, Wild Shape: Half Cover and Nature's Ward's Resistance for the party in the Druid's band, 1 minute"),
            Label = (fight, _) => LocalizedText.Create(l => l.Pick($"Sanctuaire de dame Nature (×{fight.RemainingWildShapes})", $"Nature's Sanctuary (×{fight.RemainingWildShapes})")),
            Hint = (_, _) => T("Action Magie, Forme sauvage : Abri partiel et Résistance pour le groupe dans la bande, 1 minute", "Magic action, Wild Shape: Half Cover and Resistance for the party in the band, 1 minute"),
            FightCheck = (fight, _) => fight.CanNaturesSanctuary(),
            FightRun = (fight, _) => fight.NaturesSanctuary(),
            TacticPhase = AbilityTacticPhase.Magic,
            TacticRank = 1,
            Tactic = (fight, pc) => fight.NaturesSanctuaryWorthwhile(pc) ? new AbilityUse() : null,
        },
    ];
}
