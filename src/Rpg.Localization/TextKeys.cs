using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Rpg.Localization;

public static partial class TextKeys
{
    /// <summary>
    /// Comparison key for user input in any language: lowercase, without accents, spaces, hyphens or apostrophes
    /// ("Discrétion" and "discretion", "Sleight of Hand" and "sleightofhand" give the same key).
    /// </summary>
    public static string Normalize(string text)
    {
        var sb = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue;
            if (char.IsLetterOrDigit(c))
                sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    /// <summary>Whether two texts have the same key (<see cref="Normalize"/>); a missing text is like no other.</summary>
    public static bool Same(string? a, string? b) => a is not null && b is not null && Normalize(a) == Normalize(b);

    /// <summary>Whether <paramref name="text"/> is <paramref name="name"/> in either language.</summary>
    public static bool Same(string? text, LocalizedText name) => Same(text, name.French) || Same(text, name.English);

    /// <summary>
    /// The normalized words of a text, in order; punctuation and apostrophes separate them ("l'épée" gives "l", "epee"). Cut
    /// first, normalize after: <see cref="Normalize"/> removes the spaces, so splitting its result finds a single word.
    /// </summary>
    public static IEnumerable<string> Words(string text) =>
        WordSeparators().Split(text.Normalize(NormalizationForm.FormC)).Select(Normalize).Where(w => w.Length > 0);

    [GeneratedRegex(@"[^\p{L}\p{N}]+")]
    private static partial Regex WordSeparators();
}
