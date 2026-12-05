using System.Text.Json.Serialization;
using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Conditions;

namespace Rpg.Systems.Srd521.Definitions;

// The common effect vocabulary: the SRD primitives that spell effects, item uses, monster actions and the GM's hazard all
// say in their own words (damage, a saving throw, a condition). Each of those vocabularies exposes what it does as these
// records, and the engine resolves them in one place: in fights `Combat/FightEffects.cs`, outside fights the hazards
// (`Game/Srd521PlayerCharacter.Hazards.cs`) share the same arithmetic. New content and new engine code use them; an older
// shape migrates to them when it is touched.

/// <summary>Damage dice of one type: "8d6" Fire (a flat term inside the dice, "7d8+30", is added once).</summary>
public sealed record DamageEffect(string Dice, DamageType Type)
{
    [JsonIgnore] public DiceExpression Expression => DiceExpression.Parse(Dice);
}

/// <summary>
/// A condition a failed save gives (the SRD's "Failure: … the target has the Paralyzed condition"): ending by itself
/// (<see cref="Until"/>), held by a save repeated at the end of each of the target's turns (<see cref="RepeatSave"/>, turning
/// into <see cref="Worsens"/> when a repeat fails), outlasting the fight on a party character (<see cref="Lasting"/>).
/// </summary>
public sealed record ConditionEffect(Condition Condition)
{
    /// <summary>When the condition ends by itself; null: it lasts (until cured, a repeated save or the fight's end).</summary>
    public ConditionEnd? Until { get; init; }
    /// <summary>The target repeats the save at the end of each of its turns, ending the condition on a success.</summary>
    public bool RepeatSave { get; init; }
    /// <summary>With <see cref="RepeatSave"/>: the condition a failed repeated save turns it into, ending the repeats (Petrified).</summary>
    public Condition? Worsens { get; init; }
    /// <summary>How long the final condition (<see cref="Worsens"/>, else <see cref="Condition"/>) outlasts the fight; null: it ends with it.</summary>
    public ConditionLasting? Lasting { get; init; }
}

/// <summary>
/// A saving throw against <see cref="Dc"/>: on a failure <see cref="Damage"/> (and <see cref="ExtraDamage"/>) and
/// <see cref="Condition"/>; on a success half the damage when <see cref="HalfOnSuccess"/>, nothing otherwise.
/// </summary>
public sealed record SaveEffect(Ability Ability, int Dc)
{
    public DamageEffect? Damage { get; init; }
    /// <summary>"Success: Half damage."</summary>
    public bool HalfOnSuccess { get; init; }
    /// <summary>A second damage of another type (Ice Storm's Cold, Flame Strike's Radiant), halved like the first unless <see cref="ExtraOnFailOnly"/>.</summary>
    public DamageEffect? ExtraDamage { get; init; }
    /// <summary>The extra damage is dealt on a failed save only (Vitriolic Sphere).</summary>
    public bool ExtraOnFailOnly { get; init; }
    public ConditionEffect? Condition { get; init; }
    /// <summary>A magical effect (a spell, a magic item): Magic Resistance and the like apply to the save.</summary>
    public bool Magical { get; init; }

    /// <summary>The damage a target takes of <see cref="Damage"/> rolled as <paramref name="rolled"/>.</summary>
    /// <param name="evasion">The target has Evasion (it applies only to a Dexterity save for half damage).</param>
    /// <param name="halfOnSuccess">Half damage on a success for this target even when the effect deals none (Potent Cantrip).</param>
    public int DamageTaken(int rolled, bool failed, bool evasion, bool halfOnSuccess = false) =>
        Taken(rolled, failed, HalfOnSuccess || halfOnSuccess, evasion && Evadable(HalfOnSuccess));

    /// <summary>The damage a target takes of <see cref="ExtraDamage"/> rolled as <paramref name="rolled"/>.</summary>
    public int ExtraDamageTaken(int rolled, bool failed, bool evasion)
    {
        bool half = HalfOnSuccess && !ExtraOnFailOnly;
        return Taken(rolled, failed, half, evasion && Evadable(half));
    }

    /// <summary>
    /// The SRD's arithmetic of a save against damage: all of it on a failure, half or none on a success — and Evasion ("you
    /// instead take no damage if you succeed on the saving throw and only half damage if you fail").
    /// </summary>
    public static int Taken(int rolled, bool failed, bool halfOnSuccess, bool evasion) =>
        evasion ? failed ? rolled / 2 : 0
        : failed ? rolled : halfOnSuccess ? rolled / 2 : 0;

    /// <summary>Whether a target with Evasion takes less of <see cref="Damage"/> (a Dexterity save for half damage).</summary>
    public bool Evaded(bool evasion) => evasion && Damage is not null && Evadable(HalfOnSuccess);

    /// <summary>Whether Evasion applies to this save: a Dexterity save for half damage.</summary>
    private bool Evadable(bool halfOnSuccess) => Ability == Ability.Dexterity && halfOnSuccess;
}

/// <summary>Hit Points regained: <see cref="Dice"/> rolled (a potion's "2d4+2", a monster's "1d10"), plus what the source adds (a spellcasting modifier).</summary>
public sealed record HealEffect(string Dice)
{
    [JsonIgnore] public DiceExpression Expression => DiceExpression.Parse(Dice);

    /// <summary>The dice rolled.</summary>
    public DiceRollResult Roll(IRandomSource random) => new DiceRoller(random).Roll(Expression);

    /// <summary>
    /// The dice rolled, or their maximum when <paramref name="maximized"/> (Supreme Healing: "you instead use the highest
    /// number possible for each die"): the total and its breakdown ("[3, 5]", "(max)").
    /// </summary>
    public (int Total, string Values) Roll(IRandomSource random, bool maximized)
    {
        if (maximized)
            return (Expression.Maximum, "(max)");
        var roll = Roll(random);
        return (roll.Total, $"[{string.Join(", ", roll.Terms.SelectMany(t => t.Dice).Select(d => d.Value))}]");
    }

    /// <summary>The Hit Points a roll gives with what the source adds (a spellcasting modifier): never fewer than 0.</summary>
    public static int Amount(int rolled, int bonus = 0) => Math.Max(0, rolled + bonus);
}

/// <summary>Temporary Hit Points: <see cref="Dice"/> rolled (False Life's "2d4+4", the unicorn's Shimmering Shield).</summary>
public sealed record TemporaryHitPointsEffect(string Dice)
{
    [JsonIgnore] public DiceExpression Expression => DiceExpression.Parse(Dice);

    /// <summary>
    /// The SRD's rule: Temporary Hit Points don't stack — a creature that has some and receives more keeps whichever it
    /// wants, so the higher (<paramref name="current"/> or <paramref name="gained"/>).
    /// </summary>
    public static int Keep(int current, int gained) => Math.Max(current, gained);
}
