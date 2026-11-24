using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;

namespace Rpg.Systems.Srd521.Definitions;

/// <summary>A named rule element shown on the character sheet, with its mechanical grants.</summary>
public sealed record TraitDefinition(string Id, LocalizedText Name, LocalizedText Description)
{
    public IReadOnlyList<Grant> Grants { get; init; } = [];
}

public sealed record SpeciesDefinition
{
    public required string Id { get; init; }
    public required LocalizedText Name { get; init; }
    public LocalizedText? Description { get; init; }
    /// <summary>Usually a single size; Humans may choose Medium or Small.</summary>
    public required IReadOnlyList<Size> Sizes { get; init; }
    public int Speed { get; init; } = 30;
    public IReadOnlyList<TraitDefinition> Traits { get; init; } = [];
}

public sealed record BackgroundDefinition
{
    public required string Id { get; init; }
    public required LocalizedText Name { get; init; }
    public LocalizedText? Description { get; init; }
    /// <summary>The three abilities the background can increase (+2/+1 or +1/+1/+1).</summary>
    public required IReadOnlyList<Ability> Abilities { get; init; }
    public required string FeatId { get; init; }
    public IReadOnlyList<Grant> Grants { get; init; } = [];
    public required IReadOnlyList<EquipmentOption> Equipment { get; init; }
}

public sealed record ClassFeatureDefinition(int Level, TraitDefinition Feature);

public sealed record ClassDefinition
{
    public required string Id { get; init; }
    public required LocalizedText Name { get; init; }
    public LocalizedText? Description { get; init; }
    public required int HitDie { get; init; }
    /// <summary>
    /// The highest class level whose features are in the content (1 to 20); a character of the class stops advancing there
    /// (<c>Advancement.LevelCap</c>). Raising it means adding the class and subclass features of the new levels first.
    /// </summary>
    public required int MaxLevel { get; init; }
    public required IReadOnlyList<Ability> PrimaryAbilities { get; init; }
    /// <summary>One of <see cref="PrimaryAbilities"/> is enough (Fighter: Strength or Dexterity); else all of them (Monk: Dexterity and Wisdom).</summary>
    public bool PrimaryAbilitiesAny { get; init; }
    /// <summary>Proficiencies gained when taking the class at level 1 (saves, skills, weapons, armor, tools).</summary>
    public required IReadOnlyList<Grant> Proficiencies { get; init; }
    /// <summary>The proficiencies gained when the class is taken after the first one ("As a Multiclass Character").</summary>
    public IReadOnlyList<Grant> Multiclass { get; init; } = [];

    /// <summary>Multiclassing prerequisite: a score of at least 13 in the class's primary ability (or abilities).</summary>
    public bool Qualifies(Func<Ability, int> score) =>
        PrimaryAbilitiesAny ? PrimaryAbilities.Any(a => score(a) >= 13) : PrimaryAbilities.All(a => score(a) >= 13);
    public IReadOnlyList<ClassFeatureDefinition> Features { get; init; } = [];
    public required IReadOnlyList<EquipmentOption> Equipment { get; init; }
}

public sealed record FeatDefinition
{
    public required string Id { get; init; }
    public required LocalizedText Name { get; init; }
    /// <summary>"origin", "general", "fightingStyle", "epicBoon".</summary>
    public required string Category { get; init; }
    public required LocalizedText Description { get; init; }
    public bool Repeatable { get; init; }
    /// <summary>Prerequisite: character level (general feats: 4).</summary>
    public int MinimumLevel { get; init; }
    /// <summary>Prerequisite: one of these abilities at <see cref="MinimumScore"/> or more (Grappler: Strength or Dexterity 13+).</summary>
    public IReadOnlyList<Ability> PrerequisiteAbilities { get; init; } = [];
    public int MinimumScore { get; init; }
    /// <summary>Prerequisite: feats (or Eldritch Invocations) already taken (Thirsting Blade: Pact of the Blade).</summary>
    public IReadOnlyList<string> PrerequisiteFeats { get; init; } = [];
    public IReadOnlyList<Grant> Grants { get; init; } = [];
}
