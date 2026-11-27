using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Combat;

namespace Rpg.Systems.Srd521.Features;

/// <summary>
/// Abilities of the martial classes at levels 11 to 15: Intimidating Presence (Path of the Berserker level 14; its rules
/// touch the fight directly, so it names <see cref="Fight"/> methods). Brutal Strike's and Cunning Strike's new effects
/// (Improved Brutal Strike, Improved Cunning Strike, Devious Strikes) extend the level 1–10 registry entries in
/// <see cref="MartialAbilities"/> and <see cref="FightAbilities"/> instead of adding new ones.
/// </summary>
internal static class Martial11To15Abilities
{
    private static LocalizedText T(string french, string english) => new(french, english);

    public static IReadOnlyList<AbilityDefinition> All { get; } =
    [
        new()
        {
            Id = "intimidating-presence",
            Name = Fight.IntimidatingPresenceName,
            Scope = AbilityScope.Fight,
            Command = "intimidating presence",
            Aliases = ["presence", "presenceintimidante", "intimidating", "intimidatingpresence"],
            Owned = stats => stats.IntimidatingPresence is not null,
            Cost = AbilityCost.BonusAction,
            Summary = T("Action Bonus : chaque adversaire à portée effectue un JS de Sagesse ou subit l’état Effrayé pendant 1 minute", "Bonus Action: every enemy within reach makes a Wisdom save or is Frightened for 1 minute"),
            Label = (_, _) => Fight.IntimidatingPresenceName,
            Hint = (_, _) => T("Action Bonus : JS de Sagesse (DD 8 + Force + maîtrise) ou Effrayé 1 minute", "Bonus Action: Wisdom save (DC 8 + Strength + Proficiency) or Frightened 1 minute"),
            NoUseLeft = T("Plus d’utilisation de Présence intimidante (Repos long, ou dépenser une utilisation de Rage).", "No Intimidating Presence use left (Long Rest, or spend a use of Rage)."),
            FightCheck = (fight, _) => fight.CanIntimidatingPresence(),
            FightRun = (fight, _) => fight.IntimidatingPresence(),
            TacticPhase = AbilityTacticPhase.Opening,
            TacticRank = 2,
            Tactic = (fight, pc) => fight.IntimidatingPresenceWorthwhile(pc) ? new AbilityUse() : null,
        },
    ];
}
