using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;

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
}

/// <summary>A monster's (or ally's) figures: its stat block, in its current Shape-Shift form, made smaller by a split.</summary>
internal sealed class MonsterCreatureStats(MonsterDefinition monster, MonsterForm? form, int shrink) : ICreatureStats
{
    public Size Size => (Size)Math.Max(0, (int)(form?.Size ?? monster.Size) - shrink);
    public int Speed => form?.Speed ?? monster.Speed;
    public int FlySpeed => monster.FlySpeed;
    public int SwimSpeed => monster.SwimSpeed;
    public int Darkvision => monster.Darkvision;
    public IReadOnlyCollection<DamageType> Resistances => monster.Resistances;
    public IReadOnlyCollection<DamageType> Immunities => monster.Immunities;
    public IReadOnlyCollection<DamageType> Vulnerabilities => monster.Vulnerabilities;
    public IReadOnlyCollection<Condition> ConditionImmunities => monster.ConditionImmunities;
}
