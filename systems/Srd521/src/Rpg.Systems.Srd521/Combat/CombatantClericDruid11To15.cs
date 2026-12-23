namespace Rpg.Systems.Srd521.Combat;

/// <summary>State of Cleric and Druid features of levels 11 to 15 in fights (saved in <see cref="CombatantState"/>).</summary>
public sealed partial class Combatant
{
    /// <summary>Nature's Sanctuary: Half Cover and Nature's Ward's Resistance for those of the party who stand with the Druid, until this round (0 when not active).</summary>
    internal int NaturesSanctuaryUntilRound { get; set; }
}
