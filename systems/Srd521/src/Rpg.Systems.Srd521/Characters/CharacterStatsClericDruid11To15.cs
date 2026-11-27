using Rpg.Localization;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>Cleric and Druid features of levels 11 to 15 (see <c>Combat/FightClericDruid11To15.cs</c>).</summary>
public sealed partial class CharacterStats
{
    /// <summary>Cleric Improved Blessed Strikes (level 14): Divine Strike's extra damage becomes 2d8; Potent Spellcasting also gives Temporary Hit Points on a damaging cantrip.</summary>
    public LocalizedText? ImprovedBlessedStrikesSource { get; internal set; }
}
