using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Features;

/// <summary>Abilities of the Paladin and the Ranger at levels 6 to 10: Abjure Foes (several targets) and Tireless (registry, both in fights and outside).</summary>
internal static class PaladinRangerAbilities
{
    private static LocalizedText T(string french, string english) => new(french, english);

    /// <summary>Abjure Foes's targets: up to the Charisma modifier (at least one) of the enemies it could frighten, the most dangerous first.</summary>
    private static List<AbilityTarget> AbjureTargets(IRulesContext context)
    {
        var turn = context.Turn!;
        int count = Math.Max(1, context.Stats.AbilityModifier(Ability.Charisma));
        return [.. context.Enemies.Where(e => turn.Find(e) is { Incapacitated: false, AbjuredUntilRound: 0 } c
                && !c.Conditions.Has(Conditions.Condition.Frightened) && !turn.Immune(c, Conditions.Condition.Frightened))
            .OrderByDescending(e => Fight.ExperienceOf(turn.Find(e))).Take(count)];
    }

    public static IReadOnlyList<AbilityDefinition> All { get; } =
    [
        new()
        {
            Id = "abjure-foes",
            Name = Fight.AbjureFoesName,
            Scope = AbilityScope.Fight,
            Command = "abjuration",
            Aliases = ["abjuration", "abjurer", "abjure", "abjurefoes"],
            Feature = stats => stats.ChannelDivinityEffects.Contains("abjureFoes") ? stats.ChannelDivinity : null,
            NoUseLeft = T("Plus d’utilisation de Conduit divin (repos nécessaire).", "No Channel Divinity use left (rest needed)."),
            Cost = AbilityCost.MagicAction,
            Summary = T("Conduit divin : jusqu’à Cha adversaires à 18 m, JS de Sagesse ou Effrayés 1 minute (jusqu’aux dégâts)",
                "Channel Divinity: up to Cha enemies within 60 feet, Wisdom save or Frightened for 1 minute (until damage)"),
            Label = (fight, _) => LocalizedText.Create(l => l.Pick($"Abjuration d’ennemis (×{fight.RemainingChannelDivinity})", $"Abjure Foes (×{fight.RemainingChannelDivinity})")),
            Hint = (_, _) => T("Action Magie, Conduit divin : adversaires Effrayés (JS de Sagesse)", "Magic action, Channel Divinity: enemies Frightened (Wisdom save)"),
            Check = (context, _, _) => AbjureTargets(context).Count == 0 ? T("Aucun adversaire à effrayer.", "No enemy to frighten.") : null,
            // Up to Charisma-modifier enemies (the most dangerous first) make a Wisdom save (the spell save DC) or are
            // Frightened for 1 minute or until they take damage; an abjured enemy moves or acts on its turn, not both.
            Run = (context, _, feature) =>
            {
                context.Sheet = context.Sheet.WithExpendedUse(feature!.Id);
                int dc = context.Stats.SpellSaveDc(Ability.Charisma);
                context.Say(LocalizedText.Create(l => $"{context.ActorName[l]} — {feature.Name[l]}, {Fight.AbjureFoesName[l]}."));
                foreach (var target in AbjureTargets(context))
                {
                    if (context.Save(target, Ability.Wisdom, dc, Conditions.Condition.Frightened, magical: true))
                        continue;
                    context.Inflict(target, Conditions.Condition.Frightened, Fight.AbjureFoesName);
                    var abjured = context.Turn!.Find(target);
                    if (abjured.Conditions.Has(Conditions.Condition.Frightened))
                        abjured.AbjuredUntilRound = context.Turn.Round + 10;
                }
            },
            // When at least two enemies could be frightened.
            TacticPhase = AbilityTacticPhase.Channel,
            TacticRank = 3,
            Tactic = (fight, pc) => !pc.ActionUsed && AbjureTargets(fight.RulesContext).Count >= 2 ? new AbilityUse() : null,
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
                context.Sheet = context.Sheet.WithExpendedUse(feature!.Id);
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
