using System.Globalization;
using System.Text;

namespace Rpg.Localization;

public static class TextKeys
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
}
