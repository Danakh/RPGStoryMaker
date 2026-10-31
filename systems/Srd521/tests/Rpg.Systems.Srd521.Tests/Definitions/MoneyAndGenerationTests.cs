using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Core.Dice;

namespace Rpg.Systems.Srd521.Tests.Definitions;

public class MoneyAndGenerationTests
{
    [Theory]
    [InlineData("15 gp", 1500)]
    [InlineData("5 sp", 50)]
    [InlineData("2 cp", 2)]
    [InlineData("1 ep", 50)]
    [InlineData("1 pp", 1000)]
    [InlineData("12 po", 1200)]
    [InlineData("3 pa", 30)]
    [InlineData("0 gp", 0)]
    [InlineData("10gp", 1000)]
    public void Money_Parse(string text, long copper)
    {
        Assert.Equal(copper, Money.Parse(text).CopperPieces);
    }

    [Theory]
    [InlineData("")]
    [InlineData("gp")]
    [InlineData("5 xx")]
    [InlineData("-5 gp")]
    public void Money_Parse_RejectsInvalid(string text)
    {
        Assert.Throws<LocalizedException>(() => Money.Parse(text));
    }

    [Theory]
    [InlineData(1250, "12 po 5 pa", "12 GP 5 SP")]
    [InlineData(7, "7 pc", "7 CP")]
    [InlineData(0, "0 po", "0 GP")]
    [InlineData(1801, "18 po 1 pc", "18 GP 1 CP")]
    public void Money_Format(long copper, string french, string english)
    {
        Assert.Equal(french, Money.Cp(copper).Format(Language.French));
        Assert.Equal(english, Money.Cp(copper).Format(Language.English));
    }

    [Fact]
    public void Money_Format_GroupsThousands()
    {
        Assert.Equal("1,500 GP", Money.Gp(1500).Format(Language.English));
        Assert.Matches(@"^1\s500 po$", Money.Gp(1500).Format(Language.French));
    }

    [Fact]
    public void Money_Arithmetic()
    {
        Assert.Equal(Money.Gp(18), Money.Gp(14) + Money.Gp(4));
        Assert.True(Money.Sp(11) > Money.Gp(1));
    }

    [Fact]
    public void StandardArray_Permutation()
    {
        Assert.True(AbilityScoreGeneration.IsPermutationOf(new AbilityScores(8, 15, 14, 10, 13, 12), AbilityScoreGeneration.StandardArray));
        Assert.False(AbilityScoreGeneration.IsPermutationOf(new AbilityScores(15, 15, 14, 10, 13, 12), AbilityScoreGeneration.StandardArray));
    }

    [Fact]
    public void PointBuy_CostsAndBudget()
    {
        Assert.Equal(27, AbilityScoreGeneration.PointBuyCost(new AbilityScores(15, 15, 15, 8, 8, 8)));
        Assert.True(AbilityScoreGeneration.IsValidPointBuy(new AbilityScores(15, 14, 13, 12, 10, 8)));
        Assert.False(AbilityScoreGeneration.IsValidPointBuy(new AbilityScores(15, 15, 15, 9, 8, 8)));
        Assert.Null(AbilityScoreGeneration.PointBuyCost(new AbilityScores(16, 8, 8, 8, 8, 8)));
        Assert.Null(AbilityScoreGeneration.PointBuyCost(new AbilityScores(7, 8, 8, 8, 8, 8)));
    }

    [Fact]
    public void Roll_SixScoresOf4d6KeepThree()
    {
        var rolls = AbilityScoreGeneration.Roll(new SeededRandomSource(5));

        Assert.Equal(6, rolls.Count);
        Assert.All(rolls, r =>
        {
            Assert.InRange(r.Total, 3, 18);
            Assert.Equal(4, r.Terms[0].Dice.Count);
            Assert.Equal(3, r.Terms[0].Dice.Count(d => d.Kept));
        });
    }
}
