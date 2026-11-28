using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Core.Dice;

namespace Rpg.Systems.Srd521.Checks;

public enum D20TestKind
{
    AbilityCheck,
    SavingThrow,
    AttackRoll,
}

/// <summary>What is being tested, independently of who rolls it.</summary>
public sealed record D20TestSpec(D20TestKind Kind, Ability Ability)
{
    public Skill? Skill { get; init; }
    /// <summary>For ability checks made with a tool: its item id (e.g. "thieves-tools"); the tool's ability is <see cref="Ability"/>.</summary>
    public string? Tool { get; init; }
    /// <summary>For a check with a tool: the skills used with it (<c>ToolDefinition.Skills</c>) — proficiency in one gives Advantage.</summary>
    public IReadOnlyList<Skill> ToolSkills { get; init; } = [];
    /// <summary>Difficulty class (or target AC). Null for open-ended rolls such as contests.</summary>
    public int? Dc { get; init; }
    /// <summary>For saving throws: the condition the save protects against (enables "advantage vs. Poisoned" traits).</summary>
    public Condition? Against { get; init; }
    public bool RequiresSight { get; init; }
    public bool RequiresHearing { get; init; }
    /// <summary>Situational advantage/disadvantage granted by the GM.</summary>
    public RollMode Situational { get; init; } = RollMode.Normal;

    public static D20TestSpec Check(Skill skill, int? dc = null) =>
        new(D20TestKind.AbilityCheck, Skills.AbilityOf(skill)) { Skill = skill, Dc = dc };

    public static D20TestSpec Check(Ability ability, int? dc = null) =>
        new(D20TestKind.AbilityCheck, ability) { Dc = dc };

    public static D20TestSpec Save(Ability ability, int? dc = null) =>
        new(D20TestKind.SavingThrow, ability) { Dc = dc };
}

/// <summary>A flat bonus or penalty with its origin, e.g. (Proficiency, +2).</summary>
public sealed record D20Modifier(LocalizedText Source, int Value);

public sealed record AdvantageSource(LocalizedText Source, RollMode Mode);

/// <summary>Everything needed to resolve one d20 test: the spec plus all contributions gathered from the roller.</summary>
public sealed class D20TestSetup(D20TestSpec spec)
{
    public D20TestSpec Spec { get; } = spec;
    public List<D20Modifier> Modifiers { get; } = [];
    public List<AdvantageSource> AdvantageSources { get; } = [];
    /// <summary>Reasons the test automatically fails (e.g. Paralyzed on a Dexterity save).</summary>
    public List<LocalizedText> AutoFailSources { get; } = [];
    /// <summary>Halfling Luck: d20 results of 1 are rerolled once.</summary>
    public LocalizedText? RerollNaturalOnesSource { get; set; }
    /// <summary>Reliable Talent: a d20 roll below <see cref="MinimumNatural"/> counts as it (an ability check with a proficient skill or tool).</summary>
    public LocalizedText? MinimumNaturalSource { get; set; }
    public int MinimumNatural { get; set; }
    /// <summary>Indomitable Might: a Strength check or saving throw total below <see cref="MinimumTotal"/> (the Strength score) counts as it.</summary>
    public LocalizedText? MinimumTotalSource { get; set; }
    public int MinimumTotal { get; set; }

    public D20TestSetup AddModifier(LocalizedText source, int value)
    {
        if (value != 0)
            Modifiers.Add(new D20Modifier(source, value));
        return this;
    }

    public D20TestSetup AddAdvantage(LocalizedText source, RollMode mode)
    {
        if (mode != RollMode.Normal)
            AdvantageSources.Add(new AdvantageSource(source, mode));
        return this;
    }

    /// <summary>
    /// Any number of advantage sources and any number of disadvantage sources cancel out:
    /// one of each (or more) gives a normal roll.
    /// </summary>
    public RollMode EffectiveMode
    {
        get
        {
            var modes = AdvantageSources.Select(a => a.Mode).Append(Spec.Situational).ToHashSet();
            bool advantage = modes.Contains(RollMode.Advantage);
            bool disadvantage = modes.Contains(RollMode.Disadvantage);
            return advantage == disadvantage ? RollMode.Normal : advantage ? RollMode.Advantage : RollMode.Disadvantage;
        }
    }

    public int TotalModifier => Modifiers.Sum(m => m.Value);
}

public sealed record D20TestResult(
    D20TestSetup Setup,
    RollMode Mode,
    IReadOnlyList<DieResult> Dice,
    int Natural,
    int Total,
    bool AutoFailed)
{
    public D20TestSpec Spec => Setup.Spec;

    /// <summary>A failed save turned into a success by a feature (a monster's Legendary Resistance).</summary>
    public bool ForcedSuccess { get; init; }

    /// <summary>Null when there is no DC (contests, open rolls).</summary>
    public bool? Success
    {
        get
        {
            if (ForcedSuccess)
                return true;
            if (AutoFailed)
                return false;
            if (Spec.Kind == D20TestKind.AttackRoll)
            {
                // Attack rolls: a natural 20 always hits and a natural 1 always misses.
                if (Natural == 20) return true;
                if (Natural == 1) return false;
            }
            return Spec.Dc is { } dc ? Total >= dc : null;
        }
    }

    public bool IsCriticalHit => Spec.Kind == D20TestKind.AttackRoll && Natural == 20 && !AutoFailed;
}

public static class D20TestResolver
{
    /// <summary>
    /// Rolls the d20 (twice with advantage/disadvantage), applies rerolls of natural 1s, then adds modifiers.
    /// The dice are always rolled, even for an automatic failure, so the log stays consistent.
    /// </summary>
    public static D20TestResult Resolve(D20TestSetup setup, IRandomSource random)
    {
        var mode = setup.EffectiveMode;
        int diceCount = mode == RollMode.Normal ? 1 : 2;

        var dice = new List<DieResult>();
        var values = new int[diceCount];
        for (int i = 0; i < diceCount; i++)
        {
            values[i] = random.NextInt(1, 20);
            if (values[i] == 1 && setup.RerollNaturalOnesSource is not null)
            {
                dice.Add(new DieResult(20, 1, Kept: false));
                values[i] = random.NextInt(1, 20);
            }
        }

        int keptIndex = mode switch
        {
            RollMode.Advantage => values[0] >= values[1] ? 0 : 1,
            RollMode.Disadvantage => values[0] <= values[1] ? 0 : 1,
            _ => 0,
        };
        for (int i = 0; i < diceCount; i++)
            dice.Add(new DieResult(20, values[i], Kept: i == keptIndex));

        int natural = values[keptIndex];
        if (setup.MinimumNaturalSource is not null && natural < setup.MinimumNatural)
            natural = setup.MinimumNatural;
        int total = natural + setup.TotalModifier;
        // Indomitable Might: the Strength score in place of a lower total.
        if (setup.MinimumTotalSource is not null && total < setup.MinimumTotal)
            total = setup.MinimumTotal;
        return new D20TestResult(setup, mode, dice, natural, total, setup.AutoFailSources.Count > 0);
    }

    /// <summary>
    /// Contest between two tests (e.g. Stealth vs. Perception). Returns 1 if the first wins, -1 if the second wins,
    /// 0 on a tie (the situation stays unchanged, as per the rules).
    /// </summary>
    public static int CompareContest(D20TestResult first, D20TestResult second) =>
        (first.AutoFailed, second.AutoFailed) switch
        {
            (true, true) => 0,
            (true, false) => -1,
            (false, true) => 1,
            _ => Math.Sign(first.Total - second.Total),
        };
}
