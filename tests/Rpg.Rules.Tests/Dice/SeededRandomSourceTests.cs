using Rpg.Rules.Dice;

namespace Rpg.Rules.Tests.Dice;

public class SeededRandomSourceTests
{
    [Fact]
    public void SameSeed_ProducesSameSequence()
    {
        var a = new SeededRandomSource(2026);
        var b = new SeededRandomSource(2026);

        for (int i = 0; i < 100; i++)
            Assert.Equal(a.NextUInt64(), b.NextUInt64());
    }

    [Fact]
    public void DifferentSeeds_ProduceDifferentSequences()
    {
        var a = new SeededRandomSource(1);
        var b = new SeededRandomSource(2);

        Assert.NotEqual(
            Enumerable.Range(0, 10).Select(_ => a.NextUInt64()),
            Enumerable.Range(0, 10).Select(_ => b.NextUInt64()));
    }

    [Fact]
    public void RestoredState_ContinuesTheSameSequence()
    {
        var original = new SeededRandomSource(99);
        for (int i = 0; i < 17; i++)
            original.NextInt(1, 20);

        var restored = SeededRandomSource.FromState(original.GetState());

        for (int i = 0; i < 100; i++)
            Assert.Equal(original.NextInt(1, 20), restored.NextInt(1, 20));
    }

    [Fact]
    public void FromState_RejectsAllZeroState()
    {
        Assert.Throws<ArgumentException>(() => SeededRandomSource.FromState(default));
    }

    [Fact]
    public void NextInt_CoversWholeRangeAndNothingElse()
    {
        var random = new SeededRandomSource(7);
        var counts = new int[21];
        for (int i = 0; i < 20_000; i++)
            counts[random.NextInt(1, 20)]++;

        Assert.Equal(0, counts[0]);
        for (int face = 1; face <= 20; face++)
            Assert.InRange(counts[face], 800, 1200); // expected 1000 per face
    }

    [Fact]
    public void NextInt_SingleValueRange()
    {
        Assert.Equal(5, new SeededRandomSource(0).NextInt(5, 5));
    }

    [Fact]
    public void NextInt_FullIntRange_DoesNotOverflow()
    {
        var random = new SeededRandomSource(3);
        for (int i = 0; i < 100; i++)
            random.NextInt(int.MinValue, int.MaxValue);
    }

    [Fact]
    public void NextInt_InvertedBounds_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SeededRandomSource(0).NextInt(10, 1));
    }
}
