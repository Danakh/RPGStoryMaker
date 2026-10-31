using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Core.Dice;

namespace Rpg.Systems.Srd521.Tests.Conditions;

public class ConditionRulesTests
{
    private static D20TestSetup Apply(D20TestSpec spec, ConditionState conditions)
    {
        var setup = new D20TestSetup(spec);
        ConditionRules.ApplyToOwnTest(setup, conditions);
        return setup;
    }

    private static ConditionState With(params Condition[] conditions) =>
        conditions.Aggregate(ConditionState.None, (state, c) => state.With(c));

    [Theory]
    [InlineData(Condition.Poisoned)]
    [InlineData(Condition.Frightened)]
    public void PoisonedAndFrightened_DisadvantageOnChecksNotSaves(Condition condition)
    {
        Assert.Equal(RollMode.Disadvantage, Apply(D20TestSpec.Check(Skill.Athletics), With(condition)).EffectiveMode);
        Assert.Equal(RollMode.Normal, Apply(D20TestSpec.Save(Ability.Constitution), With(condition)).EffectiveMode);
    }

    [Fact]
    public void Restrained_DisadvantageOnDexteritySavesOnly()
    {
        Assert.Equal(RollMode.Disadvantage, Apply(D20TestSpec.Save(Ability.Dexterity), With(Condition.Restrained)).EffectiveMode);
        Assert.Equal(RollMode.Normal, Apply(D20TestSpec.Save(Ability.Strength), With(Condition.Restrained)).EffectiveMode);
        Assert.Equal(RollMode.Normal, Apply(D20TestSpec.Check(Skill.Acrobatics), With(Condition.Restrained)).EffectiveMode);
    }

    [Theory]
    [InlineData(Condition.Paralyzed, Ability.Strength, true)]
    [InlineData(Condition.Stunned, Ability.Dexterity, true)]
    [InlineData(Condition.Unconscious, Ability.Dexterity, true)]
    [InlineData(Condition.Petrified, Ability.Strength, true)]
    [InlineData(Condition.Paralyzed, Ability.Wisdom, false)]
    public void Incapacitating_AutoFailStrengthAndDexteritySaves(Condition condition, Ability ability, bool autoFail)
    {
        var setup = Apply(D20TestSpec.Save(ability), With(condition));
        Assert.Equal(autoFail, setup.AutoFailSources.Count > 0);
    }

    [Fact]
    public void Blinded_FailsChecksRequiringSight()
    {
        var sight = D20TestSpec.Check(Skill.Perception) with { RequiresSight = true };
        var hearing = D20TestSpec.Check(Skill.Perception) with { RequiresHearing = true };

        Assert.NotEmpty(Apply(sight, With(Condition.Blinded)).AutoFailSources);
        Assert.Empty(Apply(hearing, With(Condition.Blinded)).AutoFailSources);
        Assert.NotEmpty(Apply(hearing, With(Condition.Deafened)).AutoFailSources);
    }

    [Theory]
    [InlineData(1, -2)]
    [InlineData(3, -6)]
    public void Exhaustion_PenalizesAllD20Tests(int level, int penalty)
    {
        var conditions = ConditionState.None.WithExhaustion(level);

        Assert.Equal(penalty, Apply(D20TestSpec.Check(Skill.Stealth), conditions).TotalModifier);
        Assert.Equal(penalty, Apply(D20TestSpec.Save(Ability.Wisdom), conditions).TotalModifier);
    }

    [Fact]
    public void AttackRolls_ProneDisadvantage_InvisibleAdvantage()
    {
        var attack = new D20TestSpec(D20TestKind.AttackRoll, Ability.Strength);

        Assert.Equal(RollMode.Disadvantage, Apply(attack, With(Condition.Prone)).EffectiveMode);
        Assert.Equal(RollMode.Advantage, Apply(attack, With(Condition.Invisible)).EffectiveMode);
        Assert.Equal(RollMode.Normal, Apply(attack, With(Condition.Invisible, Condition.Poisoned)).EffectiveMode);
    }
}
