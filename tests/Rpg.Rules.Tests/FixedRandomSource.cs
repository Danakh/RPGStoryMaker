using Rpg.Rules.Dice;

namespace Rpg.Rules.Tests;

/// <summary>Returns a fixed sequence of values, to assert exact outcomes.</summary>
internal sealed class FixedRandomSource(params int[] values) : IRandomSource
{
    private int _index;

    public int Consumed => _index;

    public int NextInt(int minInclusive, int maxInclusive)
    {
        if (_index >= values.Length)
            throw new InvalidOperationException("FixedRandomSource : plus de valeurs.");
        int value = values[_index++];
        Assert.InRange(value, minInclusive, maxInclusive);
        return value;
    }
}
