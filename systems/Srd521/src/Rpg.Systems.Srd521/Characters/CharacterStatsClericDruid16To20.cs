using Rpg.Localization;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>Cleric and Druid features of levels 16 to 20 (see <c>Combat/FightClericDruid16To20.cs</c>).</summary>
public sealed partial class CharacterStats
{
    /// <summary>Life Domain Supreme Healing (Cleric level 17): healing dice of a spell or Channel Divinity use their highest value instead of being rolled.</summary>
    public LocalizedText? SupremeHealingSource { get; internal set; }
}
