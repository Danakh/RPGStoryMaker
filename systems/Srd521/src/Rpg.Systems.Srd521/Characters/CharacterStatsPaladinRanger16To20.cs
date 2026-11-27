using Rpg.Localization;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>Paladin features of levels 16 to 20 (see <c>Combat/FightPaladinRanger16To20.cs</c>).</summary>
public sealed partial class CharacterStats
{
    /// <summary>Aura Expansion (Paladin level 18): the Aura of Protection reaches the Paladin's band and the next one, instead of their band alone.</summary>
    public bool AuraExpanded { get; internal set; }

    public const string HolyNimbusId = "holy-nimbus";
    public LocalizedText? HolyNimbusSource { get; internal set; }

    /// <summary>Holy Nimbus (Oath of Devotion level 20): once per Long Rest.</summary>
    public LimitedUse? HolyNimbus { get; internal set; }
}
