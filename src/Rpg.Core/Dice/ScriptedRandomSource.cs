using Rpg.Localization;

namespace Rpg.Core.Dice;

/// <summary>
/// Returns pre-recorded values in order, to force exact outcomes in tests and scripted runs
/// (the dice counterpart of <c>ScriptedProvider</c>).
/// </summary>
public sealed class ScriptedRandomSource(params int[] values) : IRandomSource
{
    private int _index;

    /// <summary>Number of values consumed so far.</summary>
    public int Consumed => _index;

    public int NextInt(int minInclusive, int maxInclusive)
    {
        if (_index >= values.Length)
            throw new LocalizedException("Plus aucune valeur de dé préenregistrée.", "No more recorded die values.");
        int value = values[_index++];
        if (value < minInclusive || value > maxInclusive)
            throw new InvalidOperationException($"Scripted value {value} is outside [{minInclusive}, {maxInclusive}].");
        return value;
    }
}
