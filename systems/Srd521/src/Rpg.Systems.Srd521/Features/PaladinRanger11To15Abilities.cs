using Rpg.Localization;
using Rpg.Systems.Srd521.Combat;

namespace Rpg.Systems.Srd521.Features;

/// <summary>Abilities of the Paladin and the Ranger at levels 11 to 15: Nature's Veil (no other target).</summary>
internal static class PaladinRanger11To15Abilities
{
    private static LocalizedText T(string french, string english) => new(french, english);

    public static IReadOnlyList<AbilityDefinition> All { get; } =
    [
        new()
        {
            Id = "natures-veil",
            Name = T("Voile de la nature", "Nature's Veil"),
            Scope = AbilityScope.Fight,
            Command = "voile",
            Aliases = ["voile", "voiledelanature", "naturesveil", "veil"],
            Summary = T("Action Bonus : Invisible jusqu’à la fin de votre tour suivant", "Bonus Action: Invisible until the end of your next turn"),
            Label = (fight, _) => fight.Stats().NaturesVeil is { } feature
                ? LocalizedText.Create(l => l.Pick($"Voile de la nature (×{fight.Stats().RemainingUses(feature)})", $"Nature's Veil (×{fight.Stats().RemainingUses(feature)})"))
                : T("Voile de la nature", "Nature's Veil"),
            Hint = (_, _) => T("Action Bonus : Invisible jusqu’à la fin de votre tour suivant", "Bonus Action: Invisible until the end of your next turn"),
            Feature = stats => stats.NaturesVeil,
            NoUseLeft = T("Plus d’utilisation de Voile de la nature (Repos long nécessaire).", "No Nature's Veil use left (Long Rest needed)."),
            Cost = AbilityCost.BonusAction,
            Check = (context, _, _) => context.Turn!.Actor.Conditions.Has(Conditions.Condition.Invisible) ? T("Déjà Invisible.", "Already Invisible.") : null,
            // Invisible until the end of the Ranger's next turn (Fight.EndNaturesVeilIfDue).
            Run = (context, _, feature) =>
            {
                context.Sheet = context.Sheet.WithExpendedUse(feature!.Id);
                var pc = context.Turn!.Actor;
                pc.Conditions = pc.Conditions.With(Conditions.Condition.Invisible);
                pc.NaturesVeilUntilRound = context.Turn.Round + 1;
                context.Say(LocalizedText.Create(l => l.Pick($"{context.ActorName[l]} — {feature.Name[l]} : Invisible jusqu’à la fin de son tour suivant.",
                    $"{context.ActorName[l]} — {feature.Name[l]}: Invisible until the end of their next turn.")));
            },
            TacticPhase = AbilityTacticPhase.Buff,
            TacticRank = 7,
            Tactic = (fight, pc) => fight.NaturesVeilWorthwhile(pc) ? new AbilityUse() : null,
        },
    ];
}
