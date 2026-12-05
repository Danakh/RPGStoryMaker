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

    /// <summary>
    /// The attacks the creature can make now: a character's weapons in hand, Unarmed Strike and the like (their Wild Shape
    /// beast's attacks), a monster's attacks of its current Shape-Shift form.
    /// </summary>
    IReadOnlyList<AttackOption> Attacks { get; }

    /// <summary>
    /// The attacks of one Attack action made with <paramref name="option"/>: Extra Attack (Thirsting Blade with the pact
    /// weapon), a Multiattack's count (one per living head of a hydra), else one.
    /// </summary>
    int AttacksPerAction(AttackOption option);

    /// <summary>The creature's spell save DC with <paramref name="ability"/> (a monster: its Spellcasting's).</summary>
    int SpellSaveDc(Ability ability);

    /// <summary>
    /// A spell attack roll of the creature with <paramref name="ability"/>: its spell attack bonus (a character's ability,
    /// proficiency and item bonuses, a monster's Spellcasting bonus) and its conditions.
    /// </summary>
    D20TestSetup SpellAttack(Ability ability);
}

/// <summary>
/// A party character's figures: the evaluated sheet, and while in a Wild Shape form the Beast's stat block ("Game
/// Statistics"): its size, speeds, attacks and Multiattack, its Strength, Dexterity and Constitution for saves, checks and
/// Initiative (<see cref="CharacterStats.BuildTest(D20TestSpec, MonsterDefinition?, bool)"/>), its damage and condition
/// immunities, Resistances and Vulnerabilities. Darkvision is the better of the two; the game's rule: the character's own
/// Resistances and condition immunities (class features, items, species) are kept too. <paramref name="statsOf"/> evaluates
/// the sheet as it is now: the attack options read it again when their roll is built, after the conditions of the fight have changed.
/// </summary>
internal sealed class CharacterCreatureStats(Func<CharacterStats> statsOf, Combatant combatant, MonsterDefinition? beast, RulesCatalog catalog) : ICreatureStats
{
    private CharacterStats? evaluated;
    private CharacterStats Stats => evaluated ??= statsOf();

    public Size Size => beast?.Size ?? Stats.Size;
    public int Speed => beast?.Speed ?? Stats.Speed;
    public int FlySpeed => beast?.FlySpeed ?? Stats.FlySpeed;
    public int SwimSpeed => beast?.SwimSpeed ?? Stats.SwimSpeed;
    public int Darkvision => Math.Max(Stats.Darkvision, beast?.Darkvision ?? 0);
    public IReadOnlyCollection<DamageType> Resistances => beast is null ? Stats.Resistances : [.. Stats.Resistances.Union(beast.Resistances)];
    public IReadOnlyCollection<DamageType> Immunities => beast?.Immunities ?? [];
    public IReadOnlyCollection<DamageType> Vulnerabilities => beast?.Vulnerabilities ?? [];
    public IReadOnlyCollection<Condition> ConditionImmunities => beast is null ? Stats.ConditionImmunities : [.. Stats.ConditionImmunities.Union(beast.ConditionImmunities)];
    public int SavingThrowModifier(Ability ability) => Stats.SavingThrowModifier(ability, beast);
    public D20TestSetup BuildTest(D20TestSpec spec) => Stats.BuildTest(spec, beast);

    public D20TestSetup Initiative()
    {
        var setup = BuildTest(D20TestSpec.Check(Ability.Dexterity));
        if (Stats.RemarkableAthleteSource is { } athlete)
            setup.AddAdvantage(athlete, RollMode.Advantage);
        if (Stats.InitiativeAdvantageSource is { } warned)
            setup.AddAdvantage(warned, RollMode.Advantage);
        foreach (var bonus in Stats.InitiativeBonuses)
            setup.AddModifier(bonus.Source, bonus.Value);
        return setup;
    }

    /// <summary>A Wild Shape beast's attacks carry what weighs on every d20 test of the character (Raise Dead's penalty, Foresight).</summary>
    public IReadOnlyList<AttackOption> Attacks => beast is not null
        ? [.. AttackOptions.ForMonster(beast, () => combatant.Conditions).Select(o => o with { BuildTest = () => statsOf().AddOwnEffects(o.BuildTest()) })]
        : AttackOptions.ForCharacter(statsOf, catalog);

    /// <summary>A Beast's Multiattack, or the character's Extra Attack when it gives more.</summary>
    public int AttacksPerAction(AttackOption option) =>
        Math.Max(beast?.Traits.OfType<MultiattackTrait>().FirstOrDefault()?.Count ?? 1, Stats.AttacksWith(option.ItemId));

    public int SpellSaveDc(Ability ability) => Stats.SpellSaveDc(ability);
    public D20TestSetup SpellAttack(Ability ability) => Stats.BuildSpellAttack(ability);
}

/// <summary>
/// A monster's (or ally's) figures: its stat block, in its current Shape-Shift form (<paramref name="form"/>), made smaller
/// by a split, with the combatant's conditions and Initiative bonus (a lycanthrope born of a character keeps theirs).
/// <paramref name="options"/> gives the attack options built once for its stat block (every form's).
/// </summary>
internal sealed class MonsterCreatureStats(Combatant combatant, MonsterForm? form, Func<IReadOnlyList<AttackOption>> options) : ICreatureStats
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

    public IReadOnlyList<AttackOption> Attacks => form is null ? options() : [.. options().Where(o => o.Forms.Count == 0 || o.Forms.Contains(form.Id))];

    public int AttacksPerAction(AttackOption option) =>
        monster.Traits.OfType<MultiattackTrait>().FirstOrDefault() is { } multiattack ? Fight.HeadsOf(combatant) ?? multiattack.Count : 1;

    public int SpellSaveDc(Ability ability) => SpellcastingOf(ability).Dc;

    public D20TestSetup SpellAttack(Ability ability) =>
        Test(new D20TestSpec(D20TestKind.AttackRoll, ability), AttackOptions.AttackBonus, SpellcastingOf(ability).AttackBonus);

    /// <summary>
    /// The stat block's Spellcasting with <paramref name="ability"/>: its spells of one ability share their DC and attack bonus
    /// (checked by the content validator), so the first one says them.
    /// </summary>
    private MonsterSpellDefinition SpellcastingOf(Ability ability) =>
        monster.Spells.FirstOrDefault(s => s.Ability == ability)
        ?? throw new InvalidOperationException($"{monster.Id} casts no spell with {ability}.");

    private D20TestSetup Test(D20TestSpec spec, Localization.LocalizedText source, int modifier)
    {
        var setup = new D20TestSetup(spec).AddModifier(source, modifier);
        ConditionRules.ApplyToOwnTest(setup, combatant.Conditions);
        return setup;
    }
}
