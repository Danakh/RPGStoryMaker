using Rpg.Rules.Abilities;
using Rpg.Rules.Checks;
using Rpg.Rules.Definitions;
using Rpg.Rules.Text;

namespace Rpg.Rules.Characters;

public enum PendingChoiceKind
{
    Size,
    AbilityIncreases,
    Skills,
    Expertise,
    Feat,
    Option,
    Languages,
    WeaponMastery,
}

public sealed record ChoiceOptionView(string Id, string Name, string? Description = null);

/// <summary>A decision the player still has to make. The selection is stored in <see cref="CharacterSheet.Choices"/> under <see cref="ChoiceId"/>.</summary>
public sealed record PendingChoice(
    string ChoiceId,
    PendingChoiceKind Kind,
    string Prompt,
    int Count,
    IReadOnlyList<ChoiceOptionView> Options,
    string Source);

public sealed class CharacterEvaluation
{
    /// <summary>Null only when the sheet references unknown species / background / class.</summary>
    public CharacterStats? Stats { get; init; }
    public required IReadOnlyList<PendingChoice> PendingChoices { get; init; }
    public required IReadOnlyList<string> Errors { get; init; }

    public bool IsComplete => Stats is not null && PendingChoices.Count == 0 && Errors.Count == 0;
}

/// <summary>
/// Interprets a <see cref="CharacterSheet"/> against the <see cref="RulesCatalog"/>: walks every grant from the species,
/// background, class and feats, applies the player's stored choices, reports missing choices and invalid selections,
/// and computes the derived statistics.
/// </summary>
public static class CharacterEvaluator
{
    public const string SizeChoiceId = "species.size";
    public const string AbilityIncreasesChoiceId = "background.abilityIncreases";

    /// <summary>Granted to every character at creation: Common plus two standard languages.</summary>
    public static IReadOnlyList<Grant> CreationGrants { get; } =
    [
        new LanguagesGrant(["common"]),
        new LanguageChoiceGrant("creation.languages", "Choisissez deux langues standard", 2, StandardOnly: true),
    ];

    public static CharacterEvaluation Evaluate(CharacterSheet sheet, RulesCatalog catalog)
    {
        var errors = new List<string>();
        catalog.Species.TryGetValue(sheet.SpeciesId, out var species);
        catalog.Backgrounds.TryGetValue(sheet.BackgroundId, out var background);
        catalog.Classes.TryGetValue(sheet.ClassId, out var @class);
        if (species is null) errors.Add($"Espèce inconnue : « {sheet.SpeciesId} ».");
        if (background is null) errors.Add($"Historique inconnu : « {sheet.BackgroundId} ».");
        if (@class is null) errors.Add($"Classe inconnue : « {sheet.ClassId} ».");
        if (sheet.Level is < 1 or > 20) errors.Add($"Niveau invalide : {sheet.Level}.");
        if (errors.Count > 0)
            return new CharacterEvaluation { PendingChoices = [], Errors = errors };

        var stats = new CharacterStats(sheet, species!, background!, @class!);
        var walker = new GrantWalker(sheet, catalog, stats, errors);

        walker.Process(CreationGrants, "Création");
        foreach (var trait in species!.Traits)
        {
            stats.Features.Add(new FeatureEntry(trait.Name, trait.Description, species.Name));
            walker.Process(trait.Grants, trait.Name);
        }
        walker.Process(background!.Grants, background.Name);
        walker.ProcessFeat(background.FeatId, background.Name);
        walker.Process(@class!.Proficiencies, @class.Name);
        foreach (var feature in @class.Features.Where(f => f.Level <= sheet.Level).Select(f => f.Feature))
        {
            stats.Features.Add(new FeatureEntry(feature.Name, feature.Description, @class.Name));
            walker.Process(feature.Grants, feature.Name);
        }
        walker.Finish();

        var pending = walker.Pending;
        ResolveSize(sheet, species, stats, pending, errors);
        ResolveAbilityScores(sheet, background, stats, pending, errors);
        ComputeDerived(sheet, catalog, stats, walker, errors);

        return new CharacterEvaluation { Stats = stats, PendingChoices = pending, Errors = errors };
    }

