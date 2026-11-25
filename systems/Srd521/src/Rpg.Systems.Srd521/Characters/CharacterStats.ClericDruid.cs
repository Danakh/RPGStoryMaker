using Rpg.Localization;
using Rpg.Systems.Srd521.Conditions;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>Cleric and Druid features of levels 6 to 10.</summary>
public sealed partial class CharacterStats
{
    public LocalizedText? BlessedHealerSource { get; internal set; }
    public LocalizedText? DivineStrikeSource { get; internal set; }
    public LocalizedText? PrimalStrikeSource { get; internal set; }

    /// <summary>Spell lists whose cantrips add the spellcasting modifier to their damage (Potent Spellcasting).</summary>
    public HashSet<string> PotentSpellcastingLists { get; } = [];

    public HashSet<Condition> ConditionImmunities { get; } = [];

    public const string DivineInterventionId = "divine-intervention";
    public const string NaturalRecoverySlotsId = "natural-recovery:slots";
    public const string NaturalRecoveryPool = "natural-recovery";

    // Both are kept among the free casts (recharged by a Long Rest like them) so the limited-use list stays as it is.
    public LimitedUse? DivineIntervention => FreeCasts.FirstOrDefault(f => f.Id == DivineInterventionId);
    public LimitedUse? NaturalRecoverySlots => FreeCasts.FirstOrDefault(f => f.Id == NaturalRecoverySlotsId);
}
