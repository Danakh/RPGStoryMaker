using Rpg.Core.Dice;

namespace Rpg.Core.Tests.Dice;

public class RewindableDiceTests
{
    private static List<int> Roll(IRandomSource dice, int count) => [.. Enumerable.Range(0, count).Select(_ => dice.NextInt(1, 100))];

    [Fact]
    public void TakenBack_TheSameRollsComeAgain_ThenNewOnes()
    {
        var expected = Roll(new SeededRandomSource(7), 8);
        var dice = new RewindableDice(new SeededRandomSource(7));
        Assert.Equal(expected.Take(2), Roll(dice, 2));
        dice.Begin();
        Assert.Equal(expected.Skip(2).Take(3), Roll(dice, 3));
        dice.Rewind();
        Assert.Equal(expected.Skip(2).Take(4), Roll(dice, 4));
        dice.End();
        dice.Rewind();
        Assert.Equal(expected.Skip(6), Roll(dice, 2));
    }

    [Fact]
    public void ARollOfAnotherDie_ForgetsWhatWasKept()
    {
        var dice = new RewindableDice(new SeededRandomSource(1));
        dice.Begin([15, 3]);
        Assert.InRange(dice.NextInt(1, 6), 1, 6);
        Assert.Single(dice.Rolls);
    }
}
