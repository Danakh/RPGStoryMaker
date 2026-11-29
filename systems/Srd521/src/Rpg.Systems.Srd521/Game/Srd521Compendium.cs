using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// The glossary terms a text names, so the player can open their article from a line of a fight, a roll or their sheet
/// (<see cref="IGameRules.CompendiumLinks"/>). Built once from the catalog's names in both languages.
/// </summary>
/// <remarks>
/// The game's rules for matching, so that a link is never a surprise: the term is written as the SRD writes it, **capital
/// included** (the engine and the official texts capitalize their terms, ordinary prose does not: "il allume une torche"
/// gets no link, "Torche" does), it stands on whole words, it is at least four letters long, and the longest term wins at a
/// given place. The rules terms the SRD leaves untagged are left out: they are ordinary words ("Dégâts", "Vitesse",
/// "Objet"); the tagged ones (actions, areas of effect, attitudes, conditions, hazards) are exactly what the engine's lines
/// name.
/// </remarks>
public sealed class Srd521Compendium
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

    public Srd521Compendium(RulesCatalog catalog)
    {
        void Add(string category, string id, LocalizedText name)
        {
            foreach (var language in new[] { Language.French, Language.English })
            {
                var text = name[language];
                if (text.Length < ShortestTerm)
                    continue;
                var first = FirstWord(text);
                if (first.Length == 0)
                    continue;
                var index = _byFirstWord[language];
                if (!index.TryGetValue(first, out var terms))
                    index[first] = terms = [];
                terms.Add(new Term(text, new CompendiumLink(category, id, name)));
            }
        }

        foreach (var rule in catalog.Rules.Values.Where(r => r.Tag is not null))
            Add(Srd521Glossary.Rules, rule.Id, rule.Name);
        foreach (var spell in catalog.Spells.Values)
            Add(Srd521Glossary.Spells, spell.Id, spell.Name);
        foreach (var monster in catalog.Monsters.Values.Where(m => !m.Summoned))
            Add(Srd521Glossary.Monsters, monster.Id, monster.Name);
        foreach (var item in catalog.Items.Values.Where(i => i.Use is not ScrollItemUse))
            Add(Srd521Glossary.Items, item.Id, item.Name);
        foreach (var feat in catalog.Feats.Values)
            Add(Srd521Glossary.Feats, feat.Id, feat.Name);
        foreach (var species in catalog.Species.Values)
            Add(Srd521Glossary.Species, species.Id, species.Name);
        foreach (var background in catalog.Backgrounds.Values)
            Add(Srd521Glossary.Backgrounds, background.Id, background.Name);
        foreach (var klass in catalog.Classes.Values)
            Add(Srd521Glossary.Classes, klass.Id, klass.Name);

        foreach (var index in _byFirstWord.Values)
            foreach (var terms in index.Values)
                terms.Sort((a, b) => b.Name.Length.CompareTo(a.Name.Length));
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
