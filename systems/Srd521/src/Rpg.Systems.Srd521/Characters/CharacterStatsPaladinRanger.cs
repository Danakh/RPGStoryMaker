using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Conditions;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>Paladin and Ranger features of levels 6 to 10 (see <c>Combat/FightPaladinRanger6To10.cs</c>).</summary>
public sealed partial class CharacterStats
{
    /// <summary>Aura of Protection (Paladin level 6).</summary>
    public LocalizedText? AuraOfProtectionSource { get; internal set; }

    /// <summary>The bonus the aura gives to saving throws: the Charisma modifier, minimum +1; 0 without the aura.</summary>
    public int AuraOfProtectionBonus => AuraOfProtectionSource is null ? 0 : Math.Max(1, AbilityModifier(Ability.Charisma));

    /// <summary>Immunities given to the allies in the Aura of Protection (Aura of Devotion, Aura of Courage), with the feature's name.</summary>
    public Dictionary<Condition, LocalizedText> AuraImmunities { get; } = [];

    /// <summary>Escape the Horde (Hunter level 7).</summary>
    public LocalizedText? EscapeTheHordeSource { get; internal set; }

    /// <summary>Multiattack Defense (Hunter level 7).</summary>
    public LocalizedText? MultiattackDefenseSource { get; internal set; }

    public const string TirelessId = "tireless";
    public LocalizedText? TirelessSource { get; internal set; }

    /// <summary>Tireless (Ranger level 10): Wisdom modifier (minimum 1) Temporary Hit Points uses per Long Rest.</summary>
    public LimitedUse? Tireless { get; internal set; }
}
