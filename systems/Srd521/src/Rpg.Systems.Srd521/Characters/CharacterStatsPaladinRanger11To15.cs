using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>Paladin and Ranger features of levels 11 to 15 (see <c>Combat/FightPaladinRanger11To15.cs</c>).</summary>
public sealed partial class CharacterStats
{
    /// <summary>Radiant Strikes (Paladin level 11): 1d8 more Radiant damage on a Melee weapon or Unarmed Strike hit.</summary>
    public LocalizedText? RadiantStrikesSource { get; internal set; }

    /// <summary>Restoring Touch (Paladin level 14): Lay On Hands can also remove a condition for 5 Hit Points of the pool each.</summary>
    public LocalizedText? RestoringTouchSource { get; internal set; }

    /// <summary>Smite of Protection (Oath of Devotion level 15): casting Divine Smite gives Half Cover in the Aura of Protection.</summary>
    public LocalizedText? SmiteOfProtectionSource { get; internal set; }

    /// <summary>Superior Hunter's Prey (Hunter level 11): once per turn, Hunter's Mark's extra damage also hits a second creature.</summary>
    public LocalizedText? SuperiorHuntersPreySource { get; internal set; }

    /// <summary>Relentless Hunter (Ranger level 13): damage can't break Concentration on Hunter's Mark.</summary>
    public LocalizedText? RelentlessHunterSource { get; internal set; }

    public const string NaturesVeilId = "natures-veil";
    public LocalizedText? NaturesVeilSource { get; internal set; }

    /// <summary>Nature's Veil (Ranger level 14): Wisdom modifier (minimum 1) uses per Long Rest.</summary>
    public LimitedUse? NaturesVeil { get; internal set; }

    /// <summary>Superior Hunter's Defense (Hunter level 15): a Reaction to taking damage gives Resistance to that damage type until the end of the turn.</summary>
    public LocalizedText? SuperiorHuntersDefenseSource { get; internal set; }
}
