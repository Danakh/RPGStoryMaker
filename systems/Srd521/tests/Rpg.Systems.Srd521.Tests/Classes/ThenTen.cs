using Rpg.Core.Dice;

namespace Rpg.Systems.Srd521.Tests.Classes;

/// <summary>The scripted dice, then 10 (or the die's maximum when lower) for every later roll.</summary>
internal sealed class ThenTen(params int[] dice) : IRandomSource
{
    private readonly ScriptedRandomSource _scripted = new(dice);
    private int _used;

    public int NextInt(int minInclusive, int maxInclusive) =>
        _used++ < dice.Length ? _scripted.NextInt(minInclusive, maxInclusive) : Math.Clamp(10, minInclusive, maxInclusive);
}
