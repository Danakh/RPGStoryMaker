namespace Rpg.Systems.Srd521.Combat;

/// <summary>State of Paladin and Ranger features of levels 16 to 20 in fights (saved in <see cref="CombatantState"/>).</summary>
public sealed partial class Combatant
{
    /// <summary>Holy Nimbus: the Aura of Protection's Radiant damage and Sacred Perimeter are active (10 minutes, or until ended).</summary>
    internal bool HolyNimbusActive { get; set; }
}
