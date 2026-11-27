using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Combat;

namespace Rpg.Systems.Srd521.Features;

/// <summary>Abilities of the Paladin at levels 16 to 20: Holy Nimbus (Oath of Devotion level 20, a Fight method, both ends of the turn economy).</summary>
internal static class PaladinRanger16To20Abilities
{
    public static IReadOnlyList<AbilityDefinition> All { get; } =
    [
        new()
        {
            Id = "holy-nimbus",
            Name = new("Nimbe sacré", "Holy Nimbus"),
            Scope = AbilityScope.Fight,
            Command = "nimbe",
            Aliases = ["nimbe", "nimbesacre", "holynimbus", "nimbus"],
            Owned = stats => stats.HolyNimbus is not null,
            Summary = new("Action Bonus (une fois par Repos long) : les ennemis débutant leur tour dans l’Aura de protection subissent des dégâts radiants (Cha + maîtrise) pendant 10 minutes",
                "Bonus Action (once per Long Rest): enemies starting their turn in the Aura of Protection take Radiant damage (Cha + Proficiency Bonus) for 10 minutes"),
            Label = (fight, _) => new LocalizedText("Nimbe sacré", "Holy Nimbus"),
            Hint = (_, _) => new("Action Bonus : Aura de protection → dégâts radiants aux ennemis qui y débutent leur tour", "Bonus Action: Aura of Protection → Radiant damage to enemies starting their turn there"),
            FightCheck = (fight, _) => fight.CanHolyNimbus(),
            FightRun = (fight, _) => fight.HolyNimbus(),
            TacticPhase = AbilityTacticPhase.Buff,
            TacticRank = 7,
            Tactic = (fight, pc) => fight.HolyNimbusWorthwhile(pc) && !pc.BonusActionUsed ? new AbilityUse() : null,
        },
    ];
}
