using Rpg.Localization;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>Cleric and Druid features of levels 11 to 15 (see <c>Combat/FightClericDruid11To15.cs</c>).</summary>
public sealed partial class CharacterStats
{
    /// <summary>Cleric Improved Blessed Strikes (level 14): Divine Strike's extra damage becomes 2d8; Potent Spellcasting also gives Temporary Hit Points on a damaging cantrip.</summary>
    public LocalizedText? ImprovedBlessedStrikesSource { get; internal set; }

    /// <summary>Druid Improved Elemental Fury (level 15): Primal Strike's extra damage becomes 2d8. The Potent Spellcasting range increase is told, not computed.</summary>
    public LocalizedText? ImprovedElementalFurySource { get; internal set; }

    /// <summary>Circle of the Land Nature's Sanctuary (level 14): Magic action, a use of Wild Shape, Half Cover and Nature's Ward's Resistance for the Druid and the allies beside them.</summary>
    public LocalizedText? NaturesSanctuarySource { get; internal set; }
}
