namespace Rpg.Rules.Dice;

/// <summary>Source of randomness for every roll in the game. Injected so tests and replays are deterministic.</summary>
public interface IRandomSource
{
    /// <summary>Returns a uniformly distributed integer in [minInclusive, maxInclusive].</summary>
    int NextInt(int minInclusive, int maxInclusive);
}
