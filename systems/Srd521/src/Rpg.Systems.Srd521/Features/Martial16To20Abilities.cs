using Rpg.Localization;
using Rpg.Systems.Srd521.Combat;

namespace Rpg.Systems.Srd521.Features;

/// <summary>
/// Activated abilities of the martial classes at levels 16 to 20: Quivering Palm and ending it (Warrior of the Open Hand
/// level 17), Superior Defense (Monk level 18). Indomitable Might, Improved Brutal Strike (greater), Thief's Reflexes,
/// Elusive, Survivor and Stroke of Luck need no registry entry (automatic, or extensions of an existing one): see
/// <see cref="Rpg.Systems.Srd521.Combat.FightMartial16To20"/>.
/// </summary>
internal static class Martial16To20Abilities
{
    private static LocalizedText T(string french, string english) => new(french, english);

    public static IReadOnlyList<AbilityDefinition> All { get; } =
    [
        new()
        {
            Id = "quivering-palm",
            Name = T("Paume vibratoire", "Quivering Palm"),
            Scope = AbilityScope.Fight,
            Command = "paume vibratoire",
            Aliases = ["paumevibratoire", "quiveringpalm", "palme", "palmetremblante"],
            Owned = stats => stats.QuiveringPalmSource is not null,
            Summary = T("Sur le prochain coup à mains nues : 4 points de Credo pour déclencher des vibrations mortelles", "On the next Unarmed Strike hit: 4 Focus Points to start lethal vibrations"),
            Hint = (_, _) => T("Sur le prochain coup à mains nues qui touche : 4 points de Credo", "On the next Unarmed Strike hit: 4 Focus Points"),
            NoUseLeft = T("Paume vibratoire exige 4 points de Credo, ou une créature subit déjà ses vibrations.", "Quivering Palm requires 4 Focus Points, or a creature already carries its vibrations."),
            FightCheck = (fight, _) => fight.CanQuiveringPalm(),
            FightRun = (fight, _) => fight.QuiveringPalm(),
        },
        new()
        {
            Id = "end-quivering-palm",
            Name = T("Mettre fin à la Paume vibratoire", "End Quivering Palm"),
            Scope = AbilityScope.Fight,
            Command = "finir paume vibratoire",
            Aliases = ["finirpaume", "finirpaumevibratoire", "endquiveringpalm", "finirpalme"],
            Owned = stats => stats.QuiveringPalmSource is not null,
            Cost = AbilityCost.Action,
            Summary = T("Action : met fin aux vibrations de Paume vibratoire — JS de Constitution, 10d12 dégâts de force (moitié en cas de réussite)", "Action: ends Quivering Palm's vibrations — Constitution save, 10d12 Force damage (half on a success)"),
            Hint = (_, _) => T("Action : JS de Constitution ou 10d12 dégâts de force (moitié en cas de réussite)", "Action: Constitution save or 10d12 Force damage (half on a success)"),
            NoUseLeft = T("Aucune créature ne subit les vibrations de Paume vibratoire.", "No creature carries Quivering Palm's vibrations."),
            FightCheck = (fight, _) => fight.CanEndQuiveringPalm(),
            FightRun = (fight, _) => fight.EndQuiveringPalm(),
        },
        new()
        {
            Id = "superior-defense",
            Name = T("Défense supérieure", "Superior Defense"),
            Scope = AbilityScope.Fight,
            Command = "défense supérieure",
            Aliases = ["défensesupérieure", "defensesuperieure", "superiordefense"],
            Owned = stats => stats.SuperiorDefenseSource is not null,
            Summary = T("3 points de Credo : Résistance à tous les dégâts hormis ceux de force, 1 minute", "3 Focus Points: Resistance to all damage but Force, 1 minute"),
            Hint = (_, _) => T("3 points de Credo : Résistance à tous les dégâts hormis ceux de force, 1 minute", "3 Focus Points: Resistance to all damage but Force, 1 minute"),
            NoUseLeft = T("Défense supérieure exige 3 points de Credo.", "Superior Defense requires 3 Focus Points."),
            FightCheck = (fight, _) => fight.CanSuperiorDefense(),
            FightRun = (fight, _) => fight.SuperiorDefense(),
            TacticPhase = AbilityTacticPhase.Opening,
            TacticRank = 1,
            Tactic = (fight, pc) => fight.CanSuperiorDefense() is null && fight.Enemies.Any(e => !e.Dead) ? new AbilityUse() : null,
        },
    ];
}