    private static void ResolveSize(CharacterSheet sheet, SpeciesDefinition species, CharacterStats stats, List<PendingChoice> pending, List<string> errors)
    {
        if (species.Sizes.Count == 1)
        {
            stats.Size = species.Sizes[0];
            return;
        }
        if (sheet.Size is { } size)
        {
            if (!species.Sizes.Contains(size))
                errors.Add($"Taille {RulesText.Name(size)} impossible pour l'espèce {species.Name}.");
            stats.Size = size;
            return;
        }
        stats.Size = species.Sizes[0];
        pending.Add(new PendingChoice(SizeChoiceId, PendingChoiceKind.Size, "Choisissez votre taille", 1,
            species.Sizes.Select(s => new ChoiceOptionView(s.ToString(), RulesText.Name(s))).ToList(), species.Name));
    }

    private static void ResolveAbilityScores(CharacterSheet sheet, BackgroundDefinition background, CharacterStats stats, List<PendingChoice> pending, List<string> errors)
    {
        var increases = sheet.AbilityIncreases.Where(kv => kv.Value != 0).ToDictionary();
        if (increases.Count == 0)
        {
            pending.Add(new PendingChoice(AbilityIncreasesChoiceId, PendingChoiceKind.AbilityIncreases,
                "Répartissez +2/+1 ou +1/+1/+1 entre les caractéristiques de votre historique", 3,
                background.Abilities.Select(a => new ChoiceOptionView(a.ToString(), RulesText.Name(a))).ToList(), background.Name));
        }
        else
        {
            if (increases.Keys.Any(a => !background.Abilities.Contains(a)))
                errors.Add($"L'historique {background.Name} ne peut augmenter que : {string.Join(", ", background.Abilities.Select(RulesText.Name))}.");
            var pattern = increases.Values.OrderDescending().ToList();
            if (!pattern.SequenceEqual([2, 1]) && !pattern.SequenceEqual([1, 1, 1]))
                errors.Add("Les augmentations de caractéristiques doivent être +2/+1 ou +1/+1/+1.");
        }

        stats.Abilities = sheet.BaseAbilityScores.Add(increases);
        foreach (var ability in AbilityScores.All)
        {
            int score = stats.Abilities[ability];
            if (score is < AbilityScores.Minimum or > AbilityScores.CharacterMaximum)
                errors.Add($"{RulesText.Name(ability)} hors limites : {score} (maximum {AbilityScores.CharacterMaximum}).");
        }
    }

    private static void ComputeDerived(CharacterSheet sheet, RulesCatalog catalog, CharacterStats stats, GrantWalker walker, List<string> errors)
    {
        int conModifier = stats.AbilityModifier(Ability.Constitution);
        int hitDie = stats.Class.HitDie;
        int maxHp = hitDie + conModifier;
        for (int level = 2; level <= sheet.Level; level++)
            maxHp += Math.Max(1, hitDie / 2 + 1 + conModifier);
        stats.MaxHitPoints = Math.Max(1, maxHp + walker.HitPointsPerLevel * sheet.Level);

        decimal weight = 0;
        var armors = new List<ArmorDefinition>();
        var shields = new List<ArmorDefinition>();
        foreach (var entry in sheet.Inventory)
        {
            if (!catalog.Items.TryGetValue(entry.ItemId, out var item))
            {
                errors.Add($"Objet inconnu dans l'inventaire : « {entry.ItemId} ».");
                continue;
            }
            weight += item.Weight * entry.Quantity;
            if (entry.Equipped && item is ArmorDefinition armor)
                (armor.Category == ArmorCategory.Shield ? shields : armors).Add(armor);
        }
        stats.CarriedWeight = weight;
        if (armors.Count > 1) errors.Add("Une seule armure peut être portée à la fois.");
        if (shields.Count > 1) errors.Add("Un seul bouclier peut être porté à la fois.");

        stats.EquippedArmor = armors.FirstOrDefault();
        stats.EquippedShield = shields.FirstOrDefault();
        stats.ArmorClass = ComputeArmorClass(stats, walker.ArmoredArmorClassBonuses);

        stats.Speed = walker.SpeedOverride ?? stats.Species.Speed;
        if (stats.EquippedArmor is { StrengthRequirement: { } required } heavy && stats.Abilities.Strength < required)
        {
            stats.Speed -= 10;
            stats.Warnings.Add($"{heavy.Name} : Force {required} requise, vitesse réduite de {RulesText.Distance(10)}.");
        }
        if (weight > stats.CarryingCapacity)
            stats.Warnings.Add($"Charge transportée ({RulesText.Weight(weight)}) supérieure à la capacité ({RulesText.Weight(stats.CarryingCapacity)}).");
    }

