using Rpg.Systems.Srd521.Conditions;

namespace Rpg.Systems.Srd521.Definitions;

/// <summary>Life Domain Blessed Healer: a healing spell cast with a slot on others also heals the caster 2 + the slot's level.</summary>
public sealed record BlessedHealerGrant : Grant;

/// <summary>Cleric Divine Strike (Blessed Strikes): once per turn, 1d8 Necrotic or Radiant damage on a weapon hit.</summary>
public sealed record DivineStrikeGrant : Grant;

/// <summary>Druid Primal Strike (Elemental Fury): once per turn, 1d8 Cold, Fire, Lightning or Thunder damage on a weapon or Beast attack hit.</summary>
public sealed record PrimalStrikeGrant : Grant;

/// <summary>Potent Spellcasting (Cleric Blessed Strikes, Druid Elemental Fury): the spellcasting modifier is added to the damage of the cantrips of <see cref="List"/>.</summary>
public sealed record PotentSpellcastingGrant(string List) : Grant;

/// <summary>Cleric Divine Intervention: once per Long Rest, a Magic action casts a Cleric spell of level 5 or lower without a slot.</summary>
public sealed record DivineInterventionGrant : Grant;

/// <summary>Circle of the Land Natural Recovery: Short Rest slot recovery (the free cast is the circle spells' <c>FreeCastPool</c>).</summary>
public sealed record NaturalRecoveryGrant : Grant;

/// <summary>Immunity to a condition (Nature's Ward: Poisoned).</summary>
public sealed record ConditionImmunityGrant(Condition Condition) : Grant;

/// <summary>Cleric Improved Blessed Strikes (level 14): Divine Strike's extra damage becomes 2d8; Potent Spellcasting also gives Temporary Hit Points on a damaging cantrip.</summary>
public sealed record ImprovedBlessedStrikesGrant : Grant;

/// <summary>Druid Improved Elemental Fury (level 15): Primal Strike's extra damage becomes 2d8. The Potent Spellcasting range increase is told, not computed (a fight without a map has no finer ranges).</summary>
public sealed record ImprovedElementalFuryGrant : Grant;

/// <summary>Circle of the Land Nature's Sanctuary (level 14): Magic action, a use of Wild Shape, Half Cover and Nature's Ward's Resistance for those of the party who stand with the Druid, for 1 minute.</summary>
public sealed record NaturesSanctuaryGrant : Grant;

/// <summary>Life Domain Supreme Healing (level 17): healing dice of a spell or Channel Divinity use their highest value instead of being rolled.</summary>
public sealed record SupremeHealingGrant : Grant;

/// <summary>Druid Evergreen Wild Shape (Archdruid, level 20): a Wild Shape use is regained when rolling Initiative with none left.</summary>
public sealed record EvergreenWildShapeGrant : Grant;

/// <summary>Druid Beast Spells (level 18): spells may be cast while in a Wild Shape form (the Material component exception is told, not enforced).</summary>
public sealed record BeastSpellsGrant : Grant;

/// <summary>Druid Nature Magician (Archdruid, level 20): once per Long Rest, converts unexpended Wild Shape uses into one spell slot (2 levels per use), no action required.</summary>
public sealed record NatureMagicianGrant : Grant;
