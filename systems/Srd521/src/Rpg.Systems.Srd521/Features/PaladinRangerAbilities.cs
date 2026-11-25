using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Features;

/// <summary>Abilities of the Paladin and the Ranger at levels 6 to 10: Abjure Foes (a Fight method, several targets) and Tireless (registry, both in fights and outside).</summary>
internal static class PaladinRangerAbilities
{
    private static LocalizedText T(string french, string english) => new(french, english);

    public static IReadOnlyList<AbilityDefinition> All { get; } =
    [
        new()
        {
            Id = "abjure-foes",
            Name = Fight.AbjureFoesName,
            Scope = AbilityScope.Fight,
            Command = "abjuration",
            Aliases = ["abjuration", "abjurer", "abjure", "abjurefoes"],
            Owned = stats => stats.ChannelDivinityEffects.Contains("abjureFoes"),
            Summary = T("Conduit divin : jusqu’à Cha adversaires à 18 m, JS de Sagesse ou Effrayés 1 minute (jusqu’aux dégâts)",
                "Channel Divinity: up to Cha enemies within 60 feet, Wisdom save or Frightened for 1 minute (until damage)"),
            Label = (fight, _) => LocalizedText.Create(l => l.Pick($"Abjuration d’ennemis (×{fight.RemainingChannelDivinity})", $"Abjure Foes (×{fight.RemainingChannelDivinity})")),
            Hint = (_, _) => T("Action Magie, Conduit divin : adversaires Effrayés (JS de Sagesse)", "Magic action, Channel Divinity: enemies Frightened (Wisdom save)"),
            FightCheck = (fight, _) => fight.CanAbjureFoes(),
            FightRun = (fight, _) => fight.AbjureFoes(),
            TacticPhase = AbilityTacticPhase.Channel,
            TacticRank = 3,
            Tactic = (fight, pc) => fight.AbjureWorthwhile(pc) ? new AbilityUse() : null,
        },
        new()
        {
            Id = "tireless",
            Name = T("Infatigable", "Tireless"),
            Command = "infatigable",
            Aliases = ["infatigable", "tireless"],
            Cost = AbilityCost.MagicAction,
            Rolls = true,
            Feature = stats => stats.Tireless,
            NoUseLeft = T("Plus d’utilisation d’Infatigable (Repos long nécessaire).", "No Tireless use left (Long Rest needed)."),
            Summary = T("Action Magie : 1d8 + modificateur de Sagesse points de vie temporaires", "Magic action: 1d8 + Wisdom modifier Temporary Hit Points"),
            Label = (fight, _) => fight.Stats().Tireless is { } feature
                ? LocalizedText.Create(l => l.Pick($"Infatigable (×{fight.Stats().RemainingUses(feature)})", $"Tireless (×{fight.Stats().RemainingUses(feature)})"))
                : T("Infatigable", "Tireless"),
            Hint = (_, _) => T("Action Magie : 1d8 + Sag PV temporaires", "Magic action: 1d8 + Wis Temporary HP"),
            Run = (context, _, feature) =>
            {
                context.Sheet = context.Sheet.WithExpendedUse(feature.Id);
                int roll = context.Random.NextInt(1, 8);
                int wisdom = context.Stats.AbilityModifier(Ability.Wisdom);
                int total = Math.Max(1, roll + wisdom);
                context.GiveTemporaryHitPoints(total);
                context.Say(LocalizedText.Create(l => l.Pick(
                    $"{context.ActorName[l]} — {feature.Name[l]} : 1d8 [{roll}] {RulesText.Signed(wisdom)} = {total} PV temporaires.",
                    $"{context.ActorName[l]} — {feature.Name[l]}: 1d8 [{roll}] {RulesText.Signed(wisdom)} = {total} Temporary HP.")));
            },
            TacticPhase = AbilityTacticPhase.Buff,
            TacticRank = 6,
            Tactic = (_, pc) => pc.Bloodied && pc.TemporaryHitPoints == 0 && !pc.ActionUsed ? new AbilityUse() : null,
        },
    ];
}