    private static ArmorClassBreakdown ComputeArmorClass(CharacterStats stats, IReadOnlyList<(int Bonus, string Source)> armoredBonuses)
    {
        var parts = new List<D20Modifier>();
        int dex = stats.AbilityModifier(Ability.Dexterity);

        if (stats.EquippedArmor is { } armor)
        {
            parts.Add(new D20Modifier(armor.Name, armor.ArmorClass));
            if (armor.AddDexterity)
                parts.Add(new D20Modifier(RulesText.Abbreviation(Ability.Dexterity), armor.MaxDexterityBonus is { } cap ? Math.Min(dex, cap) : dex));
            if (!stats.ArmorTraining.Contains(armor.Category))
            {
                stats.UntrainedArmor = armor;
                stats.Warnings.Add($"{armor.Name} : armure non maîtrisée (désavantage aux tests de FOR et DEX, pas de sorts).");
            }
            parts.AddRange(armoredBonuses.Select(b => new D20Modifier(b.Source, b.Bonus)));
        }
        else
        {
            parts.Add(new D20Modifier("Sans armure", 10));
            parts.Add(new D20Modifier(RulesText.Abbreviation(Ability.Dexterity), dex));
        }

        if (stats.EquippedShield is { } shield)
        {
            if (stats.ArmorTraining.Contains(ArmorCategory.Shield))
                parts.Add(new D20Modifier(shield.Name, shield.ArmorClass));
            else
                stats.Warnings.Add($"{shield.Name} : bouclier non maîtrisé, aucun bonus à la CA.");
        }

        parts.RemoveAll(p => p.Value == 0 && p.Source == RulesText.Abbreviation(Ability.Dexterity));
        return new ArmorClassBreakdown(parts.Sum(p => p.Value), parts);
    }

    /// <summary>Walks grants recursively, recording proficiencies and choices into the stats.</summary>
    private sealed class GrantWalker(CharacterSheet sheet, RulesCatalog catalog, CharacterStats stats, List<string> errors)
    {
        private readonly Dictionary<Skill, List<(string Source, bool FromChoice)>> _skillSources = [];
        private readonly Dictionary<string, List<(string Source, bool FromChoice)>> _languageSources = [];
        private readonly List<(ChoiceGrant Grant, string Source)> _deferred = [];
        private readonly List<(ChoiceGrant Grant, string Source)> _unresolved = [];

        public List<PendingChoice> Pending { get; } = [];
        public int HitPointsPerLevel { get; private set; }
        public int? SpeedOverride { get; private set; }
        public List<(int Bonus, string Source)> ArmoredArmorClassBonuses { get; } = [];

        public void Process(IEnumerable<Grant> grants, string source)
        {
            foreach (var grant in grants)
                Process(grant, source);
        }

        public void ProcessFeat(string featId, string source)
        {
            if (!catalog.Feats.TryGetValue(featId, out var feat))
            {
                errors.Add($"Don inconnu : « {featId} » ({source}).");
                return;
            }
            if (stats.Feats.Contains(featId) && !feat.Repeatable)
            {
                errors.Add($"Le don {feat.Name} est déjà acquis ({source}).");
                return;
            }
            stats.Feats.Add(featId);
            stats.Features.Add(new FeatureEntry(feat.Name, feat.Description, source));
            Process(feat.Grants, feat.Name);
        }

