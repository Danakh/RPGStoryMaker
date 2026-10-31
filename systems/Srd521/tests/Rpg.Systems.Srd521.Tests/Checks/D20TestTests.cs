using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Core.Dice;

namespace Rpg.Systems.Srd521.Tests.Checks;

public class D20TestTests
{
    private static D20TestSetup Setup(D20TestSpec spec, params (string Source, int Value)[] modifiers)
    {
        var setup = new D20TestSetup(spec);
        foreach (var (source, value) in modifiers)
            setup.AddModifier(LocalizedText.Invariant(source), value);
        return setup;
    }

    [Fact]
    public void Resolve_AddsModifiersAndComparesToDc()
    {
        var setup = Setup(D20TestSpec.Check(Skill.Stealth, dc: 15), ("DEX", 3), ("Maîtrise", 2));

        var result = D20TestResolver.Resolve(setup, new ScriptedRandomSource(10));

        Assert.Equal(15, result.Total);
        Assert.Equal(10, result.Natural);
        Assert.True(result.Success);
    }

    [Fact]
    public void Resolve_BelowDc_Fails()
    {
        var result = D20TestResolver.Resolve(Setup(D20TestSpec.Save(Ability.Wisdom, dc: 12), ("SAG", 1)), new ScriptedRandomSource(10));

        Assert.False(result.Success);
    }

    [Fact]
    public void Resolve_WithoutDc_HasNoSuccess()
    {
        var result = D20TestResolver.Resolve(Setup(D20TestSpec.Check(Skill.Perception)), new ScriptedRandomSource(12));

        Assert.Null(result.Success);
    }

    [Fact]
    public void AddModifier_IgnoresZero()
    {
        var setup = Setup(D20TestSpec.Check(Ability.Strength), ("FOR", 0));
        Assert.Empty(setup.Modifiers);
    }

    [Fact]
    public void Checks_NaturalTwentyIsNotAnAutomaticSuccess()
    {
        var result = D20TestResolver.Resolve(Setup(D20TestSpec.Check(Skill.Athletics, dc: 25)), new ScriptedRandomSource(20));

        Assert.False(result.Success);
    }

    [Fact]
    public void Attacks_NaturalTwentyAlwaysHitsAndIsCritical()
    {
        var spec = new D20TestSpec(D20TestKind.AttackRoll, Ability.Strength) { Dc = 30 };
        var result = D20TestResolver.Resolve(Setup(spec), new ScriptedRandomSource(20));

        Assert.True(result.Success);
        Assert.True(result.IsCriticalHit);
    }

    [Fact]
    public void Attacks_NaturalOneAlwaysMisses()
    {
        var spec = new D20TestSpec(D20TestKind.AttackRoll, Ability.Strength) { Dc = 5 };
        var result = D20TestResolver.Resolve(Setup(spec, ("FOR", 10)), new ScriptedRandomSource(1));

        Assert.False(result.Success);
    }

    [Theory]
    [InlineData(new[] { RollMode.Advantage }, RollMode.Advantage)]
    [InlineData(new[] { RollMode.Disadvantage }, RollMode.Disadvantage)]
    [InlineData(new[] { RollMode.Advantage, RollMode.Disadvantage }, RollMode.Normal)]
    [InlineData(new[] { RollMode.Advantage, RollMode.Advantage, RollMode.Disadvantage }, RollMode.Normal)]
    [InlineData(new[] { RollMode.Disadvantage, RollMode.Disadvantage }, RollMode.Disadvantage)]
    [InlineData(new RollMode[0], RollMode.Normal)]
    public void EffectiveMode_AdvantageAndDisadvantageCancelOut(RollMode[] sources, RollMode expected)
    {
        var setup = Setup(D20TestSpec.Check(Ability.Dexterity));
        foreach (var (mode, i) in sources.Select((m, i) => (m, i)))
            setup.AddAdvantage(LocalizedText.Invariant($"source {i}"), mode);

        Assert.Equal(expected, setup.EffectiveMode);
    }

