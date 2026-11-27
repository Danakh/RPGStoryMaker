namespace Rpg.Systems.Srd521.Combat;

/// <summary>State of Wizard and Sorcerer features of levels 11 to 15 in fights (saved in <see cref="CombatantState"/>).</summary>
public sealed partial class Combatant
{
    /// <summary>Dragon Wings: a Fly Speed of 60 feet for the rest of the fight (the SRD's 1 hour, told, outlasts any single fight).</summary>
    internal bool DragonWingsActive { get; set; }
}
