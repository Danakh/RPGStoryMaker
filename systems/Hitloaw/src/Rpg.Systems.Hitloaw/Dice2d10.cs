using Rpg.Core.Dice;
using Rpg.Localization;

namespace Rpg.Systems.Hitloaw;

/// <summary>How many reasons make a roll favorable or unfavorable: they cancel out.</summary>
public enum RollBias { Unfavorable = -1, Normal = 0, Favorable = 1 }

/// <summary>
/// The one roll of the game (RULES.md, 1): 2d10 + bonus; favorable or unfavorable, 3d10 of which the two best or the two worst
/// are kept.
/// </summary>
/// <param name="Natural">The two dice kept, without the bonus: 20 = critical success of a check, 2 = critical failure.</param>
public sealed record CheckRoll(IReadOnlyList<int> Dice, int Natural, int Bonus)
{
    public int Total => Natural + Bonus;
    public bool IsCriticalSuccess => Natural == 20;
    public bool IsCriticalFailure => Natural == 2;

    /// <summary>A check: a double 10 always succeeds, a double 1 always fails.</summary>
    public bool Succeeds(int difficulty) => IsCriticalSuccess || (!IsCriticalFailure && Total >= difficulty);

    public static CheckRoll Roll(IRandomSource random, int bonus, RollBias bias = RollBias.Normal)
    {
        int[] dice = [.. Enumerable.Range(0, bias == RollBias.Normal ? 2 : 3).Select(_ => random.NextInt(1, 10))];
        int natural = bias switch
        {
            RollBias.Favorable => dice.Sum() - dice.Min(),
            RollBias.Unfavorable => dice.Sum() - dice.Max(),
            _ => dice.Sum(),
        };
        return new CheckRoll(dice, natural, bonus);
    }

    /// <summary>"2d10 (7, 4) + 5 = 16", "3d10 (7, 4, 9) → 16 + 5 = 21".</summary>
    public override string ToString() =>
        $"{Dice.Count}d10 ({string.Join(", ", Dice)}){(Dice.Count > 2 ? $" → {Natural}" : "")} {(Bonus < 0 ? "−" : "+")} {Math.Abs(Bonus)} = {Total}";

    /// <summary>The bias of several reasons put together.</summary>
    public static RollBias Bias(params ReadOnlySpan<RollBias> reasons)
    {
        int sum = 0;
        foreach (var reason in reasons)
            sum += (int)reason;
        return (RollBias)Math.Sign(sum);
    }
}

internal static class DiceExtensions
{
    /// <summary>Sum of <paramref name="count"/> dice of <paramref name="sides"/> sides.</summary>
    public static int Roll(this IRandomSource random, int count, int sides)
    {
        int sum = 0;
        for (int i = 0; i < count; i++)
            sum += random.NextInt(1, sides);
        return sum;
    }

    /// <summary>"1d6+3", "2d6", "4".</summary>
    public static int Roll(this IRandomSource random, string dice)
    {
        if (!TryParseDice(dice, out int count, out int sides, out int bonus))
            throw new LocalizedException($"Dés invalides : « {dice} ».", $"Invalid dice: \"{dice}\".");
        return random.Roll(count, sides) + bonus;
    }

    /// <summary>One group of dice and a flat bonus, within what a danger or a medicine may do (10 dice of at most 12 sides).</summary>
    public static bool TryParseDice(string? text, out int count, out int sides, out int bonus)
    {
        (count, sides, bonus) = (0, 1, 0);
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var match = System.Text.RegularExpressions.Regex.Match(text.Replace(" ", ""), @"^(?:(\d{1,2})d(\d{1,2}))?(?:\+?(\d{1,2}))?$");
        if (!match.Success)
            return false;
        if (match.Groups[1].Success)
            (count, sides) = (int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value));
        if (match.Groups[3].Success)
            bonus = int.Parse(match.Groups[3].Value);
        return count <= 10 && sides is >= 1 and <= 12 && (count > 0 || bonus > 0);
    }
}
