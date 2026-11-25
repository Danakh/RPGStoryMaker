using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// Replacements offered when a level is gained (<see cref="CharacterSheet.LevelUpReplacementReady"/>, set by <see cref="Advancement"/>):
/// one prepared spell for a spell of a level the class can cast (Bard, Sorcerer, Warlock), one cantrip for another of the class list
/// (Bard, Cleric, Druid, Sorcerer, Warlock), one Metamagic option for another (Sorcerer). The replacement takes the place of the old one
/// in its choice (<see cref="CharacterSheet.ReplacedSpells"/> lifts the spell level of the choice for a swapped-in spell).
/// </summary>
internal sealed class Srd521LevelUpReplacement(Srd521PlayerCharacter character) : ICharacterChoices
{
    private const string Keep = "keep", Spell = "spell", Cantrip = "cantrip", Metamagic = "metamagic";

    private static LocalizedText T(string fr, string en) => new(fr, en);

    private static readonly LocalizedText Section = T("Montée de niveau", "Level up");

    public LocalizedText Title => LocalizedText.Create(l => l.Pick($"Niveau {character.Sheet.Level} : remplacement possible", $"Level {character.Sheet.Level}: a replacement is possible"));

    /// <summary>Whether the character has something to replace (else the flag is simply ignored).</summary>
    internal static bool HasAnything(Srd521PlayerCharacter character) => new Srd521LevelUpReplacement(character).Kinds().Count > 0;

    private CharacterStats Stats() => CharacterEvaluator.Evaluate(character.Sheet, character.Catalog).Stats!;

    private LocalizedText SpellName(string id) => character.Catalog.Spells.TryGetValue(id, out var spell) ? spell.Name : LocalizedText.Invariant(id);

    private IEnumerable<SpellChoiceGrant> ClassSpellGrants(bool cantrips)
    {
        var sheet = character.Sheet;
        string prefix = $"class.{sheet.ClassId}.";
        return character.Catalog.Classes[sheet.ClassId].Features.Where(f => f.Level <= sheet.Level).SelectMany(f => f.Feature.Grants).OfType<SpellChoiceGrant>()
            .Where(g => g.ChoiceId.StartsWith(prefix, StringComparison.Ordinal) && sheet.Choices.ContainsKey(g.ChoiceId)
                && !g.Spellbook && g.FromChoice is null && !g.FromSpellbook && !g.FreeCast && g.School is null && !g.Ritual && g.Ability is null
                && g.List != "any" && !g.List.Contains('|') && !g.IncludeCantrips
                && (cantrips ? g.Level == 0 && !g.UpToLevel : g.Level >= 1));
    }

    private IEnumerable<OptionChoiceGrant> MetamagicGrants()
    {
        var sheet = character.Sheet;
        return character.Catalog.Classes[sheet.ClassId].Features.Where(f => f.Level <= sheet.Level).SelectMany(f => f.Feature.Grants).OfType<OptionChoiceGrant>()
            .Where(g => g.ChoiceId.StartsWith($"class.{sheet.ClassId}.metamagic", StringComparison.Ordinal) && sheet.Choices.ContainsKey(g.ChoiceId));
    }

    private List<string> Kinds()
    {
        var allowed = Stats().LevelUpReplacement;
        var kinds = new List<string>();
        if (allowed is null)
            return kinds;
        if (allowed.Spells && ClassSpellGrants(false).Any(g => Candidates(g.List, false).Count > 0))
            kinds.Add(Spell);
        if (allowed.Cantrips && ClassSpellGrants(true).Any(g => Candidates(g.List, true).Count > 0))
            kinds.Add(Cantrip);
        if (allowed.Metamagic && MetamagicGrants().Any())
            kinds.Add(Metamagic);
        return kinds;
    }

    private static int MaxSlotLevel(CharacterStats stats)
    {
        int max = 0;
        for (int i = 0; i < stats.SpellSlots.Count; i++)
            if (stats.SpellSlots[i].Maximum > 0)
                max = i + 1;
        return max;
    }

    private List<SpellDefinition> Candidates(string list, bool cantrips)
    {
        var stats = Stats();
        int max = MaxSlotLevel(stats);
        return character.Catalog.Spells.Values
            .Where(s => s.Lists.Contains(list) && (cantrips ? s.Level == 0 : s.Level >= 1 && s.Level <= max) && !stats.Spells.Any(k => k.Spell == s))
            .OrderBy(s => s.Level).ThenBy(s => s.Name.English, StringComparer.Ordinal).ToList();
    }

    private IEnumerable<(string Id, LocalizedText Name, LocalizedText? Text)> Current(string kind)
    {
        if (kind == Metamagic)
            return MetamagicGrants().SelectMany(g => character.Sheet.Choices[g.ChoiceId].Select(id =>
                (id, g.Options.First(o => o.Id == id).Name, g.Options.First(o => o.Id == id).Description)));
        bool cantrips = kind == Cantrip;
        return ClassSpellGrants(cantrips).Where(g => Candidates(g.List, cantrips).Count > 0).SelectMany(g => character.Sheet.Choices[g.ChoiceId])
            .Select(id => (id, SpellName(id), character.Catalog.Spells.TryGetValue(id, out var s) ? SpellText.Summary(s) : null));
    }

