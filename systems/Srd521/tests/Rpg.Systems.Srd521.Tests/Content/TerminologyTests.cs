using System.Text.RegularExpressions;
using Rpg.Localization;
using Rpg.Systems.Srd521.Content;

namespace Rpg.Systems.Srd521.Tests.Content;

/// <summary>
/// Every name of the catalog is the official term of its document: the English name is found in the text of the English
/// SRD, the French name in the official French translation (docs/*.txt, extracted from the PDFs with
/// <c>pdftotext -raw -enc UTF-8</c>). Hundreds of monsters, spells and items are typed by hand: a misspelled or invented
/// term fails here.
/// </summary>
public class TerminologyTests
{
    /// <summary>Names the game made up on purpose (no SRD term exists), by language.</summary>
    private static readonly HashSet<string> GameTerms =
    [
        // One berry of the Goodberry spell ("Baies nourricières").
        "Baie nourricière",
    ];

    private static readonly Lazy<(string English, string French)> Texts = new(() =>
    {
        var docs = Path.Combine(RepositoryRoot(), "systems", "Srd521", "docs");
        return (Normalize(File.ReadAllText(Path.Combine(docs, "SRD_CC_v5.2.1.txt"))), Normalize(File.ReadAllText(Path.Combine(docs, "FR_SRD_CC_v5.2.1.txt"))));
    });

    public static IEnumerable<object[]> Names()
    {
        var catalog = ContentLoader.LoadSrd();
        IEnumerable<(string Kind, string Id, LocalizedText Name)> all =
        [
            .. catalog.Species.Values.Select(s => ("species", s.Id, s.Name)),
            .. catalog.Species.Values.SelectMany(s => s.Traits.Select(t => ("trait", $"{s.Id}/{t.Id}", t.Name))),
            .. catalog.Backgrounds.Values.Select(b => ("background", b.Id, b.Name)),
            .. catalog.Classes.Values.Select(c => ("class", c.Id, c.Name)),
            .. catalog.Feats.Values.Select(f => ("feat", f.Id, f.Name)),
            .. catalog.Spells.Values.Select(s => ("spell", s.Id, s.Name)),
            .. catalog.Monsters.Values.Where(m => !m.Summoned).Select(m => ("monster", m.Id, m.Name)),
            .. catalog.Rules.Values.Select(r => ("rule", r.Id, r.Name)),
            // Spell scrolls and +1 / +2 / +3 weapons and armor are generated: the base item and the magic item are checked.
            .. catalog.Items.Values.Where(i => !i.Id.StartsWith("spell-scroll-", StringComparison.Ordinal) && !Rpg.Systems.Srd521.Characters.MagicItems.IsGenerated(i)).Select(i => ("item", i.Id, i.Name)),
        ];
        return all.Select(n => new object[] { n.Kind, n.Id, n.Name.English, n.Name.French });
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void TheName_IsTheTermOfItsDocument(string kind, string id, string english, string french)
    {
        var (englishText, frenchText) = Texts.Value;
        var missing = new List<string>();
        if (!Found(english, englishText) && !GameTerms.Contains(english))
            missing.Add($"en \"{english}\"");
        if (!Found(french, frenchText) && !GameTerms.Contains(french))
            missing.Add($"fr \"{french}\"");
        Assert.True(missing.Count == 0, $"{kind} {id}: not in its document: {string.Join(", ", missing)}");
    }

    /// <summary>
    /// A name with a count of pieces ("Arrows (20)") is looked up without it; a name with a variant ("Musical Instrument
    /// (Lute)", "Magic Initiate (Druid)") is found when both parts are.
    /// </summary>
    private static bool Found(string name, string text)
    {
        var key = Regex.Replace(Simplify(Regex.Replace(name, @"\s*\(\d+\)$", "")), @"\s+", " ");
        if (text.Contains(key, StringComparison.Ordinal))
            return true;
        return Regex.Match(key, @"^(.+) \((.+)\)$") is { Success: true } variant
            && text.Contains(variant.Groups[1].Value, StringComparison.Ordinal) && text.Contains(variant.Groups[2].Value, StringComparison.Ordinal);
    }

    private static string Simplify(string text) =>
        text.Replace('’', '\'').Replace(' ', ' ').Replace(' ', ' ').Replace('–', '-').ToLowerInvariant();

    /// <summary>
    /// Lower case, one kind of apostrophe and of space, words cut at the end of a line joined again (the hyphen is kept when
    /// it belongs to the word: both forms are kept, separated, so that either matches).
    /// </summary>
    private static string Normalize(string text)
    {
        text = Simplify(text);
        var joined = Regex.Replace(text, @"-\r?\n", "");
        var hyphenated = Regex.Replace(text, @"-\r?\n", "-");
        return Regex.Replace(joined, @"\s+", " ") + " \u0001 " + Regex.Replace(hyphenated, @"\s+", " ");
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Rpg.slnx")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
