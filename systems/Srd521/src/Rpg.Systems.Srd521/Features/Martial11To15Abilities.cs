using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Combat;

namespace Rpg.Systems.Srd521.Features;

/// <summary>
/// Abilities of the martial classes at levels 11 to 15: Intimidating Presence (Path of the Berserker level 14). Brutal Strike's and Cunning Strike's new effects
/// (Improved Brutal Strike, Improved Cunning Strike, Devious Strikes) extend the level 1–10 registry entries in
/// <see cref="MartialAbilities"/> and <see cref="FightAbilities"/> instead of adding new ones.
/// </summary>
internal static class Martial11To15Abilities
{
    private static LocalizedText T(string french, string english) => new(french, english);

    /// <summary>The enemies Intimidating Presence could frighten: not far, not Incapacitated, not already Frightened nor immune.</summary>
    private static List<AbilityTarget> IntimidatingPresenceTargets(IRulesContext context)
    {
        var turn = context.Turn!;
        return [.. context.Enemies.Where(e => e.Feet <= 30 && turn.Find(e) is { Incapacitated: false } c
            && !c.Conditions.Has(Conditions.Condition.Frightened) && !turn.Immune(c, Conditions.Condition.Frightened))];
    }

    public static IReadOnlyList<AbilityDefinition> All { get; } =
    [
        new()
        {
            Id = "intimidating-presence",
            Name = Fight.IntimidatingPresenceName,
            Scope = AbilityScope.Fight,
            Command = "intimidating presence",
            Aliases = ["presence", "presenceintimidante", "intimidating", "intimidatingpresence"],
            Feature = stats => stats.IntimidatingPresence,
            Cost = AbilityCost.BonusAction,
            Summary = T("Action Bonus : chaque adversaire à portée effectue un JS de Sagesse ou subit l’état Effrayé pendant 1 minute", "Bonus Action: every enemy within reach makes a Wisdom save or is Frightened for 1 minute"),
            Label = (_, _) => Fight.IntimidatingPresenceName,
            Hint = (_, _) => T("Action Bonus : JS de Sagesse (DD 8 + Force + maîtrise) ou Effrayé 1 minute", "Bonus Action: Wisdom save (DC 8 + Strength + Proficiency) or Frightened 1 minute"),
            NoUseLeft = T("Plus d’utilisation de Présence intimidante (Repos long, ou dépenser une utilisation de Rage).", "No Intimidating Presence use left (Long Rest, or spend a use of Rage)."),
            Check = (context, _, _) => IntimidatingPresenceTargets(context).Count == 0 ? T("Aucun adversaire à effrayer.", "No enemy to frighten.") : null,
            // Every enemy within reach makes a Wisdom save (DC 8 + Strength modifier + Proficiency Bonus) or is Frightened for
            // 1 minute, repeating the save at the end of its turns.
            Run = (context, _, feature) =>
            {
                context.Sheet = context.Sheet.WithExpendedUse(feature!.Id);
                int dc = 8 + context.Stats.AbilityModifier(Ability.Strength) + context.Stats.ProficiencyBonus;
                context.Say(LocalizedText.Create(l => $"{context.ActorName[l]} — {Fight.IntimidatingPresenceName[l]}."));
                foreach (var target in IntimidatingPresenceTargets(context))
                    if (!context.Save(target, Ability.Wisdom, dc, Conditions.Condition.Frightened))
                        context.Inflict(target, Conditions.Condition.Frightened, Fight.IntimidatingPresenceName);
            },
            // When at least two enemies could be frightened.
            TacticPhase = AbilityTacticPhase.Opening,
            TacticRank = 2,
            Tactic = (fight, pc) => !pc.BonusActionUsed && IntimidatingPresenceTargets(fight.RulesContext).Count >= 2 ? new AbilityUse() : null,
        },
    ];
}