    private IEnumerable<CreationOption> Replacements(string kind, string old)
    {
        if (kind == Metamagic)
        {
            var grant = MetamagicGrants().First(g => character.Sheet.Choices[g.ChoiceId].Contains(old));
            var known = MetamagicGrants().SelectMany(g => character.Sheet.Choices[g.ChoiceId]).ToHashSet();
            return grant.Options.Where(o => !known.Contains(o.Id)).Select(o => new CreationOption(o.Id, o.Name, o.Description));
        }
        var spellGrant = ClassSpellGrants(kind == Cantrip).First(g => character.Sheet.Choices[g.ChoiceId].Contains(old));
        return Candidates(spellGrant.List, kind == Cantrip).Select(s => new CreationOption(s.Id, s.Name, SpellText.Summary(s)));
    }

    private static LocalizedText KindName(string kind) => kind switch
    {
        Spell => T("Remplacer un sort préparé", "Replace a prepared spell"),
        Cantrip => T("Remplacer un sort mineur", "Replace a cantrip"),
        _ => T("Remplacer une option de Métamagie", "Replace a Metamagic option"),
    };

    public CreationStep Next(IReadOnlyList<IReadOnlyList<string>> answers)
    {
        var preview = character.View();
        var first = new CreationQuestion(Section, T("Que remplacer en gagnant ce niveau ?", "What to replace on gaining this level?"), CreationInputKind.Choice)
        {
            Options = [new(Keep, T("Ne rien changer", "Keep everything")), .. Kinds().Select(k => new CreationOption(k, KindName(k)))],
        };
        if (answers.Count == 0)
            return new CreationStep(0, first, null, preview);
        if (answers[0] is not [var kind] || !first.Options.Any(o => o.Id == kind))
            return new CreationStep(0, first, T("Choisissez une option ou « Ne rien changer ».", "Choose an option or \"Keep everything\"."), preview);
        if (kind == Keep)
            return new CreationStep(1, null, null, preview);

        var second = new CreationQuestion(Section, T("Élément à remplacer", "What to replace"), CreationInputKind.Choice)
        {
            Options = Current(kind).Select(c => new CreationOption(c.Id, c.Name, c.Text)).ToList(),
        };
        if (answers.Count == 1)
            return new CreationStep(1, second, null, preview);
        if (answers[1] is not [var old] || !second.Options.Any(o => o.Id == old))
            return new CreationStep(1, second, T("Choisissez l’élément à remplacer.", "Choose what to replace."), preview);

        var third = new CreationQuestion(Section, T("Remplacé par", "Replaced by"), CreationInputKind.Choice) { Options = Replacements(kind, old).ToList() };
        if (answers.Count == 2)
            return new CreationStep(2, third, null, preview);
        if (answers[2] is not [var replacement] || !third.Options.Any(o => o.Id == replacement))
            return new CreationStep(2, third, T("Choisissez le remplaçant.", "Choose the replacement."), preview);
        return new CreationStep(3, null, null, preview);
    }

    public LocalizedText Apply(IReadOnlyList<IReadOnlyList<string>> answers)
    {
        var step = Next(answers);
        if (step.Question is not null || step.Error is not null)
            throw new LocalizedException(step.Error ?? T("Des choix restent à faire.", "Choices remain to be made."));
        var sheet = character.Sheet with { LevelUpReplacementReady = false };
        string kind = answers[0][0];
        if (kind == Keep)
        {
            character.Update(sheet);
            return T("Montée de niveau : rien n’est remplacé.", "Level up: nothing is replaced.");
        }
        string old = answers[1][0], replacement = answers[2][0];
        string choiceId = kind == Metamagic
            ? MetamagicGrants().First(g => sheet.Choices[g.ChoiceId].Contains(old)).ChoiceId
            : ClassSpellGrants(kind == Cantrip).First(g => sheet.Choices[g.ChoiceId].Contains(old)).ChoiceId;
        sheet = sheet.WithChoice(choiceId, sheet.Choices[choiceId].Select(s => s == old ? replacement : s).ToList());
        if (kind != Metamagic)
            sheet = sheet with { ReplacedSpells = sheet.ReplacedSpells.Where(s => s != old).Append(replacement).ToList() };
        var errors = CharacterEvaluator.Evaluate(sheet, character.Catalog).Errors;
        if (errors.Count > 0)
            throw new LocalizedException(LocalizedText.Create(l => string.Join(" ", errors.Select(e => e[l]))));
        character.Update(sheet);
        LocalizedText Name(string id) => kind == Metamagic
            ? MetamagicGrants().SelectMany(g => g.Options).First(o => o.Id == id).Name
            : SpellName(id);
        return LocalizedText.Create(l => l.Pick($"Montée de niveau : {Name(replacement)[l]} remplace {Name(old)[l]}.", $"Level up: {Name(replacement)[l]} replaces {Name(old)[l]}."));
    }
}
