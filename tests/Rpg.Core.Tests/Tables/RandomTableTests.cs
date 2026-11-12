using Rpg.Core.Dice;
using Rpg.Core.Tables;

namespace Rpg.Core.Tests.Tables;

public class RandomTableTests
{
    private static TableEntry<string> Line(string value, int weight = 1) => new() { Value = value, Weight = weight };

    private static TableEntry<string> Range(int from, int to, string? value = null, string? table = null) =>
        new() { From = from, To = to, Value = value, Table = table };

    [Fact]
    public void AWeightedTable_GivesEachLineItsShare()
    {
        var set = new RandomTableSet<string>([new RandomTable<string> { Id = "road", Entries = [Line("nothing", 3), Line("wolves"), Line("merchant", 2)] }]);
        Assert.Equal("nothing", set.Draw("road", new ScriptedRandomSource(3)).Value);
        Assert.Equal("wolves", set.Draw("road", new ScriptedRandomSource(4)).Value);
        var draw = set.Draw("road", new ScriptedRandomSource(6));
        Assert.Equal("merchant", draw.Value);
        Assert.Equal([new TableRoll("road", 6)], draw.Rolls);
    }

    [Fact]
    public void ATableRolledWithDice_PicksTheLineOfTheTotal_AndFollowsSubTables()
    {
        var set = new RandomTableSet<string>(
        [
            new RandomTable<string> { Id = "forest", Dice = "2d6", Entries = [Range(2, 7, "nothing"), Range(8, 11, table: "beasts"), Range(12, 12, "dragon")] },
            new RandomTable<string> { Id = "beasts", Entries = [Line("wolf"), Line("bear")] },
        ]);
        Assert.Equal("nothing", set.Draw("forest", new ScriptedRandomSource(3, 4)).Value);
        var draw = set.Draw("forest", new ScriptedRandomSource(4, 4, 2));
        Assert.Equal("bear", draw.Value);
        Assert.Equal([new TableRoll("forest", 8), new TableRoll("beasts", 2)], draw.Rolls);
    }

    [Fact]
    public void TheSameSeed_GivesTheSameDraws()
    {
        var set = new RandomTableSet<string>([new RandomTable<string> { Id = "t", Entries = [Line("a"), Line("b"), Line("c"), Line("d")] }]);
        string Draws(ulong seed)
        {
            var random = new SeededRandomSource(seed);
            return string.Concat(Enumerable.Range(0, 20).Select(_ => set.Draw("t", random).Value));
        }
        Assert.Equal(Draws(7), Draws(7));
        Assert.NotEqual(Draws(7), Draws(8));
    }

    [Fact]
    public void InvalidTables_AreRefused_WithEveryProblem()
    {
        var error = Assert.Throws<InvalidDataException>(() => new RandomTableSet<string>(
        [
            new RandomTable<string> { Id = "empty" },
            new RandomTable<string> { Id = "gap", Dice = "1d6", Entries = [Range(1, 2, "a"), Range(4, 6, "b")] },
            new RandomTable<string> { Id = "twice", Dice = "1d4", Entries = [Range(1, 3, "a"), Range(3, 4, "b")] },
            new RandomTable<string> { Id = "lost", Entries = [new TableEntry<string> { Table = "nowhere" }] },
            new RandomTable<string> { Id = "loop", Entries = [new TableEntry<string> { Table = "back" }] },
            new RandomTable<string> { Id = "back", Entries = [new TableEntry<string> { Table = "loop" }] },
            new RandomTable<string> { Id = "weight", Entries = [Line("a", 0)] },
        ]));
        Assert.Contains("\"empty\" has no entry", error.Message);
        Assert.Contains("\"gap\": result 3 of 1d6 is given by 0 entries", error.Message);
        Assert.Contains("\"twice\": result 3 of 1d4 is given by 2 entries", error.Message);
        Assert.Contains("unknown sub-table \"nowhere\"", error.Message);
        Assert.Contains("\"loop\" sends back to itself", error.Message);
        Assert.Contains("\"weight\": every weight must be at least 1", error.Message);
    }

    [Fact]
    public void DiceExpressions_KnowTheirLowestAndHighestTotals()
    {
        Assert.Equal((2, 12), (DiceExpression.Parse("2d6").Minimum, DiceExpression.Parse("2d6").Maximum));
        Assert.Equal((3, 18), (DiceExpression.Parse("4d6kh3").Minimum, DiceExpression.Parse("4d6kh3").Maximum));
        Assert.Equal((-3, 19), (DiceExpression.Parse("1d20-1d4").Minimum, DiceExpression.Parse("1d20-1d4").Maximum));
    }
}
