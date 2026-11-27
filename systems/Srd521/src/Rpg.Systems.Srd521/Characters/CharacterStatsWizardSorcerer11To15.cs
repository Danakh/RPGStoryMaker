using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>Wizard and Sorcerer features of levels 11 to 15 (see <c>Combat/FightWizardSorcerer11To15.cs</c>).</summary>
public sealed partial class CharacterStats
{
    /// <summary>Evoker Overchannel (level 14): deal maximum damage with a Wizard spell slot of levels 1–5 that deals damage.</summary>
    public LocalizedText? OverchannelSource { get; internal set; }

    public const string DragonWingsId = "dragon-wings";
    public LocalizedText? DragonWingsSource { get; internal set; }

    /// <summary>Dragon Wings (Draconic Sorcery level 14): once per Long Rest.</summary>
    public LimitedUse? DragonWings { get; internal set; }
}
