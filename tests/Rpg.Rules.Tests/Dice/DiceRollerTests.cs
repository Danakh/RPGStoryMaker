using Rpg.Rules.Dice;

namespace Rpg.Rules.Tests.Dice;

public class DiceRollerTests
{
    /// <summary>Returns a fixed sequence of values, to assert exact outcomes.</summary>
    private sealed class FixedRandomSource(params int[] values) : IRandomSource
    {
        private int _index;

        public int NextInt(int minInclusive, int maxInclusive)
        {
            int value = values[_index++];
            Assert.InRange(value, minInclusive, maxInclusive);
            return value;
        }
    }

    [Fact]
    public void Roll_SumsDiceAndConstants()
    {
        var result = new DiceRoller(new FixedRandomSource(3, 5, 2)).Roll("2d6+1d4-1");

        Assert.Equal(3 + 5 + 2 - 1, result.Total);
        Assert.Equal("2d6+1d4-1 : [3, 5] + [2] - 1 = 9", result.Describe());
    }

    [Fact]
    public void Roll_NegativeDiceTermIsSubtracted()
    {
        var result = new DiceRoller(new FixedRandomSource(4)).Roll("10-1d6");

        Assert.Equal(6, result.Total);
    }

    [Fact]
    public void Roll_KeepHighest_DropsLowestDice()
    {
        var result = new DiceRoller(new FixedRandomSource(2, 6, 1, 4)).Roll("4d6kh3");

        Assert.Equal(12, result.Total);
        Assert.Equal([true, true, false, true], result.Terms[0].Dice.Select(d => d.Kept));
        Assert.Equal("4d6kh3 : [2, 6, (1), 4] = 12", result.Describe());
    }

    [Fact]
    public void Roll_KeepLowest_WithTies_KeepsEarliestDie()
    {
        var result = new DiceRoller(new FixedRandomSource(3, 3)).Roll("2d20kl1");

        Assert.Equal(3, result.Total);
        Assert.Equal([true, false], result.Terms[0].Dice.Select(d => d.Kept));
    }

    [Theory]
    [InlineData(RollMode.Advantage, 7, 15, 15)]
    [InlineData(RollMode.Advantage, 15, 7, 15)]
    [InlineData(RollMode.Disadvantage, 7, 15, 7)]
    [InlineData(RollMode.Disadvantage, 15, 7, 7)]
    public void Roll_AdvantageAndDisadvantage_KeepTheRightD20(RollMode mode, int first, int second, int kept)
    {
        var result = new DiceRoller(new FixedRandomSource(first, second)).Roll("1d20+3", mode);

        Assert.Equal(kept + 3, result.Total);
        Assert.Equal(kept, result.NaturalD20);
        Assert.Equal(2, result.Terms[0].Dice.Count);
        Assert.Single(result.Terms[0].Dice, d => d.Kept);
    }

    [Fact]
    public void Roll_AdvantageAppliesOnlyToTheD20()
    {
        var result = new DiceRoller(new FixedRandomSource(18, 4, 6)).Roll("1d20+1d6", RollMode.Advantage);

        Assert.Equal(18 + 6, result.Total);
        Assert.Single(result.Terms[1].Dice);
        Assert.Equal("1d20+1d6 (avantage) : [18, (4)] + [6] = 24", result.Describe());
    }

    [Theory]
    [InlineData("2d6")]
    [InlineData("2d20")]
    [InlineData("5")]
    public void Roll_AdvantageWithoutSingleD20_Throws(string expression)
    {
        var roller = new DiceRoller(new SeededRandomSource(1));
        Assert.Throws<InvalidOperationException>(() => roller.Roll(expression, RollMode.Advantage));
    }

    [Theory]
    [InlineData(20, 20)]
    [InlineData(1, 1)]
    public void NaturalD20_ReportsKeptD20(int value, int expected)
    {
        var result = new DiceRoller(new FixedRandomSource(value)).Roll("1d20+7");
        Assert.Equal(expected, result.NaturalD20);
    }

    [Fact]
    public void NaturalD20_IsNullWithoutSingleD20()
    {
        var result = new DiceRoller(new FixedRandomSource(3, 4)).Roll("2d6");
        Assert.Null(result.NaturalD20);
    }

    [Fact]
    public void Roll_WithRealRandom_StaysWithinBounds()
    {
        var roller = new DiceRoller(new SeededRandomSource(42));
        for (int i = 0; i < 1000; i++)
            Assert.InRange(roller.Roll("3d6+2").Total, 5, 20);
    }

    [Fact]
    public void Roll_SameSeed_SameResults()
    {
        var a = new DiceRoller(new SeededRandomSource(123));
        var b = new DiceRoller(new SeededRandomSource(123));

        for (int i = 0; i < 50; i++)
            Assert.Equal(a.Roll("1d20+1d8", RollMode.Advantage).Describe(), b.Roll("1d20+1d8", RollMode.Advantage).Describe());
    }

    [Theory]
    [InlineData("adv", RollMode.Advantage)]
    [InlineData("Avantage", RollMode.Advantage)]
    [InlineData("disadvantage", RollMode.Disadvantage)]
    [InlineData("désavantage", RollMode.Disadvantage)]
    [InlineData("", RollMode.Normal)]
    [InlineData(null, RollMode.Normal)]
    public void RollModes_TryParse(string? text, RollMode expected)
    {
        Assert.True(RollModes.TryParse(text, out var mode));
        Assert.Equal(expected, mode);
    }

    [Fact]
    public void RollModes_TryParse_RejectsUnknown()
    {
        Assert.False(RollModes.TryParse("double", out _));
    }
}
