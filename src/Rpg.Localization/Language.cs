using System.Globalization;

namespace Rpg.Localization;

/// <summary>Languages supported by the game. Every user-facing text exists in all of them.</summary>
public enum Language
{
    French,
    English,
}

public static class Languages
{
    public const Language Default = Language.French;

    public static IReadOnlyList<Language> All { get; } = Enum.GetValues<Language>();

    /// <summary>ISO 639-1 code: "fr", "en".</summary>
    public static string Code(this Language language) => language switch
    {
        Language.English => "en",
        _ => "fr",
    };

    public static CultureInfo Culture(this Language language) =>
        CultureInfo.GetCultureInfo(language == Language.English ? "en-US" : "fr-FR");

    /// <summary>Picks the French or English variant. Shorthand for building texts per language.</summary>
    public static string Pick(this Language language, string french, string english) =>
        language == Language.English ? english : french;

    /// <summary>Accepts codes and culture names ("fr", "fr-FR", "en-GB") and names ("français", "english").</summary>
    public static bool TryParse(string? text, out Language language)
    {
        language = Default;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var key = text.Trim().ToLowerInvariant();
        if (key is "fr" or "fra" or "french" or "français" or "francais" || key.StartsWith("fr-", StringComparison.Ordinal))
        {
            language = Language.French;
            return true;
        }
        if (key is "en" or "eng" or "english" or "anglais" || key.StartsWith("en-", StringComparison.Ordinal))
        {
            language = Language.English;
            return true;
        }
        return false;
    }
}
