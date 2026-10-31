using Rpg.Localization;
using Rpg.Rules.Dice;

namespace Rpg.Rules.Tests.Dice;

public class DiceExpressionTests
{
    [Theory]
    [InlineData("1d20+5", "1d20+5")]
    [InlineData("d20", "1d20")]
    [InlineData(" 2D6 + 3 ", "2d6+3")]
    [InlineData("1d20 +\t5", "1d20+5")]
    [InlineData("1d20 - 1d4", "1d20-1d4")]
    [InlineData("1d8+1d6-2", "1d8+1d6-2")]
    [InlineData("4d6kh3", "4d6kh3")]
    [InlineData("2d20KL1", "2d20kl1")]
    [InlineData("-1", "-1")]
    [InlineData("+3", "3")]
    [InlineData("10d10", "10d10")]
    public void Parse_ValidExpression_RoundTripsToCanonicalForm(string input, string expected)
    {
        Assert.Equal(expected, DiceExpression.Parse(input).ToString());
    }

    [Fact]
    public void Parse_BuildsTypedTerms()
    {
        var expression = DiceExpression.Parse("4d6kh3-2");

        Assert.Collection(expression.Terms,
            t => Assert.Equal(new DiceTerm(1, 4, 6, new KeepRule(KeepKind.Highest, 3)), t),
            t => Assert.Equal(new ConstantTerm(-1, 2), t));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("1d")]
    [InlineData("d")]
    [InlineData("1d20+")]
    [InlineData("1d20 5")]
    [InlineData("4d6 kh3")]
    [InlineData("1 d20")]
    [InlineData("0d6")]
    [InlineData("1d0")]
    [InlineData("101d6")]
    [InlineData("1d1001")]
    [InlineData("2d6kh3")]
    [InlineData("2d6kh0")]
    [InlineData("2d6kh")]
    [InlineData("1d20++5")]
    [InlineData("99999999999999d6")]
    public void TryParse_InvalidExpression_ReturnsFalseWithMessage(string input)
    {
        Assert.False(DiceExpression.TryParse(input, out var expression, out var error));
        Assert.Null(expression);
        Assert.NotNull(error);
        Assert.Contains("xpression de dés", error.French);
        Assert.Contains("ice expression", error.English);
    }

    [Fact]
    public void Parse_InvalidExpression_ThrowsLocalizedException()
    {
        Assert.Throws<LocalizedException>(() => DiceExpression.Parse("1d20+"));
    }

    [Fact]
    public void Parse_RejectsTooManyTerms()
    {
        var input = string.Join('+', Enumerable.Repeat("1", DiceExpression.MaxTerms + 1));
        Assert.False(DiceExpression.TryParse(input, out _));
    }

    [Theory]
    [InlineData("1d20", true)]
    [InlineData("d20", true)]
    [InlineData("2d20", false)]
    [InlineData("1d20kh1", false)]
    [InlineData("1d12", false)]
    public void IsSingleD20(string input, bool expected)
    {
        var term = Assert.IsType<DiceTerm>(DiceExpression.Parse(input).Terms[0]);
        Assert.Equal(expected, term.IsSingleD20);
    }
}
