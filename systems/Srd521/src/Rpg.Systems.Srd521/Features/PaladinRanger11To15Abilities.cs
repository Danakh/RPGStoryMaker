using Rpg.Localization;
using Rpg.Systems.Srd521.Combat;

namespace Rpg.Systems.Srd521.Features;

/// <summary>Abilities of the Paladin and the Ranger at levels 11 to 15: Nature's Veil (a Fight method, no other target).</summary>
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
            FightCheck = (fight, _) => fight.CanNaturesVeil(),
            FightRun = (fight, _) => fight.NaturesVeil(),
            TacticPhase = AbilityTacticPhase.Buff,
            TacticRank = 7,
            Tactic = (fight, pc) => fight.NaturesVeilWorthwhile(pc) ? new AbilityUse() : null,
        },
    ];
}
