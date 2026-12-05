using Rpg.Localization;
using Rpg.Systems.Srd521.Combat;

namespace Rpg.Systems.Srd521.Features;

/// <summary>Abilities of the Cleric and the Druid at levels 11 to 15: Nature's Sanctuary (no other target).</summary>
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
            Owned = stats => stats.NaturesSanctuarySource is not null,
            Cost = AbilityCost.MagicAction,
            Check = (context, _, _) => WildShapeUses.CanSpend(context.Stats) ? null : T("Plus d’utilisation de Forme sauvage (repos nécessaire).", "No Wild Shape use left (rest needed)."),
            // For 1 minute (game's rule on bands, as the Paladin's auras: the party's side standing in the Druid's own band),
            // the Druid and their allies there have Half Cover and the current Resistance of Nature's Ward, until the Druid is
            // Incapacitated or dies (Fight.NaturesSanctuaryCovers). The Bonus Action moving the area is not modeled (the band
            // it covers already follows the Druid).
            Run = (context, _, _) =>
            {
                WildShapeUses.Spend(context);
                context.Turn!.Actor.NaturesSanctuaryUntilRound = context.Turn.Round + 10;
                var source = context.Stats.NaturesSanctuarySource!;
                context.Say(LocalizedText.Create(l => l.Pick(
                    $"{context.ActorName[l]} — {source[l]} (une utilisation de Forme sauvage) : {context.ActorName[l]} et ses alliés dans sa bande ont l’Abri partiel et la Résistance de Protégé de dame Nature pendant 1 minute.",
                    $"{context.ActorName[l]} — {source[l]} (a use of Wild Shape): {context.ActorName[l]} and their allies in their band have Half Cover and Nature's Ward's Resistance for 1 minute.")));
            },
            TacticPhase = AbilityTacticPhase.Magic,
            TacticRank = 1,
            Tactic = (fight, pc) => fight.NaturesSanctuaryWorthwhile(pc) ? new AbilityUse() : null,
        },
    ];
}
