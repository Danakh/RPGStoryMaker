using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>State of Paladin and Ranger features of levels 11 to 15 in fights (saved in <see cref="CombatantState"/>).</summary>
public sealed partial class Combatant
{
    /// <summary>Smite of Protection: Half Cover for the party in the Aura of Protection until the start of this Paladin's next turn.</summary>
    internal bool SmiteOfProtectionActive { get; set; }

    /// <summary>Superior Hunter's Prey: the turn counter of the last turn it struck a second creature (once per turn).</summary>
    internal int SuperiorPreyTurn { get; set; } = -1;

    /// <summary>Superior Hunter's Defense: the turn counter and damage type of the Reaction taken against damage; Resistance to that type until the end of the turn.</summary>
    internal int SuperiorDefenseTurn { get; set; } = -1;
    internal DamageType? SuperiorDefenseType { get; set; }

    /// <summary>Nature's Veil: the Invisible condition it gives ends at the end of the Ranger's next turn (0 when not active).</summary>
    internal int NaturesVeilUntilRound { get; set; }
}
