using Rpg.Localization;

namespace Rpg.Game.Rules;

/// <summary>
/// Finds the glossary terms a text names, so the player can open their article from a line of a fight, a roll or their sheet
/// (<see cref="IGameRules.CompendiumLinks"/>). A system builds it once, from the names of its glossary in both languages.
/// </summary>
/// <remarks>
/// The rules for matching, so that a link is never a surprise: the term is written as the system writes it, **capital
/// included** (the engine capitalizes its terms, ordinary prose does not: "il allume une torche" gets no link, "Torche"
/// does), it stands on whole words, it is at least four letters long, and the longest term wins at a given place. Terms
/// that are ordinary words are for the system to leave out.
/// </remarks>
public sealed class CompendiumIndex
{
    private const int ShortestTerm = 4;

    /// <summary>A term of the compendium, as written in one language.</summary>
    private sealed record Term(string Name, CompendiumLink Link);

    /// <summary>Terms by their first word, the longest first, per language.</summary>
    private readonly Dictionary<Language, Dictionary<string, List<Term>>> _byFirstWord = new()
    {
        [Language.French] = new(StringComparer.Ordinal),
        [Language.English] = new(StringComparer.Ordinal),
    };

    public CompendiumIndex(IEnumerable<CompendiumLink> terms)
    {
        foreach (var link in terms)
            foreach (var (language, index) in _byFirstWord)
            {
                var text = link.Name[language];
                if (text.Length < ShortestTerm)
                    continue;
                var first = FirstWord(text);
                if (first.Length == 0)
                    continue;
                if (!index.TryGetValue(first, out var sameWord))
                    index[first] = sameWord = [];
                sameWord.Add(new Term(text, link));
            }

        foreach (var index in _byFirstWord.Values)
            foreach (var sameWord in index.Values)
                sameWord.Sort((a, b) => b.Name.Length.CompareTo(a.Name.Length));
    }

    /// <summary>The terms <paramref name="text"/> names, each one once, in the order they appear in the French text.</summary>
    public IReadOnlyList<CompendiumLink> LinksIn(LocalizedText text)
    {
        var found = new List<CompendiumLink>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var language in new[] { Language.French, Language.English })
            foreach (var link in LinksIn(text[language], language))
                if (seen.Add(link.Reference))
                    found.Add(link);
        return found;
    }

    private IEnumerable<CompendiumLink> LinksIn(string text, Language language)
    {
        var index = _byFirstWord[language];
        for (int at = 0; at < text.Length; at++)
        {
            if (!StartsWord(text, at) || !char.IsUpper(text[at]))
                continue;
            if (!index.TryGetValue(FirstWord(text[at..]), out var terms))
                continue;
            foreach (var term in terms)
            {
                if (at + term.Name.Length > text.Length || string.CompareOrdinal(text, at, term.Name, 0, term.Name.Length) != 0)
                    continue;
                if (!EndsWord(text, at + term.Name.Length))
                    continue;
                yield return term.Link;
                // The longest term of this place wins; go on after it.
                at += term.Name.Length - 1;
                break;
            }
        }
    }

    /// <summary>The first word of a term or of the rest of a text ("Arme ardente" → "Arme").</summary>
    private static string FirstWord(string text)
    {
        int end = 0;
        while (end < text.Length && IsWord(text[end]))
            end++;
        return text[..end];
    }

    private static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '’' || c == '\'';

    private static bool StartsWord(string text, int at) => at == 0 || !IsWord(text[at - 1]);

    private static bool EndsWord(string text, int at) => at >= text.Length || !IsWord(text[at]);
}
