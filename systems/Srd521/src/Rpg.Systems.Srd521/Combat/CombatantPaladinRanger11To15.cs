namespace Rpg.Systems.Srd521.Combat;

/// <summary>State of Paladin and Ranger features of levels 11 to 15 in fights (saved in <see cref="CombatantState"/>).</summary>
public sealed partial class Combatant
{
    /// <summary>Smite of Protection: Half Cover for the party in the Aura of Protection until the start of this Paladin's next turn.</summary>
    internal bool SmiteOfProtectionActive { get; set; }
}