        private void Process(Grant grant, string source)
        {
            switch (grant)
            {
                case SkillProficiencyGrant g:
                    foreach (var skill in g.Skills)
                        AddSkill(skill, source, fromChoice: false);
                    break;
                case SavingThrowProficiencyGrant g:
                    stats.SavingThrowProficiencies.UnionWith(g.Abilities);
                    break;
                case ArmorTrainingGrant g:
                    stats.ArmorTraining.UnionWith(g.Categories);
                    break;
                case WeaponProficiencyGrant g:
                    stats.WeaponCategories.UnionWith(g.Categories ?? []);
                    stats.WeaponIds.UnionWith(g.Weapons ?? []);
                    stats.MartialWeaponsWithAnyProperty.UnionWith(g.MartialWithAnyProperty ?? []);
                    break;
                case ToolProficiencyGrant g:
                    stats.ToolProficiencies.UnionWith(g.Tools);
                    break;
                case LanguagesGrant g:
                    foreach (var language in g.Languages)
                        AddLanguage(language, source, fromChoice: false);
                    break;
                case SpeedGrant g:
                    SpeedOverride = Math.Max(SpeedOverride ?? 0, g.Feet);
                    break;
                case DarkvisionGrant g:
                    stats.Darkvision = Math.Max(stats.Darkvision, g.Feet);
                    break;
                case HitPointsPerLevelGrant g:
                    HitPointsPerLevel += g.Amount;
                    break;
                case DamageResistanceGrant g:
                    stats.Resistances.Add(g.DamageType);
                    break;
                case SaveAdvantageAgainstConditionGrant g:
                    stats.SaveAdvantageAgainst.TryAdd(g.Condition, source);
                    break;
                case RerollNaturalOnesGrant:
                    stats.RerollNaturalOnesSource ??= source;
                    break;
                case ArmoredArmorClassBonusGrant g:
                    ArmoredArmorClassBonuses.Add((g.Bonus, source));
                    break;
                case SkillBonusFromAbilityGrant g:
                    stats.SkillBonuses.Add((g, source));
                    break;
                case FeatGrant g:
                    ProcessFeat(g.FeatId, source);
                    break;
                case ExpertiseChoiceGrant or WeaponMasteryChoiceGrant:
                    // Options depend on the final proficiencies: resolved in Finish().
                    _deferred.Add(((ChoiceGrant)grant, source));
                    break;
                case ChoiceGrant g:
                    if (sheet.Choices.TryGetValue(g.ChoiceId, out var selection))
                        ApplyChoice(g, selection, source);
                    else
                        _unresolved.Add((g, source));
                    break;
                default:
                    errors.Add($"Type d'effet non pris en charge : {grant.GetType().Name} ({source}).");
                    break;
            }
        }

        private void ApplyChoice(ChoiceGrant grant, IReadOnlyList<string> selection, string source)
        {
            if (selection.Count != grant.Count || selection.Distinct().Count() != selection.Count)
            {
                errors.Add($"{grant.Prompt} ({source}) : {grant.Count} choix distinct(s) attendu(s), {selection.Count} fourni(s).");
                return;
            }

            switch (grant)
            {
                case SkillChoiceGrant g:
                    foreach (var id in selection)
                    {
                        if (!Enum.TryParse<Skill>(id, out var skill) || (g.From.Count > 0 && !g.From.Contains(skill)))
                            errors.Add($"{g.Prompt} ({source}) : compétence non autorisée « {id} ».");
                        else
                            AddSkill(skill, source, fromChoice: true);
                    }
                    break;

                case FeatChoiceGrant g:
                    if (!catalog.Feats.TryGetValue(selection[0], out var feat) || feat.Category != g.Category)
                        errors.Add($"{g.Prompt} ({source}) : don non autorisé « {selection[0]} ».");
                    else
                        ProcessFeat(feat.Id, source);
                    break;

                case OptionChoiceGrant g:
                    foreach (var id in selection)
                    {
                        var option = g.Options.FirstOrDefault(o => o.Id == id);
                        if (option is null)
                        {
                            errors.Add($"{g.Prompt} ({source}) : option inconnue « {id} ».");
                            continue;
                        }
                        if (option.Description is not null)
                            stats.Features.Add(new FeatureEntry(option.Name, option.Description, source));
                        Process(option.Grants, option.Name);
                    }
                    break;

                case LanguageChoiceGrant g:
                    foreach (var id in selection)
                    {
                        if (!catalog.Languages.TryGetValue(id, out var language) || (g.StandardOnly && language.Rare))
                            errors.Add($"{g.Prompt} ({source}) : langue non autorisée « {id} ».");
                        else
                            AddLanguage(id, source, fromChoice: true);
                    }
                    break;

                case ExpertiseChoiceGrant g:
                    foreach (var id in selection)
                    {
                        if (!Enum.TryParse<Skill>(id, out var skill) || !stats.SkillProficiencies.Contains(skill))
                            errors.Add($"{g.Prompt} ({source}) : l'expertise exige la maîtrise de la compétence « {id} ».");
                        else if (!stats.Expertise.Add(skill))
                            errors.Add($"{g.Prompt} ({source}) : expertise déjà acquise en {RulesText.Name(skill)}.");
                    }
                    break;

                case WeaponMasteryChoiceGrant g:
                    foreach (var id in selection)
                    {
                        if (!catalog.Items.TryGetValue(id, out var item) || item is not WeaponDefinition { Mastery: not null } weapon || !stats.IsProficientWith(weapon))
                            errors.Add($"{g.Prompt} ({source}) : arme non autorisée « {id} ».");
                        else
                            stats.WeaponMasteries.Add(id);
                    }
                    break;
            }
        }

