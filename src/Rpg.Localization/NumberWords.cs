using System.Text.RegularExpressions;

namespace Rpg.Localization;

/// <summary>Small numbers written in words ("21" → "vingt et un", "twenty-one").</summary>
public static partial class NumberWords
{
    private static readonly LocalizedText[] Units =
    [
        new("zéro", "zero"), new("un", "one"), new("deux", "two"), new("trois", "three"), new("quatre", "four"), new("cinq", "five"), new("six", "six"), new("sept", "seven"),
        new("huit", "eight"), new("neuf", "nine"), new("dix", "ten"), new("onze", "eleven"), new("douze", "twelve"), new("treize", "thirteen"), new("quatorze", "fourteen"),
        new("quinze", "fifteen"), new("seize", "sixteen"), new("dix-sept", "seventeen"), new("dix-huit", "eighteen"), new("dix-neuf", "nineteen"),
    ];

    private static readonly LocalizedText[] Tens =
    [
        new("vingt", "twenty"), new("trente", "thirty"), new("quarante", "forty"), new("cinquante", "fifty"), new("soixante", "sixty"), new("soixante", "seventy"), new("quatre-vingt", "eighty"), new("quatre-vingt", "ninety"),
    ];

    /// <param name="number">From 0 to 99.</param>
    public static string Of(int number, Language l)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(number);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(number, 99);
        if (number < Units.Length)
            return Units[number][l];
        var (ten, unit) = (number / 10, number % 10);
        // French counts 70 and 90 from the ten below: "soixante-douze", "quatre-vingt-douze".
        bool french = l == Language.French;
        if (french && ten is (7 or 9))
            unit += 10;
        var word = Tens[ten - 2][l];
        if (unit == 0)
            return number == 80 ? l.Pick("quatre-vingts", word) : word;
        return french && ten < 8 && unit is (1 or 11) ? $"{word} et {Units[unit][l]}" : $"{word}-{Units[unit][l]}";
    }

    /// <summary>The numbers of <paramref name="text"/> up to 99 that stand by themselves, in words; what is part of a code, a sum with decimals, a time or a dice roll stays.</summary>
    public static string SpellOut(string text, Language l) => Alone().Replace(text, m => Of(int.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture), l));

    [GeneratedRegex(@"(?<![\w.,:/+\-−])[0-9]{1,2}(?![\w:/%+−]|[.,][0-9]|-[0-9])")]
    private static partial Regex Alone();
}
