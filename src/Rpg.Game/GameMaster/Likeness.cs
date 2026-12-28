using System.Text.Json;
using System.Text.RegularExpressions;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game.GameMaster;

/// <summary>What counts as the same thing said twice by a game master: a reward, a payment, a suggestion, an action.</summary>
internal static class Likeness
{
    /// <summary>
    /// Two reasons for the same reward: at least two significant words in common (compared by their first five letters, so that
    /// "replacé"/"replace", "apaisés"/"apaisant" match), making up two thirds of the shorter reason's words.
    /// </summary>
    public static bool SameReason(string a, string b)
    {
        var first = Stems(a);
        var second = Stems(b);
        int common = first.Intersect(second).Count();
        return common >= 2 && common * 3 >= Math.Min(first.Count, second.Count) * 2;
    }

    /// <summary>
    /// Two suggestions for the same thing: the significant words of one are all among the other's ("examiner la fronde" and
    /// "examiner la fronde de Tobie", given side by side by a small model).
    /// </summary>
    public static bool SameSuggestion(string a, string b)
    {
        if (TextKeys.Normalize(a) == TextKeys.Normalize(b))
            return true;
        var first = Stems(a);
        var second = Stems(b);
        return first.Count > 0 && second.Count > 0 && (first.IsSubsetOf(second) || second.IsSubsetOf(first));
    }

    /// <summary>
    /// Whether <paramref name="intent"/> may come from what the player wrote: one significant word in common, by its first four
    /// letters ("ouvrir"/"j'ouvre"). Lenient on purpose, the GM rewords; true when the intent has no significant word to compare.
    /// </summary>
    public static bool ComesFrom(string intent, string input)
    {
        static HashSet<string> Roots(string text) => Stems(text).Select(w => w.Length > 4 ? w[..4] : w).ToHashSet(StringComparer.Ordinal);
        var wanted = Roots(intent);
        return wanted.Count == 0 || wanted.Overlaps(Roots(input));
    }

    /// <summary>The same payment: the same action type with the same amounts.</summary>
    public static bool SamePayment(GmAction action, GmAction price) => action.Type == price.Type
        && Amounts(action.Arguments) is { Count: > 0 } paid && SameAmounts(paid, Amounts(price.Arguments));

    /// <summary>The same amounts under the same names, whatever their order.</summary>
    public static bool SameAmounts(List<(string, decimal)> paid, List<(string, decimal)> asked) => paid.Count == asked.Count && asked.All(paid.Contains);

    /// <summary>An action's numeric arguments (amounts), by name.</summary>
    public static List<(string, decimal)> Amounts(JsonElement arguments) => arguments.ValueKind != JsonValueKind.Object ? []
        : [.. arguments.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Number).Select(p => (p.Name, p.Value.GetDecimal()))];

    /// <summary>An action's type and arguments but who does it, texts normalized: equal for the same action written twice.</summary>
    public static string KeyOf(GmAction action) =>
        action.Type + ":" + (action.Arguments.ValueKind == JsonValueKind.Object
            ? string.Join("|", action.Arguments.EnumerateObject().Where(p => p.Name != GmAction.ActorParameter).OrderBy(p => p.Name, StringComparer.Ordinal)
                .Select(p => p.Name + "=" + (p.Value.ValueKind == JsonValueKind.String ? TextKeys.Normalize(p.Value.GetString()!) : p.Value.GetRawText())))
            : action.Arguments.GetRawText());

    /// <summary>Below this many words, a narration is too short to tell a copy from a coincidence.</summary>
    private const int CopyMinWords = 20;

    /// <summary>How many words in a row count as the same passage.</summary>
    private const int CopyRun = 6;

    /// <summary>
    /// Whether a narration copies an <paramref name="earlier"/> one: at least two fifths of its runs of six words are there.
    /// Measured on 5,365 narrations of saved bench games (2026-12-28): 0.6% reach it, two thirds of them whole copies; 96% share
    /// less than a twentieth. Reads no word, so it holds in every language.
    /// </summary>
    public static bool Copies(string narration, string earlier)
    {
        var runs = Runs(narration);
        if (runs.Count < CopyMinWords - CopyRun + 1)
            return false;
        var before = Runs(earlier).ToHashSet(StringComparer.Ordinal);
        return runs.Count(before.Contains) * 5 >= runs.Count * 2;

        static List<string> Runs(string text)
        {
            var words = TextKeys.Words(text).ToList();
            return [.. Enumerable.Range(0, Math.Max(0, words.Count - CopyRun + 1)).Select(i => string.Join(' ', words.Skip(i).Take(CopyRun)))];
        }
    }

    /// <summary>
    /// The same deed written twice, by the same member: the same type, and every text both give (the spell, its target, the item)
    /// names the same thing, for the same amounts. For an answer that follows another to the same message of the player.
    /// </summary>
    public static bool SameDeed(GmAction action, GmAction earlier) =>
        action.Type == earlier.Type && action.Arguments.ValueKind == JsonValueKind.Object
        && action.Arguments.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Number)
            .All(p => earlier.GetInt(p.Name) is not { } before || action.GetInt(p.Name) == before)
        && action.Arguments.EnumerateObject()
            .Where(p => p.Value.ValueKind == JsonValueKind.String && p.Name != "type")
            .All(p => earlier.GetText(p.Name) is not { } before || p.Value.GetString() is not { Length: > 0 } now || SameSuggestion(now, before));

    private static readonly HashSet<string> CommonWords = new(StringComparer.Ordinal)
    {
        "les", "des", "une", "aux", "est", "ete", "ont", "qui", "que", "par", "sur", "son", "ses", "the", "and", "was", "has", "for", "its", "out",
        "dans", "avec", "pour", "sans", "vers", "chez", "sous", "sont", "etait", "etre", "avoir", "leur", "leurs", "cette", "personnage",
        "from", "with", "that", "this", "into", "have", "been", "were", "their", "character", "without",
    };

    /// <summary>The significant words of a text, by their first five letters.</summary>
    private static HashSet<string> Stems(string text) =>
        Regex.Split(text, @"[^\p{L}\p{N}]+").Select(TextKeys.Normalize)
            .Where(w => w.Length >= 3 && !CommonWords.Contains(w))
            .Select(w => w.Length > 5 ? w[..5] : w).ToHashSet(StringComparer.Ordinal);
}