        private void AddSkill(Skill skill, string source, bool fromChoice)
        {
            stats.SkillProficiencies.Add(skill);
            Sources(_skillSources, skill).Add((source, fromChoice));
        }

        private void AddLanguage(string language, string source, bool fromChoice)
        {
            if (!catalog.Languages.ContainsKey(language))
                errors.Add($"Langue inconnue : « {language} » ({source}).");
            stats.Languages.Add(language);
            Sources(_languageSources, language).Add((source, fromChoice));
        }

        private static List<(string, bool)> Sources<TKey>(Dictionary<TKey, List<(string, bool)>> map, TKey key) where TKey : notnull
        {
            if (!map.TryGetValue(key, out var list))
                map[key] = list = [];
            return list;
        }

        /// <summary>Resolves deferred choices, reports duplicates, and builds the pending choice list with valid options.</summary>
        public void Finish()
        {
            foreach (var (grant, source) in _deferred)
            {
                if (sheet.Choices.TryGetValue(grant.ChoiceId, out var selection))
                    ApplyChoice(grant, selection, source);
                else
                    _unresolved.Add((grant, source));
            }

            ReportDuplicates(_skillSources, s => RulesText.Name(s), "compétence");
            ReportDuplicates(_languageSources, l => catalog.Languages.TryGetValue(l, out var def) ? def.Name : l, "langue");

            foreach (var (grant, source) in _unresolved)
                Pending.Add(ToPending(grant, source));
        }

        private void ReportDuplicates<TKey>(Dictionary<TKey, List<(string Source, bool FromChoice)>> map, Func<TKey, string> name, string label) where TKey : notnull
        {
            foreach (var (key, sources) in map)
            {
                if (sources.Count > 1 && sources.Any(s => s.FromChoice))
                    errors.Add($"{char.ToUpper(label[0])}{label[1..]} {name(key)} obtenue plusieurs fois ({string.Join(", ", sources.Select(s => s.Source))}) : choisissez-en une autre.");
            }
        }

        private PendingChoice ToPending(ChoiceGrant grant, string source)
        {
            (PendingChoiceKind kind, IEnumerable<ChoiceOptionView> options) = grant switch
            {
                SkillChoiceGrant g => (PendingChoiceKind.Skills,
                    (g.From.Count > 0 ? g.From : Skills.All)
                        .Where(s => !stats.SkillProficiencies.Contains(s))
                        .Select(s => new ChoiceOptionView(s.ToString(), RulesText.Name(s)))),
                ExpertiseChoiceGrant => (PendingChoiceKind.Expertise,
                    stats.SkillProficiencies.Where(s => !stats.Expertise.Contains(s)).Order()
                        .Select(s => new ChoiceOptionView(s.ToString(), RulesText.Name(s)))),
                FeatChoiceGrant g => (PendingChoiceKind.Feat,
                    catalog.Feats.Values
                        .Where(f => f.Category == g.Category && (f.Repeatable || !stats.Feats.Contains(f.Id)))
                        .Select(f => new ChoiceOptionView(f.Id, f.Name, f.Description))),
                OptionChoiceGrant g => (PendingChoiceKind.Option,
                    g.Options.Select(o => new ChoiceOptionView(o.Id, o.Name, o.Description))),
                LanguageChoiceGrant g => (PendingChoiceKind.Languages,
                    catalog.Languages.Values
                        .Where(l => (!g.StandardOnly || !l.Rare) && !stats.Languages.Contains(l.Id))
                        .Select(l => new ChoiceOptionView(l.Id, l.Name))),
                WeaponMasteryChoiceGrant => (PendingChoiceKind.WeaponMastery,
                    catalog.ItemsOf<WeaponDefinition>()
                        .Where(w => w.Mastery is not null && stats.IsProficientWith(w) && !stats.WeaponMasteries.Contains(w.Id))
                        .Select(w => new ChoiceOptionView(w.Id, w.Name))),
                _ => throw new NotSupportedException(grant.GetType().Name),
            };
            return new PendingChoice(grant.ChoiceId, kind, grant.Prompt, grant.Count, options.ToList(), source);
        }
    }
}
