using Rpg.Localization;
using Rpg.Systems.Srd521.Combat;

namespace Rpg.Systems.Srd521.Features;

/// <summary>
/// Abilities of the Wizard and the Sorcerer at levels 11 to 15: Dragon Wings. Overchannel
/// (Evoker level 14) is not here: like Metamagic, it is a <c>CastSpell</c> option, not a standalone action (see
/// <c>Combat/FightWizardSorcerer11To15.cs</c>).
/// </summary>
internal static class WizardSorcerer11To15Abilities
{
    private static LocalizedText T(string french, string english) => new(french, english);

    public static IReadOnlyList<AbilityDefinition> All { get; } =
    [
        new()
        {
            Id = "dragon-wings",
            Name = T("Ailes de dragon", "Dragon Wings"),
            Scope = AbilityScope.Fight,
            Command = "ailes",
            Aliases = ["ailes", "ailesdedragon", "dragonwings", "wings"],
            Summary = T("Action Bonus : Vitesse de vol de 18 m pendant 1 heure", "Bonus Action: a Fly Speed of 60 feet for 1 hour"),
            Label = (fight, _) => fight.Stats().DragonWings is { } feature
                ? LocalizedText.Create(l => l.Pick($"Ailes de dragon (×{fight.Stats().RemainingUses(feature)})", $"Dragon Wings (×{fight.Stats().RemainingUses(feature)})"))
                : T("Ailes de dragon", "Dragon Wings"),
            Hint = (_, _) => T("Action Bonus : Vitesse de vol de 18 m pendant 1 heure", "Bonus Action: a Fly Speed of 60 feet for 1 hour"),
            Feature = stats => stats.DragonWings,
            NoUseLeft = T("Plus d’utilisation d’Ailes de dragon (Repos long nécessaire).", "No Dragon Wings use left (Long Rest needed)."),
            Cost = AbilityCost.BonusAction,
            Check = (context, _, _) => context.Turn!.Actor.DragonWingsActive ? T("Les Ailes de dragon sont déjà actives.", "Dragon Wings are already active.") : null,
            // A Fly Speed for the fight (told beyond it).
            Run = (context, _, feature) =>
            {
                context.Sheet = context.Sheet.WithExpendedUse(feature!.Id);
                context.Turn!.Actor.DragonWingsActive = true;
                context.Say(LocalizedText.Create(l => l.Pick($"{context.ActorName[l]} — Ailes de dragon : Vitesse de vol de 18 m pendant 1 heure.",
                    $"{context.ActorName[l]} — Dragon Wings: a Fly Speed of 60 feet for 1 hour.")));
            },
            // Not used by the automatic turn: a Fly Speed has no quantifiable combat benefit in this engine's band-based
            // fights (mobility and narration only), the same simplification as Roving (levels 6–10).
        },
    ];
}
