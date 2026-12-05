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

    /// <summary>The living enemy carrying the actor's Quivering Palm vibrations; null when none.</summary>
    private static AbilityTarget? Vibrating(IRulesContext context) =>
        context.Turn?.Actor.QuiveringPalmTargetId is { } id ? context.Enemies.FirstOrDefault(e => e.Id == id) : null;

    private static int Focus(Characters.CharacterStats stats) => stats.Focus is { } focus ? stats.RemainingUses(focus) : 0;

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
            Check = (context, _, _) => context.Turn!.Actor.QuiveringPalmTargetId is not null
                    ? T("Une créature subit déjà les vibrations de Paume vibratoire.", "A creature already carries Quivering Palm's vibrations.")
                : context.Turn.Actor.QuiveringPalmPending ? T("Paume vibratoire est déjà prévue.", "Quivering Palm is already planned.")
                : Focus(context.Stats) < 4 ? T("Paume vibratoire exige 4 points de Credo.", "Quivering Palm requires 4 Focus Points.")
                : null,
            // The 4 Focus Points are spent on the next Unarmed Strike hit (FightMonk.cs's MonkOnHit).
            Run = (context, _, _) =>
            {
                context.Turn!.Actor.QuiveringPalmPending = true;
                var source = context.Stats.QuiveringPalmSource!;
                context.Say(LocalizedText.Create(l => l.Pick($"{context.ActorName[l]} — {source[l]} : au prochain coup à mains nues qui touche (4 points de Credo).",
                    $"{context.ActorName[l]} — {source[l]}: on the next Unarmed Strike hit (4 Focus Points).")));
            },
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
            Check = (context, _, _) => Vibrating(context) is null ? T("Aucune créature ne subit les vibrations de Paume vibratoire.", "No creature carries Quivering Palm's vibrations.") : null,
            // A Constitution save, 10d12 Force damage on a failure, half on a success.
            Run = (context, _, _) =>
            {
                var target = Vibrating(context)!;
                context.Turn!.Actor.QuiveringPalmTargetId = null;
                var source = context.Stats.QuiveringPalmSource!;
                context.Say(LocalizedText.Create(l => l.Pick($"{context.ActorName[l]} — {source[l]} : les vibrations prennent fin.", $"{context.ActorName[l]} — {source[l]}: the vibrations end.")));
                int dc = 8 + context.Stats.AbilityModifier(Abilities.Ability.Wisdom) + context.Stats.ProficiencyBonus;
                bool failed = !context.Save(target, Abilities.Ability.Constitution, dc);
                var (value, text) = context.Turn.Roll("10d12");
                int amount = failed ? value : value / 2;
                if (amount > 0)
                    context.Damage(target, amount, Definitions.DamageType.Force, source, LocalizedText.Invariant(text + (failed ? "" : " / 2")));
            },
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
            Check = (context, _, _) => Focus(context.Stats) < 3 ? T("Défense supérieure exige 3 points de Credo.", "Superior Defense requires 3 Focus Points.") : null,
            // Resistance to all damage but Force, 1 minute or until Incapacitated (Fight.PlayerResists).
            Run = (context, _, _) =>
            {
                context.Sheet = context.Sheet.WithExpendedUse(Characters.CharacterStats.FocusId, 3);
                context.Turn!.Actor.MonkSuperiorDefenseUntilRound = context.Turn.Round + 10;
                var source = context.Stats.SuperiorDefenseSource!;
                context.Say(LocalizedText.Create(l => l.Pick($"{context.ActorName[l]} — {source[l]} (3 points de Credo) : Résistance à tous les dégâts hormis ceux de force, 1 minute.",
                    $"{context.ActorName[l]} — {source[l]} (3 Focus Points): Resistance to all damage but Force, 1 minute.")));
            },
            TacticPhase = AbilityTacticPhase.Opening,
            TacticRank = 1,
            Tactic = (fight, pc) => fight.Enemies.Any(e => !e.Dead) ? new AbilityUse() : null,
        },
    ];
}
