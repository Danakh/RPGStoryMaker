using Rpg.Localization;

namespace Rpg.Game.Rules;

// The system's reference content as the player browses it (the web glossary): classes, spells, creatures… Each system
// chooses its categories and what an article shows; the generic layers only list and render them.

/// <summary>A kind of reference content (<see cref="IGameRules.Glossary"/>), its entries in the order the system shows them.</summary>
/// <param name="Id">Stable id, used in links ("spells").</param>
public sealed record GlossaryCategory(string Id, LocalizedText Name, IReadOnlyList<GlossaryEntry> Entries);

/// <summary>One entry of a category, as listed (the article itself comes from <see cref="IGameRules.GlossaryArticle"/>).</summary>
/// <param name="Summary">One short line under the name ("Level 3 Evocation", "Medium Humanoid, CR 1/4").</param>
/// <param name="Group">The heading it is listed under and filtered by (a spell's level, a creature's strength); null when the category has none.</param>
/// <param name="Tags">Further filters (the classes whose list holds a spell).</param>
public sealed record GlossaryEntry(string Id, LocalizedText Name, LocalizedText Summary, LocalizedText? Group = null, IReadOnlyList<LocalizedText>? Tags = null);

/// <summary>The full article of a glossary entry.</summary>
/// <param name="Subtitle">What it is, in a few words.</param>
/// <param name="Facts">Key figures shown as tiles (armor class, casting time…).</param>
/// <param name="Description">Its text; null when it has none.</param>
/// <param name="Sections">Titled lists of named paragraphs (a class's features by level, a creature's actions).</param>
public sealed record GlossaryArticle(LocalizedText Name, LocalizedText Subtitle, IReadOnlyList<SheetEntry> Facts, LocalizedText? Description, IReadOnlyList<GlossarySection> Sections);

public sealed record GlossarySection(LocalizedText Title, IReadOnlyList<GlossaryItem> Items);

/// <summary>A named paragraph of an article; <paramref name="Name"/> may be empty for plain text.</summary>
public sealed record GlossaryItem(LocalizedText Name, LocalizedText Text);

/// <summary>
/// A glossary term a text names (<see cref="IGameRules.CompendiumLinks"/>): the article to open and the term as it is
/// written in each language, so an interface finds it in the text it renders. Written "compendium:&lt;category&gt;/&lt;id&gt;".
/// </summary>
public sealed record CompendiumLink(string Category, string Id, LocalizedText Name)
{
    public string Reference => $"compendium:{Category}/{Id}";
}
