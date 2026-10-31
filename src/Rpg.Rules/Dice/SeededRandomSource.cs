using System.Numerics;

namespace Rpg.Rules.Dice;

/// <summary>Serializable state of a <see cref="SeededRandomSource"/>, so a saved game resumes the exact same dice sequence.</summary>
public readonly record struct RandomState(ulong S0, ulong S1, ulong S2, ulong S3);

/// <summary>
/// xoshiro256** generator seeded through SplitMix64. Implemented here (rather than using System.Random)
/// so that sequences are stable across .NET versions and the state can be saved and restored.
/// Not thread-safe: use one instance per game session.
/// </summary>
public sealed class SeededRandomSource : IRandomSource
{
    private ulong _s0, _s1, _s2, _s3;

    public SeededRandomSource(ulong seed)
    {
        ulong x = seed;
        _s0 = SplitMix64(ref x);
        _s1 = SplitMix64(ref x);
        _s2 = SplitMix64(ref x);
        _s3 = SplitMix64(ref x);
    }

    private SeededRandomSource(RandomState state)
    {
        if (state is { S0: 0, S1: 0, S2: 0, S3: 0 })
            throw new ArgumentException("L'état aléatoire ne peut pas être entièrement nul.", nameof(state));
        (_s0, _s1, _s2, _s3) = (state.S0, state.S1, state.S2, state.S3);
    }

    public static SeededRandomSource FromState(RandomState state) => new(state);

    public static SeededRandomSource CreateRandom() => new((ulong)Random.Shared.NextInt64());

    public RandomState GetState() => new(_s0, _s1, _s2, _s3);

    public ulong NextUInt64()
    {
        ulong result = BitOperations.RotateLeft(_s1 * 5, 7) * 9;
        ulong t = _s1 << 17;
        _s2 ^= _s0;
        _s3 ^= _s1;
        _s1 ^= _s2;
        _s0 ^= _s3;
        _s2 ^= t;
        _s3 = BitOperations.RotateLeft(_s3, 45);
        return result;
    }

    public int NextInt(int minInclusive, int maxInclusive)
    {
        if (maxInclusive < minInclusive)
            throw new ArgumentOutOfRangeException(nameof(maxInclusive), "La borne max doit être supérieure ou égale à la borne min.");

        ulong range = (ulong)((long)maxInclusive - minInclusive) + 1;
        // Rejection sampling: discard the 2^64 mod range lowest values to avoid modulo bias.
        ulong threshold = unchecked(0UL - range) % range;
        ulong value;
        do
        {
            value = NextUInt64();
        } while (value < threshold);

        return (int)(minInclusive + (long)(value % range));
    }

    private static ulong SplitMix64(ref ulong x)
    {
        ulong z = x += 0x9E3779B97F4A7C15;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
        return z ^ (z >> 31);
    }
}
