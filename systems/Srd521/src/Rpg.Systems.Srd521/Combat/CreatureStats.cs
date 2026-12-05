using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// The figures of a creature in a fight, whether they come from a character sheet or from a stat block, so that a rule
/// reads one shape instead of branching on "sheet or stat block" (<see cref="Fight.CreatureOf"/>). Only what does not
/// change during the fight's own bookkeeping lives here: Hit Points, Armor Class and conditions stay on <see cref="Combatant"/>,
/// and effects of the fight (Rage, Haste, Dragon Wings…) stay in <see cref="Fight"/>.
/// </summary>
public interface ICreatureStats
{
    /// <summary>Size category (a shape-shifter's current form, a Wild Shape beast's, a split ooze's smaller one).</summary>
    Size Size { get; }

    /// <summary>Walking Speed in feet.</summary>
    int Speed { get; }

    /// <summary>Fly Speed in feet, 0 without one.</summary>
    int FlySpeed { get; }

    /// <summary>Swim Speed in feet, 0 without one.</summary>
    int SwimSpeed { get; }

    /// <summary>Darkvision range in feet, 0 without it.</summary>
    int Darkvision { get; }

    /// <summary>Damage types the creature has Resistance to (before the fight's own effects: Rage, underwater Fire…).</summary>
    IReadOnlyCollection<DamageType> Resistances { get; }

    /// <summary>Damage types the creature has Immunity to.</summary>
    IReadOnlyCollection<DamageType> Immunities { get; }

    /// <summary>Damage types the creature has Vulnerability to.</summary>
    IReadOnlyCollection<DamageType> Vulnerabilities { get; }

    /// <summary>Conditions the creature has Immunity to (before auras and Mindless Rage).</summary>
    IReadOnlyCollection<Condition> ConditionImmunities { get; }

    /// <summary>The creature's saving throw bonus for <paramref name="ability"/>, conditions aside (the tactics' estimates).</summary>
    int SavingThrowModifier(Ability ability);

    /// <summary>
    /// A d20 test of the creature's own (saving throw, ability check): its bonus and its conditions. What the fight adds
    /// (Bless, Dodge, auras, Sunlight Sensitivity…) is added by <see cref="Fight"/>.
    /// </summary>
    D20TestSetup BuildTest(D20TestSpec spec);

    /// <summary>The creature's Initiative roll (a Dexterity check with its Initiative bonus and what gives Advantage on it).</summary>
    D20TestSetup Initiative();
}

/// <summary>
/// A party character's figures: the evaluated sheet, with a Wild Shape beast's size, speeds and Darkvision (the better
/// of the two) while in that form. The game's rule, unchanged by this adapter: the beast's Resistances are not taken.
/// </summary>
internal sealed class CharacterCreatureStats(CharacterStats stats, MonsterDefinition? beast) : ICreatureStats
{
    public Size Size => beast?.Size ?? stats.Size;
    public int Speed => beast?.Speed ?? stats.Speed;
    public int FlySpeed => beast?.FlySpeed ?? stats.FlySpeed;
    public int SwimSpeed => beast?.SwimSpeed ?? stats.SwimSpeed;
    public int Darkvision => Math.Max(stats.Darkvision, beast?.Darkvision ?? 0);
    public IReadOnlyCollection<DamageType> Resistances => stats.Resistances;
    public IReadOnlyCollection<DamageType> Immunities => [];
    public IReadOnlyCollection<DamageType> Vulnerabilities => [];
    public IReadOnlyCollection<Condition> ConditionImmunities => stats.ConditionImmunities;
    public int SavingThrowModifier(Ability ability) => stats.SavingThrowModifier(ability);
    public D20TestSetup BuildTest(D20TestSpec spec) => stats.BuildTest(spec);

    public D20TestSetup Initiative()
    {
        var setup = stats.BuildTest(D20TestSpec.Check(Ability.Dexterity));
        if (stats.RemarkableAthleteSource is { } athlete)
            setup.AddAdvantage(athlete, RollMode.Advantage);
        if (stats.InitiativeAdvantageSource is { } warned)
            setup.AddAdvantage(warned, RollMode.Advantage);
        foreach (var bonus in stats.InitiativeBonuses)
            setup.AddModifier(bonus.Source, bonus.Value);
        return setup;
    }
}

/// <summary>
/// A monster's (or ally's) figures: its stat block, in its current Shape-Shift form (<paramref name="form"/>), made smaller
/// by a split, with the combatant's conditions and Initiative bonus (a lycanthrope born of a character keeps theirs).
/// </summary>
internal sealed class MonsterCreatureStats(Combatant combatant, MonsterForm? form) : ICreatureStats
{
    private readonly MonsterDefinition monster = combatant.Monster ?? throw new ArgumentException($"{combatant.Id} has no stat block.", nameof(combatant));

    public Size Size => (Size)Math.Max(0, (int)(form?.Size ?? monster.Size) - combatant.Shrink);
    public int Speed => form?.Speed ?? monster.Speed;
    public int FlySpeed => monster.FlySpeed;
    public int SwimSpeed => monster.SwimSpeed;
    public int Darkvision => monster.Darkvision;
    public IReadOnlyCollection<DamageType> Resistances => monster.Resistances;
    public IReadOnlyCollection<DamageType> Immunities => monster.Immunities;
    public IReadOnlyCollection<DamageType> Vulnerabilities => monster.Vulnerabilities;
    public IReadOnlyCollection<Condition> ConditionImmunities => monster.ConditionImmunities;
    public int SavingThrowModifier(Ability ability) => monster.SavingThrow(ability);

    public D20TestSetup BuildTest(D20TestSpec spec)
    {
        var ability = spec.Skill is { } skill ? Skills.AbilityOf(skill) : spec.Ability;
        int modifier = spec.Kind == D20TestKind.SavingThrow ? monster.SavingThrow(spec.Ability)
            : spec.Skill is { } used ? monster.SkillModifier(used)
            : monster.Abilities.Modifier(spec.Ability);
        return Test(spec, RulesText.Abbreviation(ability), modifier);
    }

    public D20TestSetup Initiative() => Test(D20TestSpec.Check(Ability.Dexterity), new("Initiative", "Initiative"), combatant.InitiativeModifier);

    private D20TestSetup Test(D20TestSpec spec, Localization.LocalizedText source, int modifier)
    {
        var setup = new D20TestSetup(spec).AddModifier(source, modifier);
        ConditionRules.ApplyToOwnTest(setup, combatant.Conditions);
        return setup;
    }
}
