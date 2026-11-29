using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// The rest of what the player browses: the SRD's "Rules Glossary" (<c>Data/rules.json</c>), the feats, the species and the
/// backgrounds. Written from the definitions only, like the other categories.
/// </summary>
public sealed partial class Srd521Glossary
{
    public const string Rules = "rules";
    public const string Feats = "feats";
    public const string Species = "species";
    public const string Backgrounds = "backgrounds";

    // --- Rules Glossary ---

    private static LocalizedText TagName(RuleTag tag) => tag switch
    {
        RuleTag.Action => L("Actions", "Actions"),
        RuleTag.AreaOfEffect => L("Zones d’effet", "Areas of Effect"),
        RuleTag.Attitude => L("Attitudes", "Attitudes"),
        RuleTag.Condition => L("États", "Conditions"),
        RuleTag.Hazard => L("Dangers", "Hazards"),
        _ => L("Termes", "Terms"),
    };

    private static GlossaryEntry RuleEntry(RuleDefinition rule) => new(rule.Id, rule.Name,
        // The first sentence of the definition, as a line under the term.
        LocalizedText.Create(l => Sentence(rule.Description[l])),
        rule.Tag is { } tag ? TagName(tag) : L("Termes", "Terms"));

    /// <summary>The first sentence of a text, trimmed to a line (the entry's summary in the list).</summary>
    private static string Sentence(string text)
    {
        var cut = text.IndexOf(". ", StringComparison.Ordinal);
        var first = cut > 0 ? text[..(cut + 1)] : text;
        return first.Length <= 160 ? first : first[..157].TrimEnd() + "…";
    }

    private static GlossaryArticle RuleArticle(RuleDefinition rule) => new(
        rule.Name,
        rule.Tag is { } tag ? LocalizedText.Create(l => l.Pick($"Règle du SRD ({TagName(tag)[l]})", $"SRD rule ({TagName(tag)[l]})"))
            : L("Règle du SRD", "SRD rule"),
        [],
        rule.Description,
        []);

    // --- Feats ---

    private static LocalizedText Category(string category) => category switch
    {
        "origin" => L("Dons d’origine", "Origin Feats"),
        "general" => L("Dons généraux", "General Feats"),
        "fightingStyle" => L("Styles de combat", "Fighting Style Feats"),
        "epicBoon" => L("Faveurs épiques", "Epic Boon Feats"),
        "invocation" => L("Invocations occultes", "Eldritch Invocations"),
        _ => L("Dons", "Feats"),
    };

    private static GlossaryEntry FeatEntry(FeatDefinition feat) => new(feat.Id, feat.Name,
        LocalizedText.Create(l => Sentence(feat.Description[l])), Category(feat.Category));

    private GlossaryArticle FeatArticle(FeatDefinition feat)
    {
        var facts = new List<SheetEntry> { new(L("Catégorie", "Category"), Category(feat.Category)) };
        if (feat.MinimumLevel > 0)
            facts.Add(new(L("Niveau requis", "Level required"), LocalizedText.Invariant(feat.MinimumLevel.ToString())));
        if (feat.PrerequisiteAbilities.Count > 0 && feat.MinimumScore > 0)
            facts.Add(new(L("Caractéristique requise", "Ability required"), LocalizedText.Create(l =>
                string.Join(l.Pick(" ou ", " or "), feat.PrerequisiteAbilities.Select(a => RulesText.Name(a)[l])) + " " + feat.MinimumScore)));
        if (feat.PrerequisiteFeats.Count > 0)
            facts.Add(new(L("Don requis", "Feat required"), LocalizedText.Create(l => string.Join(", ", feat.PrerequisiteFeats.Select(f => FeatName(f)[l])))));
        if (feat.Repeatable)
            facts.Add(new(L("Répétable", "Repeatable"), L("oui", "yes")));
        var sections = new List<GlossarySection>();
        if (feat.Grants.Count > 0)
            sections.Add(new(L("Ce qu’il donne", "What it gives"), [.. feat.Grants.Select(g => new GlossaryItem(LocalizedText.Empty, GrantText(g)))]));
        return new(feat.Name, Category(feat.Category), facts, feat.Description, sections);
    }

    // --- Species and backgrounds ---

    private static GlossaryEntry SpeciesEntry(SpeciesDefinition species) => new(species.Id, species.Name,
        LocalizedText.Create(l => string.Join("/", species.Sizes.Select(s => RulesText.Name(s)[l]))
            + l.Pick($", Vitesse {RulesText.Distance(species.Speed, l)}", $", Speed {RulesText.Distance(species.Speed, l)}")));

    private static GlossaryArticle SpeciesArticle(SpeciesDefinition species) => new(
        species.Name,
        L("Espèce", "Species"),
        [
            new(L("Taille", "Size"), LocalizedText.Create(l => string.Join("/", species.Sizes.Select(s => RulesText.Name(s)[l])))),
            new(L("Vitesse", "Speed"), LocalizedText.Create(l => RulesText.Distance(species.Speed, l))),
        ],
        species.Description,
        [new(L("Traits", "Traits"), [.. species.Traits.Select(t => new GlossaryItem(t.Name, t.Description))])]);

    private GlossaryEntry BackgroundEntry(BackgroundDefinition background) => new(background.Id, background.Name,
        LocalizedText.Create(l => string.Join(", ", background.Abilities.Select(a => RulesText.Name(a)[l]))
            + l.Pick(" — don ", " — feat ") + FeatName(background.FeatId)[l]));

    private LocalizedText FeatName(string id) => catalog.Feats.TryGetValue(id, out var feat) ? feat.Name : LocalizedText.Invariant(id);

    private GlossaryArticle BackgroundArticle(BackgroundDefinition background) => new(
        background.Name,
        L("Historique", "Background"),
        [
            new(L("Caractéristiques", "Ability Scores"), LocalizedText.Create(l => string.Join(", ", background.Abilities.Select(a => RulesText.Name(a)[l])))),
            new(L("Don", "Feat"), FeatName(background.FeatId)),
        ],
        background.Description,
        [new(L("Ce qu’il donne", "What it gives"), [.. background.Grants.Select(g => new GlossaryItem(LocalizedText.Empty, GrantText(g)))])]);
}
