namespace Rpg.Systems.Srd521.Combat;

/// <summary>State of Paladin and Ranger features in fights (saved in <see cref="CombatantState"/>).</summary>
public sealed partial class Combatant
{
    /// <summary>Abjure Foes: Frightened until the end of this round (1 minute), or until the creature takes damage; 0 when not abjured.</summary>
    internal int AbjuredUntilRound { get; set; }

    /// <summary>Multiattack Defense: "attacker id:turn counter" of the creatures that hit this character and have Disadvantage against them this turn.</summary>
    internal IReadOnlyList<string> DefenseMarks { get; set; } = [];
}
