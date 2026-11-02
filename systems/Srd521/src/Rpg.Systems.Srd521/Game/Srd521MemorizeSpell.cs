using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// Wizard's Memorize Spell, offered as a pending choice after a Short Rest (<see cref="CharacterSheet.MemorizeSpellReady"/>):
/// replace one prepared spell of level 1+ by another spell of the spellbook, or keep them. The replacement takes the place of
/// the old spell in its preparation choice, so it must be one that choice offers (its spell levels).
/// </summary>
internal sealed class Srd521MemorizeSpell(Srd521PlayerCharacter character) : ICharacterChoices
{
    private const string Keep = "keep";

    private static LocalizedText T(string fr, string en) => new(fr, en);

    private static readonly LocalizedText Section = T("Mémorisation de sort", "Memorize Spell");

    public LocalizedText Title => T("Mémorisation de sort (après le Repos court)", "Memorize Spell (after the Short Rest)");

    /// <summary>Preparation choices made from the spellbook: (grant, chosen spells).</summary>
    private List<(SpellChoiceGrant Grant, IReadOnlyList<string> Spells)> Prepared()
    {
        var sheet = character.Sheet;
        return character.Catalog.Classes[sheet.ClassId].Features.Where(f => f.Level <= sheet.Level)
            .SelectMany(f => f.Feature.Grants).OfType<SpellChoiceGrant>()
            .Where(g => (g.FromSpellbook || g.FromChoice is not null) && sheet.Choices.ContainsKey(g.ChoiceId))
            .Select(g => (g, sheet.Choices[g.ChoiceId]))
            .ToList();
    }

    private CharacterStats Stats() => CharacterEvaluator.Evaluate(character.Sheet, character.Catalog).Stats!;

    private LocalizedText Name(string spellId) => character.Catalog.Spells.TryGetValue(spellId, out var spell) ? spell.Name : LocalizedText.Invariant(spellId);

    /// <summary>Spells of the spellbook the choice holding <paramref name="old"/> could hold instead, not prepared yet.</summary>
    private List<SpellDefinition> Replacements(string old)
    {
        var (grant, _) = Prepared().First(p => p.Spells.Contains(old));
        var stats = Stats();
        // Prepared from one spellbook choice (Wizard level 1): among the spells of that choice only.
        var allowed = grant.FromChoice is { } from ? character.Sheet.Choices.GetValueOrDefault(from) ?? [] : null;
        return stats.Spellbook.Where(s => grant.Offers(s) && !stats.Spells.Any(k => k.Spell == s) && (allowed is null || allowed.Contains(s.Id))).Distinct()
            .OrderBy(s => s.Level).ThenBy(s => s.Name.English, StringComparer.Ordinal).ToList();
    }

    public CreationStep Next(IReadOnlyList<IReadOnlyList<string>> answers)
    {
        var preview = character.View();
        var prepared = Prepared().SelectMany(p => p.Spells).Distinct().ToList();
        var first = new CreationQuestion(Section, T("Sort préparé à remplacer par un autre sort du grimoire", "Prepared spell to replace by another spell of the spellbook"), CreationInputKind.Choice)
        {
            Options = [new(Keep, T("Ne rien changer", "Keep my prepared spells")),
                .. prepared.Where(id => Replacements(id).Count > 0).Select(id => new CreationOption(id, Name(id), SpellDescription(id)))],
        };
        if (answers.Count == 0)
            return new CreationStep(0, first, null, preview);
        if (answers[0] is not [var old] || !first.Options.Any(o => o.Id == old))
            return new CreationStep(0, first, T("Choisissez un sort préparé ou « Ne rien changer ».", "Choose a prepared spell or \"Keep my prepared spells\"."), preview);
        if (old == Keep)
            return new CreationStep(1, null, null, preview);

        var second = new CreationQuestion(Section, LocalizedText.Create(l => l.Pick($"Sort du grimoire à préparer à la place de {Name(old)[l]}", $"Spellbook spell to prepare instead of {Name(old)[l]}")), CreationInputKind.Choice)
        {
            Options = Replacements(old).Select(s => new CreationOption(s.Id, s.Name, SpellText.Summary(s))).ToList(),
        };
        if (answers.Count == 1)
            return new CreationStep(1, second, null, preview);
        if (answers[1] is not [var replacement] || !second.Options.Any(o => o.Id == replacement))
            return new CreationStep(1, second, T("Choisissez un sort du grimoire.", "Choose a spell of the spellbook."), preview);
        return new CreationStep(2, null, null, preview);
    }

    private LocalizedText? SpellDescription(string id) => character.Catalog.Spells.TryGetValue(id, out var spell) ? SpellText.Summary(spell) : null;

    public LocalizedText Apply(IReadOnlyList<IReadOnlyList<string>> answers)
    {
        var step = Next(answers);
        if (step.Question is not null || step.Error is not null)
            throw new LocalizedException(step.Error ?? T("Des choix restent à faire.", "Choices remain to be made."));
        var sheet = character.Sheet with { MemorizeSpellReady = false };
        if (answers[0][0] == Keep)
        {
            character.Update(sheet);
            return T("Mémorisation de sort : sorts préparés inchangés.", "Memorize Spell: prepared spells unchanged.");
        }
        string old = answers[0][0], replacement = answers[1][0];
        var (grant, spells) = Prepared().First(p => p.Spells.Contains(old));
        sheet = sheet.WithChoice(grant.ChoiceId, spells.Select(s => s == old ? replacement : s).ToList());
        var errors = CharacterEvaluator.Evaluate(sheet, character.Catalog).Errors;
        if (errors.Count > 0)
            throw new LocalizedException(LocalizedText.Create(l => string.Join(" ", errors.Select(e => e[l]))));
        character.Update(sheet);
        return LocalizedText.Create(l => l.Pick($"Mémorisation de sort : {Name(replacement)[l]} est préparé à la place de {Name(old)[l]}.",
            $"Memorize Spell: {Name(replacement)[l]} is prepared instead of {Name(old)[l]}."));
    }
}
