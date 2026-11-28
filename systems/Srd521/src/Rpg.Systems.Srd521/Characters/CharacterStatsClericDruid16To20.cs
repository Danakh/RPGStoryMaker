using Rpg.Localization;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>Cleric and Druid features of levels 16 to 20 (see <c>Combat/FightClericDruid16To20.cs</c>).</summary>
public sealed partial class CharacterStats
{
    /// <summary>Life Domain Supreme Healing (Cleric level 17): healing dice of a spell or Channel Divinity use their highest value instead of being rolled.</summary>
    public LocalizedText? SupremeHealingSource { get; internal set; }

    /// <summary>Druid Evergreen Wild Shape (Archdruid, level 20): a Wild Shape use is regained when rolling Initiative with none left.</summary>
    public LocalizedText? EvergreenWildShapeSource { get; internal set; }

    /// <summary>Druid Beast Spells (level 18): spells may be cast while in a Wild Shape form.</summary>
    public LocalizedText? BeastSpellsSource { get; internal set; }

    public const string NatureMagicianId = "nature-magician";

    /// <summary>Druid Nature Magician (Archdruid, level 20): kept among the free casts (recharged by a Long Rest like them).</summary>
    public LimitedUse? NatureMagician => FreeCasts.FirstOrDefault(f => f.Id == NatureMagicianId);
}
