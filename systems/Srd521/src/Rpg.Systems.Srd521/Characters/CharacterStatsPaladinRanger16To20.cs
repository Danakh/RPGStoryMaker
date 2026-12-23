using Rpg.Localization;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>Paladin and Ranger features of levels 16 to 20 (see <c>Combat/FightPaladinRanger16To20.cs</c>).</summary>
public sealed partial class CharacterStats
{
    /// <summary>Aura Expansion (Paladin level 18): the Aura of Protection is a 30-foot Emanation instead of a 10-foot one.</summary>
    public bool AuraExpanded { get; internal set; }

    public const string HolyNimbusId = "holy-nimbus";
    public LocalizedText? HolyNimbusSource { get; internal set; }

    /// <summary>Holy Nimbus (Oath of Devotion level 20): once per Long Rest.</summary>
    public LimitedUse? HolyNimbus { get; internal set; }

    /// <summary>Precise Hunter (Hunter level 17): Advantage on attack rolls against the creature marked by Hunter's Mark.</summary>
    public LocalizedText? PreciseHunterSource { get; internal set; }

    /// <summary>Feral Senses (Ranger level 18): Blindsight with a range of 30 feet.</summary>
    public LocalizedText? FeralSensesSource { get; internal set; }

    /// <summary>Foe Slayer (Ranger level 20): Hunter's Mark's extra damage die is a d10 instead of a d6.</summary>
    public LocalizedText? FoeSlayerSource { get; internal set; }
}