    [Fact]
    public void EffectiveMode_IncludesSituationalMode()
    {
        var setup = Setup(D20TestSpec.Check(Ability.Dexterity) with { Situational = RollMode.Advantage });
        setup.AddAdvantage(LocalizedText.Invariant("Empoisonné"), RollMode.Disadvantage);

        Assert.Equal(RollMode.Normal, setup.EffectiveMode);
    }

    [Theory]
    [InlineData(RollMode.Advantage, 4, 17, 17)]
    [InlineData(RollMode.Disadvantage, 4, 17, 4)]
    public void Resolve_AdvantageRollsTwoDice(RollMode mode, int first, int second, int kept)
    {
        var setup = Setup(D20TestSpec.Check(Ability.Dexterity));
        setup.AddAdvantage(LocalizedText.Invariant("test"), mode);

        var result = D20TestResolver.Resolve(setup, new ScriptedRandomSource(first, second));

        Assert.Equal(kept, result.Natural);
        Assert.Equal(2, result.Dice.Count);
        Assert.Single(result.Dice, d => d.Kept);
    }

    [Fact]
    public void Resolve_RerollNaturalOnes_ReplacesTheOne()
    {
        var setup = Setup(D20TestSpec.Check(Ability.Dexterity));
        setup.RerollNaturalOnesSource = LocalizedText.Invariant("Chance");
        var random = new ScriptedRandomSource(1, 14);

        var result = D20TestResolver.Resolve(setup, random);

        Assert.Equal(14, result.Natural);
        Assert.Equal(2, random.Consumed);
        Assert.Equal([1, 14], result.Dice.Select(d => d.Value));
        Assert.Equal([false, true], result.Dice.Select(d => d.Kept));
    }

    [Fact]
    public void Resolve_RerollNaturalOnes_WithDisadvantage_RerollsOnlyTheOne()
    {
        var setup = Setup(D20TestSpec.Check(Ability.Dexterity));
        setup.RerollNaturalOnesSource = LocalizedText.Invariant("Chance");
        setup.AddAdvantage(LocalizedText.Invariant("Empoisonné"), RollMode.Disadvantage);

        // First die 1 → rerolled into 9; second die 12. Disadvantage keeps 9.
        var result = D20TestResolver.Resolve(setup, new ScriptedRandomSource(1, 9, 12));

        Assert.Equal(9, result.Natural);
    }

    [Fact]
    public void Resolve_WithoutLuck_NaturalOneStays()
    {
        var random = new ScriptedRandomSource(1);
        var result = D20TestResolver.Resolve(Setup(D20TestSpec.Check(Ability.Dexterity)), random);

        Assert.Equal(1, result.Natural);
        Assert.Equal(1, random.Consumed);
    }

    [Fact]
    public void Resolve_AutoFail_StillRollsButFails()
    {
        var setup = Setup(D20TestSpec.Save(Ability.Dexterity, dc: 5), ("DEX", 5));
        setup.AutoFailSources.Add(LocalizedText.Invariant("Paralysé"));

        var result = D20TestResolver.Resolve(setup, new ScriptedRandomSource(20));

        Assert.True(result.AutoFailed);
        Assert.False(result.Success);
    }

    [Theory]
    [InlineData(15, 12, 1)]
    [InlineData(10, 12, -1)]
    [InlineData(12, 12, 0)]
    public void CompareContest(int first, int second, int expected)
    {
        var a = D20TestResolver.Resolve(Setup(D20TestSpec.Check(Skill.Stealth)), new ScriptedRandomSource(first));
        var b = D20TestResolver.Resolve(Setup(D20TestSpec.Check(Skill.Perception)), new ScriptedRandomSource(second));

        Assert.Equal(expected, D20TestResolver.CompareContest(a, b));
    }

    [Fact]
    public void ConditionState_ClampsExhaustion()
    {
        Assert.Equal(6, ConditionState.None.WithExhaustion(9).ExhaustionLevel);
        Assert.Equal(0, ConditionState.None.WithExhaustion(-1).ExhaustionLevel);
    }
}
