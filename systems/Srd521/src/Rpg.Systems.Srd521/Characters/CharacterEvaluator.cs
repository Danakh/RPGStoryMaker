using System.Runtime.CompilerServices;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Characters;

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
    Spells,
    SpellcastingAbility,
    AbilityScoreIncrease,
    WildShapeForms,
}

public sealed record ChoiceOptionView(string Id, LocalizedText Name, LocalizedText? Description = null);

/// <summary>A decision the player still has to make. The selection is stored in <see cref="CharacterSheet.Choices"/> under <see cref="ChoiceId"/>.</summary>
public sealed record PendingChoice(
    string ChoiceId,
    PendingChoiceKind Kind,
    LocalizedText Prompt,
    int Count,
    IReadOnlyList<ChoiceOptionView> Options,
    LocalizedText Source);

/// <summary>Options listed the first time they are read.</summary>
internal sealed class LazyOptions(Func<List<ChoiceOptionView>> options) : IReadOnlyList<ChoiceOptionView>
{
    private readonly Lazy<List<ChoiceOptionView>> _options = new(options);

    public ChoiceOptionView this[int index] => _options.Value[index];
    public int Count => _options.Value.Count;
    public IEnumerator<ChoiceOptionView> GetEnumerator() => _options.Value.GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}

public sealed class CharacterEvaluation
{
    /// <summary>Null only when the sheet references unknown species / background / class.</summary>
    public CharacterStats? Stats { get; init; }
    public required IReadOnlyList<PendingChoice> PendingChoices { get; init; }
    public required IReadOnlyList<LocalizedText> Errors { get; init; }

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

    private static readonly LocalizedText CreationSource = new("Création du personnage", "Character creation");

    /// <summary>Granted to every character at creation: Common plus two standard languages.</summary>
    public static IReadOnlyList<Grant> CreationGrants { get; } =
    [
        new LanguagesGrant(["common"]),
        new LanguageChoiceGrant("creation.languages", new("Choisissez deux langues courantes", "Choose two standard languages"), 2, StandardOnly: true),
    ];

    private static LocalizedText L(string french, string english) => new(french, english);

    /// <summary>
    /// The evaluations already made, each for as long as its sheet lives: a sheet never changes (a change makes another one), nor
    /// does what comes out of here, and a fight asks for the same statistics hundreds of times a turn.
    /// </summary>
    private static readonly ConditionalWeakTable<CharacterSheet, Known> Evaluations = new();

    private sealed record Known(RulesCatalog Catalog, CharacterEvaluation Evaluation);

    public static CharacterEvaluation Evaluate(CharacterSheet sheet, RulesCatalog catalog)
    {
        if (Evaluations.TryGetValue(sheet, out var known) && ReferenceEquals(known.Catalog, catalog))
            return known.Evaluation;
        var evaluation = EvaluateSheet(sheet, catalog);
        Evaluations.AddOrUpdate(sheet, new Known(catalog, evaluation));
        return evaluation;
    }

    private static CharacterEvaluation EvaluateSheet(CharacterSheet sheet, RulesCatalog catalog)
    {
        var errors = new List<LocalizedText>();
        catalog.Species.TryGetValue(sheet.SpeciesId, out var species);
        catalog.Backgrounds.TryGetValue(sheet.BackgroundId, out var background);
        catalog.Classes.TryGetValue(sheet.ClassId, out var @class);
        if (species is null) errors.Add(L($"Espèce inconnue : « {sheet.SpeciesId} ».", $"Unknown species: \"{sheet.SpeciesId}\"."));
        if (background is null) errors.Add(L($"Historique inconnu : « {sheet.BackgroundId} ».", $"Unknown background: \"{sheet.BackgroundId}\"."));
        if (@class is null) errors.Add(L($"Classe inconnue : « {sheet.ClassId} ».", $"Unknown class: \"{sheet.ClassId}\"."));
        if (sheet.Level is < 1 or > 20) errors.Add(L($"Niveau invalide : {sheet.Level}.", $"Invalid level: {sheet.Level}."));
        if (errors.Count > 0)
            return new CharacterEvaluation { PendingChoices = [], Errors = errors };

        var stats = new CharacterStats(sheet, species!, background!, @class!);
        var levels = ClassOfEachLevel(sheet, catalog, errors);
        stats.Classes = [.. levels.GroupBy(c => c.Id).Select(g => (g.First(), g.Count()))];
        var walker = new GrantWalker(sheet, catalog, stats, errors);

        walker.Process(CreationGrants, CreationSource);
        foreach (var trait in species!.Traits)
        {
            stats.Features.Add(new FeatureEntry(trait.Name, trait.Description, species.Name));
            walker.Process(trait.Grants, trait.Name);
        }
        walker.Process(background!.Grants, background.Name);
        walker.ProcessFeat(background.FeatId, background.Name);
        // Each class at its own level (the initial one with its starting proficiencies, the others with their multiclass ones).
        foreach (var (classDefinition, classLevel) in stats.Classes)
        {
            walker.ClassLevel = classLevel;
            walker.Process(classDefinition == @class ? classDefinition.Proficiencies : classDefinition.Multiclass, classDefinition.Name);
            foreach (var feature in classDefinition.Features.Where(f => f.Level <= classLevel).Select(f => f.Feature))
            {
                stats.Features.Add(new FeatureEntry(feature.Name, feature.Description, classDefinition.Name));
                walker.Process(feature.Grants, feature.Name);
            }
        }
        walker.ClassLevel = sheet.Level;
        // Magic items equipped (and attuned when they ask for it, 3 at most): their grants.
        foreach (var entry in sheet.Inventory.Where(e => e.Equipped))
        {
            if (!catalog.Items.TryGetValue(entry.ItemId, out var item) || item.Grants.Count == 0 && !item.Attunement)
                continue;
            if (item.Attunement)
            {
                if (stats.Attuned.Count >= CharacterStats.MaxAttuned)
                {
                    stats.Warnings.Add(LocalizedText.Create(l => l.Pick($"{item.Name[l]} : déjà {CharacterStats.MaxAttuned} objets harmonisés, il reste sans effet.",
                        $"{item.Name[l]}: already {CharacterStats.MaxAttuned} attuned items, it has no effect.")));
                    continue;
                }
                stats.Attuned.Add(item);
            }
            walker.Process(item.Grants, item.Name);
        }
        // Potions of Resistance drunk: their effect lasts (CharacterSheet.ItemEffects "resistance:<type>").
        foreach (var effect in sheet.ItemEffects.Where(e => e.StartsWith("resistance:", StringComparison.Ordinal)))
            if (Enum.TryParse<DamageType>(effect["resistance:".Length..], ignoreCase: true, out var resisted))
                stats.Resistances.Add(resisted);
        // Lasting spells of level 4 on the character: Stoneskin (Bludgeoning, Piercing, Slashing), Fire Shield (the chill shield: Fire), Freedom of Movement.
        if (sheet.ActiveSpells.Contains("stoneskin"))
            stats.Resistances.UnionWith([DamageType.Bludgeoning, DamageType.Piercing, DamageType.Slashing]);
        if (sheet.ActiveSpells.Contains("fire-shield"))
            stats.Resistances.Add(DamageType.Fire);
        if (sheet.ActiveSpells.Contains("freedom-of-movement"))
            stats.FreedomOfMovementSource ??= new("Liberté de mouvement", "Freedom of Movement");
        // Mind Blank: Immunity to the Charmed condition (its Psychic damage immunity and anti-scrying effects are told, not computed).
        if (sheet.ActiveSpells.Contains("mind-blank"))
            stats.ConditionImmunities.Add(Condition.Charmed);
        // Potions with a lasting effect drunk (Potion of Climbing, of Water Breathing): their grants while it lasts (item effect = the item's id).
        foreach (var effect in sheet.ItemEffects)
            if (catalog.Items.GetValueOrDefault(effect) is { Use: LastingItemUse lasting } potion)
                walker.Process(lasting.Grants, potion.Name);
        walker.Finish();

        var pending = walker.Pending;
        ResolveSize(sheet, species, stats, pending, errors);
        if (stats.InLargeForm)
            stats.Size = Size.Large;
        // Enlarge/Reduce ("enlarge" effect) on the character: one size category larger (from Large Form's too).
        if (stats.EnlargedBy is null && sheet.ActiveSpells.Contains(Magic.Spellcasting.EnlargeEffect) && catalog.Spells.TryGetValue(Magic.Spellcasting.EnlargeEffect, out var enlarge))
            stats.EnlargedBy = enlarge.Name;
        if (stats.EnlargedBy is not null && stats.Size < Size.Gargantuan)
            stats.Size++;
        ResolveAbilityScores(sheet, background, stats, pending, errors, walker.AbilityIncreases);
        foreach (var (ability, score) in stats.AbilityMinimums.Where(m => stats.Abilities[m.Key] < m.Value).ToList())
            stats.Abilities = stats.Abilities.Add(new Dictionary<Ability, int> { [ability] = score - stats.Abilities[ability] });
        // Wish's stress (Magic.Wish): Strength becomes 3 while weakened.
        if (Magic.Wish.IsWeak(sheet))
            stats.Abilities = stats.Abilities.Add(new Dictionary<Ability, int> { [Ability.Strength] = Magic.Wish.WeakStrength - stats.Abilities[Ability.Strength] });
        CheckMulticlassing(sheet, catalog, stats, pending, errors);
        // Bardic Inspiration: as many uses as the final Charisma modifier.
        if (stats.BardicInspirationDie is not null && stats.BardicInspirationSource is { } inspiration)
        {
            int uses = Math.Max(1, stats.AbilityModifier(Ability.Charisma));
            stats.BardicInspiration = new LimitedUse(CharacterStats.BardicInspirationId, inspiration, uses, stats.FontOfInspiration ? uses : 0);
        }
        // Dark One's Own Luck: as many uses as the final Charisma modifier (minimum 1).
        if (stats.DarkOnesOwnLuckSource is { } luck)
            stats.DarkOnesOwnLuck = new LimitedUse(CharacterStats.DarkOnesOwnLuckId, luck, Math.Max(1, stats.AbilityModifier(Ability.Charisma)));
        // Wholeness of Body: as many uses as the final Wisdom modifier (minimum 1).
        if (stats.WholenessOfBodySource is { } wholeness)
            stats.WholenessOfBody = new LimitedUse(CharacterStats.WholenessOfBodyId, wholeness, Math.Max(1, stats.AbilityModifier(Ability.Wisdom)));
        // Tireless: as many uses as the final Wisdom modifier (minimum 1).
        if (stats.TirelessSource is { } tireless)
            stats.Tireless = new LimitedUse(CharacterStats.TirelessId, tireless, Math.Max(1, stats.AbilityModifier(Ability.Wisdom)));
        // Nature's Veil: as many uses as the final Wisdom modifier (minimum 1).
        if (stats.NaturesVeilSource is { } naturesVeil)
            stats.NaturesVeil = new LimitedUse(CharacterStats.NaturesVeilId, naturesVeil, Math.Max(1, stats.AbilityModifier(Ability.Wisdom)));
        // Dragon Wings: once per Long Rest.
        if (stats.DragonWingsSource is { } dragonWings)
            stats.DragonWings = new LimitedUse(CharacterStats.DragonWingsId, dragonWings, 1);
        // Holy Nimbus: once per Long Rest.
        if (stats.HolyNimbusSource is { } holyNimbus)
            stats.HolyNimbus = new LimitedUse(CharacterStats.HolyNimbusId, holyNimbus, 1);
        ComputeDerived(sheet, catalog, stats, walker, errors);

        return new CharacterEvaluation { Stats = stats, PendingChoices = pending, Errors = errors };
    }

    /// <summary>The class of each character level: the initial class, then each level's class choice (the initial class when none).</summary>
    private static List<ClassDefinition> ClassOfEachLevel(CharacterSheet sheet, RulesCatalog catalog, List<LocalizedText> errors)
    {
        var initial = catalog.Classes[sheet.ClassId];
        var levels = new List<ClassDefinition> { initial };
        for (int level = 2; level <= sheet.Level; level++)
        {
            var chosen = sheet.Choices.GetValueOrDefault(CharacterSheet.ClassChoiceId(level)) is [var id] ? id : null;
            if (chosen is not null && !catalog.Classes.ContainsKey(chosen))
                errors.Add(L($"Classe inconnue au niveau {level} : « {chosen} ».", $"Unknown class at level {level}: \"{chosen}\"."));
            levels.Add(chosen is not null && catalog.Classes.TryGetValue(chosen, out var other) ? other : initial);
        }
        return levels;
    }

    /// <summary>
    /// Multiclassing: every class taken after the first needs 13 in its primary ability and in the initial class's; when the
    /// character has just gained a level whose class they have not chosen and they qualify for another class, that is a
    /// pending choice (first, the initial class first).
    /// </summary>
    private static void CheckMulticlassing(CharacterSheet sheet, RulesCatalog catalog, CharacterStats stats, List<PendingChoice> pending, List<LocalizedText> errors)
    {
        int Score(Ability ability) => stats.Abilities[ability];
        var initial = stats.Class;
        foreach (var (other, _) in stats.Classes.Skip(1))
            if (!other.Qualifies(Score) || !initial.Qualifies(Score))
                errors.Add(LocalizedText.Create(l => l.Pick(
                    $"Multiclassage en {other.Name[l]} : il faut au moins 13 en {string.Join(other.PrimaryAbilitiesAny ? " ou " : " et ", other.PrimaryAbilities.Select(a => RulesText.Name(a)[l]))} et en {string.Join(initial.PrimaryAbilitiesAny ? " ou " : " et ", initial.PrimaryAbilities.Select(a => RulesText.Name(a)[l]))}.",
                    $"Multiclassing into {other.Name[l]}: 13 or more is needed in {string.Join(other.PrimaryAbilitiesAny ? " or " : " and ", other.PrimaryAbilities.Select(a => RulesText.Name(a)[l]))} and in {string.Join(initial.PrimaryAbilitiesAny ? " or " : " and ", initial.PrimaryAbilities.Select(a => RulesText.Name(a)[l]))}.")));

        if (!sheet.Multiclassing || sheet.Level < 2 || sheet.Choices.ContainsKey(CharacterSheet.ClassChoiceId(sheet.Level)))
            return;
        var current = stats.Classes.Select(c => c.Class).ToList();
        var offered = initial.Qualifies(Score)
            ? current.Concat(catalog.Classes.Values.Where(c => !current.Contains(c) && c.Qualifies(Score))).ToList()
            : current;
        // A class at the highest level its content covers takes no more (until chosen, the new level counts for the initial class).
        offered = [.. offered.Where(c => stats.ClassLevel(c.Id) + (c == initial ? 0 : 1) <= Advancement.LevelCap(c))];
        if (offered.Count == 0 || (offered.Count == 1 && offered[0] == initial))
            return;
        int lvl = sheet.Level;
        pending.Insert(0, new PendingChoice(CharacterSheet.ClassChoiceId(lvl), PendingChoiceKind.Option,
            LocalizedText.Create(l => l.Pick($"Niveau {lvl} : la classe qui gagne ce niveau", $"Level {lvl}: the class that gains this level")), 1,
            // Until chosen, the new level counts for the initial class.
            [.. offered.Select(c =>
            {
                int reached = c == initial ? stats.ClassLevel(c.Id) : stats.ClassLevel(c.Id) + 1;
                return new ChoiceOptionView(c.Id, c.Name, current.Contains(c)
                    ? LocalizedText.Create(l => l.Pick($"{c.Name[l]} niveau {reached}", $"{c.Name[l]} level {reached}"))
                    : LocalizedText.Create(l => l.Pick($"{c.Name[l]} niveau 1 (multiclassage : une partie de ses maîtrises seulement)", $"{c.Name[l]} level 1 (multiclassing: some of its proficiencies only)")));
            })],
            new LocalizedText("Multiclassage", "Multiclassing")));
    }

    private static void ResolveSize(CharacterSheet sheet, SpeciesDefinition species, CharacterStats stats, List<PendingChoice> pending, List<LocalizedText> errors)
    {
        if (species.Sizes.Count == 1)
        {
            stats.Size = species.Sizes[0];
            return;
        }
        if (sheet.Size is { } size)
        {
            if (!species.Sizes.Contains(size))
                errors.Add(LocalizedText.Create(l => l.Pick(
                    $"Catégorie de taille {RulesText.Name(size)[l]} impossible pour l'espèce {species.Name[l]}.",
                    $"Size {RulesText.Name(size)[l]} is not available to the {species.Name[l]} species.")));
            stats.Size = size;
            return;
        }
        stats.Size = species.Sizes[0];
        pending.Add(new PendingChoice(SizeChoiceId, PendingChoiceKind.Size, L("Choisissez votre catégorie de taille", "Choose your size"), 1,
            species.Sizes.Select(s => new ChoiceOptionView(s.ToString(), RulesText.Name(s))).ToList(), species.Name));
    }

    private static void ResolveAbilityScores(CharacterSheet sheet, BackgroundDefinition background, CharacterStats stats, List<PendingChoice> pending, List<LocalizedText> errors,
        IReadOnlyDictionary<Ability, int> featIncreases)
    {
        var increases = sheet.AbilityIncreases.Where(kv => kv.Value != 0).ToDictionary();
        if (increases.Count == 0)
        {
            pending.Add(new PendingChoice(AbilityIncreasesChoiceId, PendingChoiceKind.AbilityIncreases,
                L("Répartissez +2/+1 ou +1/+1/+1 entre les caractéristiques de votre historique",
                  "Increase your background's ability scores by +2/+1 or +1/+1/+1"), 3,
                background.Abilities.Select(a => new ChoiceOptionView(a.ToString(), RulesText.Name(a))).ToList(), background.Name));
        }
        else
        {
            if (increases.Keys.Any(a => !background.Abilities.Contains(a)))
                errors.Add(LocalizedText.Create(l => l.Pick(
                    $"L'historique {background.Name[l]} ne peut augmenter que : {string.Join(", ", background.Abilities.Select(a => RulesText.Name(a)[l]))}.",
                    $"The {background.Name[l]} background can only increase: {string.Join(", ", background.Abilities.Select(a => RulesText.Name(a)[l]))}.")));
            var pattern = increases.Values.OrderDescending().ToList();
            if (!pattern.SequenceEqual([2, 1]) && !pattern.SequenceEqual([1, 1, 1]))
                errors.Add(L("Les augmentations de caractéristiques doivent être +2/+1 ou +1/+1/+1.",
                             "Ability score increases must be +2/+1 or +1/+1/+1."));
        }

        stats.Abilities = sheet.BaseAbilityScores.Add(increases).Add(featIncreases);
        foreach (var ability in AbilityScores.All)
        {
            int score = stats.Abilities[ability];
            // An Epic Boon feat raises the cap of the ability it increased to 30 (stats.AbilityMaximums); the usual cap stays 20.
            int maximum = stats.AbilityMaximums.GetValueOrDefault(ability, AbilityScores.CharacterMaximum);
            if (score < AbilityScores.Minimum || score > maximum)
                errors.Add(LocalizedText.Create(l => l.Pick(
                    $"{RulesText.Name(ability)[l]} hors limites : {score} (maximum {maximum}).",
                    $"{RulesText.Name(ability)[l]} out of bounds: {score} (maximum {maximum}).")));
        }
    }

    private static void ComputeDerived(CharacterSheet sheet, RulesCatalog catalog, CharacterStats stats, GrantWalker walker, List<LocalizedText> errors)
    {
        int conModifier = stats.AbilityModifier(Ability.Constitution);
        // The initial class's die at level 1, then the fixed Hit Points of each level's class.
        var levels = ClassOfEachLevel(sheet, catalog, []);
        int maxHp = stats.Class.HitDie + conModifier;
        for (int level = 2; level <= sheet.Level; level++)
            maxHp += Math.Max(1, levels[level - 1].HitDie / 2 + 1 + conModifier);
        stats.AidHitPoints = Magic.Spellcasting.AidHitPointsOf(sheet, catalog);
        stats.MaxHitPoints = Math.Max(1, maxHp + walker.HitPointsPerLevel * sheet.Level) + stats.AidHitPoints;
        // A drained maximum (Life Drain) until a Long Rest; a creature whose maximum reaches 0 dies (handled where it happens).
        stats.MaxHitPoints = Math.Max(0, stats.MaxHitPoints - sheet.HitPointMaximumReduction);
        // Pale Tincture: the damage it dealt can't be healed while the character remains Poisoned (the game's reading: the
        // Hit Points that can be regained stop below it).
        if (sheet.UnhealablePoisonDamage > 0)
            stats.MaxHitPoints = Math.Max(0, stats.MaxHitPoints - sheet.UnhealablePoisonDamage);

        decimal weight = 0;
        var armors = new List<ArmorDefinition>();
        var shields = new List<ArmorDefinition>();
        foreach (var entry in sheet.Inventory)
        {
            if (!catalog.Items.TryGetValue(entry.ItemId, out var item))
            {
                errors.Add(L($"Objet inconnu dans l'inventaire : « {entry.ItemId} ».", $"Unknown item in inventory: \"{entry.ItemId}\"."));
                continue;
            }
            // A vehicle owned rolls, sails or flies: its weight is not carried.
            if (item is not GearDefinition { Vehicle: not null })
                weight += item.Weight * entry.Quantity;
            if (entry.Equipped && item is ArmorDefinition armor)
                (armor.Category == ArmorCategory.Shield ? shields : armors).Add(armor);
        }
        // A Bag of Holding carried: what it holds weighs nothing (the game's reading: unequipped items up to its capacity, the bag aside).
        if (sheet.Inventory.Select(e => catalog.Items.GetValueOrDefault(e.ItemId)).OfType<GearDefinition>().Where(g => g.Holds > 0).Select(g => (g.Id, Holds: g.Holds!.Value)).ToList() is { Count: > 0 } bags)
        {
            var bagIds = bags.Select(b => b.Id).ToHashSet();
            decimal stowable = sheet.Inventory.Where(e => !e.Equipped && !bagIds.Contains(e.ItemId))
                .Sum(e => (catalog.Items.GetValueOrDefault(e.ItemId) is { } item and not GearDefinition { Vehicle: not null } ? item.Weight : 0) * e.Quantity);
            weight -= Math.Min(stowable, bags.Sum(b => b.Holds));
        }
        stats.CarriedWeight = weight;
        if (armors.Count > 1) errors.Add(L("Une seule armure peut être portée à la fois.", "Only one suit of armor can be worn at a time."));
        if (shields.Count > 1) errors.Add(L("Un seul bouclier peut être porté à la fois.", "Only one shield can be wielded at a time."));

        stats.EquippedArmor = armors.FirstOrDefault();
        stats.EquippedShield = shields.FirstOrDefault();
        stats.ArmorClass = ComputeArmorClass(stats, walker.ArmoredArmorClassBonuses, walker.UnarmoredArmorClassBonuses);

        stats.Speed = (walker.SpeedOverride ?? stats.Species.Speed)
            + walker.SpeedBonuses.Where(b => (!b.NoHeavyArmor || stats.EquippedArmor?.Category != ArmorCategory.Heavy)
                && (!b.Unarmored || (stats.EquippedArmor is null && stats.EquippedShield is null))).Sum(b => b.FeetAt(sheet.Level))
            + (sheet.ActiveSpells.Contains("longstrider") ? 10 : 0)
            + (stats.InLargeForm ? 10 : 0);
        if (stats.EquippedArmor is { StrengthRequirement: { } required } heavy && stats.Abilities.Strength < required && walker.MinimumSpeed is null)
        {
            stats.Speed -= 10;
            stats.Warnings.Add(LocalizedText.Create(l => l.Pick(
                $"{heavy.Name[l]} : Force {required} requise, Vitesse réduite de {RulesText.Distance(10, l)}.",
                $"{heavy.Name[l]}: Strength {required} required, Speed reduced by {RulesText.Distance(10, l)}")));
        }
        if (walker.MinimumSpeed is { } minimum)
            stats.Speed = Math.Max(stats.Speed, minimum);
        // Torpor: the Speed is halved while Poisoned in this way.
        if (Poisons.HalvingSpeed(sheet, catalog) is not null)
            stats.Speed /= 2;
        // Freedom of Movement: a Swim Speed equal to the Speed.
        if (sheet.ActiveSpells.Contains("freedom-of-movement"))
            walker.SwimSpeeds.Add(null);
        stats.SwimSpeed = walker.SwimSpeeds.Select(feet => feet ?? stats.Speed).DefaultIfEmpty(0).Max();
        stats.ClimbSpeed = walker.ClimbSpeeds.Select(feet => feet ?? stats.Speed).DefaultIfEmpty(0).Max();
        // The Fly spell on the character (cast by them or received): a Fly Speed of 60 feet.
        if (sheet.ActiveSpells.Contains(Magic.Spellcasting.FlyEffect))
            walker.FlySpeeds.Add(Magic.Spellcasting.FlySpeed);
        stats.FlySpeed = walker.FlySpeeds.DefaultIfEmpty(0).Max();
        if (weight > stats.CarryingCapacity)
            stats.Warnings.Add(LocalizedText.Create(l => l.Pick(
                $"Charge transportée ({RulesText.Weight(weight, l)}) supérieure à la capacité de charge ({RulesText.Weight(stats.CarryingCapacity, l)}).",
                $"Carried weight ({RulesText.Weight(weight, l)}) exceeds carrying capacity ({RulesText.Weight(stats.CarryingCapacity, l)}).")));
    }

    private static ArmorClassBreakdown ComputeArmorClass(CharacterStats stats, IReadOnlyList<(int Bonus, LocalizedText Source)> armoredBonuses, IReadOnlyList<(int Bonus, LocalizedText Source)> unarmoredBonuses)
    {
        var parts = new List<D20Modifier>();
        int dex = stats.AbilityModifier(Ability.Dexterity);
        var dexLabel = RulesText.Abbreviation(Ability.Dexterity);

        if (stats.EquippedArmor is { } armor)
        {
            parts.Add(new D20Modifier(armor.Name, armor.ArmorClass));
            if (Corrosion.Of(stats.Sheet, armor.Id) is > 0 and var eaten)
                parts.Add(new D20Modifier(Corrosion.Label(armor), -eaten));
            if (armor.AddDexterity)
                parts.Add(new D20Modifier(dexLabel, armor.MaxDexterityBonus is { } cap ? Math.Min(dex, cap) : dex));
            if (!stats.ArmorTraining.Contains(armor.Category))
            {
                stats.UntrainedArmor = armor;
                stats.Warnings.Add(LocalizedText.Create(l => l.Pick(
                    $"{armor.Name[l]} : armure sans formation (Désavantage aux Tests d20 de Force et de Dextérité, pas de sorts).",
                    $"{armor.Name[l]}: armor without training (Disadvantage on D20 Tests using Strength or Dexterity, no spellcasting).")));
            }
            parts.AddRange(armoredBonuses.Select(b => new D20Modifier(b.Source, b.Bonus)));
        }
        else
        {
            // No armor: the best base Armor Class the character has, the Dexterity modifier always added on top.
            var bases = new List<(int Value, LocalizedText Source, Ability? Ability)> { (10, RulesText.Unarmored, null) };
            if (stats.Sheet.ActiveSpells.Contains("mage-armor"))
                bases.Add((13, new("Armure du mage", "Mage Armor"), null));
            // Unarmored Defense: 10 + Dexterity + Constitution (Barbarian) or Wisdom (Monk).
            if (stats.UnarmoredDefense is ({ } unarmored, var source) && (unarmored.Shield || stats.EquippedShield is null))
                bases.Add((10 + stats.AbilityModifier(unarmored.Ability), source, unarmored.Ability));
            // An item's base Armor Class while unarmored (Robe of the Archmagi: 15).
            if (stats.UnarmoredBaseArmorClass is ({ } itemArmorClass, var itemSource))
                bases.Add((itemArmorClass, itemSource, null));
            var best = bases.MaxBy(b => b.Value);
            parts.Add(new D20Modifier(best.Source, best.Ability is null ? best.Value : 10));
            parts.Add(new D20Modifier(dexLabel, dex));
            if (best.Ability is { } ability)
                parts.Add(new D20Modifier(RulesText.Abbreviation(ability), stats.AbilityModifier(ability)));
            // Bracers of Defense: no armor and no Shield.
            if (stats.EquippedShield is null)
                parts.AddRange(unarmoredBonuses.Select(b => new D20Modifier(b.Source, b.Bonus)));
        }
        if (stats.Sheet.ActiveSpells.Contains("shield-of-faith"))
            parts.Add(new D20Modifier(new("Bouclier de la foi", "Shield of Faith"), 2));
        parts.AddRange(stats.ArmorClassBonuses);
        if (stats.Sheet.ActiveSpells.Contains("haste"))
            parts.Add(new D20Modifier(new("Hâte", "Haste"), 2));
        if (stats.Sheet.ActiveSpells.Contains("warding-bond"))
            parts.Add(new D20Modifier(new("Lien de protection", "Warding Bond"), 1));

        if (stats.EquippedShield is { } shield)
        {
            if (stats.ArmorTraining.Contains(ArmorCategory.Shield))
            {
                parts.Add(new D20Modifier(shield.Name, shield.ArmorClass));
                if (Corrosion.Of(stats.Sheet, shield.Id) is > 0 and var eaten)
                    parts.Add(new D20Modifier(Corrosion.Label(shield), -eaten));
            }
            else
                stats.Warnings.Add(LocalizedText.Create(l => l.Pick(
                    $"{shield.Name[l]} : sans formation, aucun bonus à la CA.",
                    $"{shield.Name[l]}: without training, no AC bonus.")));
        }

        parts.RemoveAll(p => p.Value == 0 && p.Source.Equals(dexLabel));
        // Barkskin: the AC can't be lower than 17.
        if (stats.Sheet.ActiveSpells.Contains("barkskin") && parts.Sum(p => p.Value) < 17)
            parts.Add(new D20Modifier(new("Peau d’écorce", "Barkskin"), 17 - parts.Sum(p => p.Value)));
        return new ArmorClassBreakdown(parts.Sum(p => p.Value), parts);
    }

    /// <summary>Walks grants recursively, recording proficiencies and choices into the stats.</summary>
    private sealed class GrantWalker(CharacterSheet sheet, RulesCatalog catalog, CharacterStats stats, List<LocalizedText> errors)
    {
        private readonly Dictionary<Skill, List<(LocalizedText Source, bool FromChoice)>> _skillSources = [];
        private readonly Dictionary<string, List<(LocalizedText Source, bool FromChoice)>> _languageSources = [];
        private readonly Dictionary<string, List<(LocalizedText Source, bool FromChoice)>> _spellSources = [];
        private readonly Dictionary<string, Ability> _abilityChoices = [];
        private readonly List<(KnownSpellGrant Grant, LocalizedText Source)> _knownSpells = [];
        private readonly List<(AlwaysPreparedSpellsGrant Grant, LocalizedText Source, int ClassLevel)> _alwaysPrepared = [];
        private readonly List<(ChoiceGrant Grant, LocalizedText Source)> _deferred = [];
        private readonly List<(ChoiceGrant Grant, LocalizedText Source)> _unresolved = [];

        public List<PendingChoice> Pending { get; } = [];
        /// <summary>The level of the class whose features are walked (the character level for species, background and feats).</summary>
        public int ClassLevel { get; set; } = sheet.Level;
        private readonly List<(SpellcastingGrant Grant, int ClassLevel)> _spellcasting = [];
        public int HitPointsPerLevel { get; private set; }
        public int? SpeedOverride { get; private set; }
        /// <summary>Swim and Climb Speeds granted (null: equal to the Speed), applied once the Speed is known.</summary>
        public List<int?> SwimSpeeds { get; } = [];
        public List<int?> ClimbSpeeds { get; } = [];
        public List<int> FlySpeeds { get; } = [];
        /// <summary>A Speed the character has at least, not reduced by Heavy armor (Boots of Striding and Springing).</summary>
        public int? MinimumSpeed { get; private set; }
        public List<SpeedBonusGrant> SpeedBonuses { get; } = [];
        public List<(int Bonus, LocalizedText Source)> ArmoredArmorClassBonuses { get; } = [];
        /// <summary>Bonuses to Armor Class while wearing no armor and using no Shield (Bracers of Defense).</summary>
        public List<(int Bonus, LocalizedText Source)> UnarmoredArmorClassBonuses { get; } = [];
        /// <summary>Ability score increases of feats (Ability Score Improvement…), on top of the background's.</summary>
        public Dictionary<Ability, int> AbilityIncreases { get; } = [];

        /// <summary>A Beast of the catalog that Wild Shape can take with this choice (Challenge Rating up to its maximum).</summary>
        private bool WildShapeOffers(WildShapeFormsChoiceGrant grant, string monsterId) =>
            catalog.Monsters.TryGetValue(monsterId, out var beast) && beast.IsOfType("Beast")
            && ChallengeRatings.Value(beast.ChallengeRating) <= ChallengeRatings.Value(grant.MaxChallenge);

        /// <summary>An ability score as walked so far: generation, background, feats processed before.</summary>
        private int Score(Ability ability) =>
            sheet.BaseAbilityScores[ability] + sheet.AbilityIncreases.GetValueOrDefault(ability) + AbilityIncreases.GetValueOrDefault(ability);

        /// <summary>Whether the character meets the prerequisites of <paramref name="feat"/> (level, ability score).</summary>
        private bool Qualifies(FeatDefinition feat) =>
            sheet.Level >= feat.MinimumLevel
            && (feat.PrerequisiteAbilities.Count == 0 || feat.PrerequisiteAbilities.Any(a => Score(a) >= feat.MinimumScore))
            && feat.PrerequisiteFeats.All(stats.Feats.Contains);

        public void Process(IEnumerable<Grant> grants, LocalizedText source)
        {
            foreach (var grant in grants)
                Process(grant, source);
        }

        /// <param name="scope">Prefix of the feat's choice ids (see <see cref="FeatChoiceGrant.Scoped"/>).</param>
        public void ProcessFeat(string featId, LocalizedText source, string? scope = null)
        {
            if (!catalog.Feats.TryGetValue(featId, out var feat))
            {
                errors.Add(LocalizedText.Create(l => l.Pick($"Don inconnu : « {featId} » ({source[l]}).", $"Unknown feat: \"{featId}\" ({source[l]}).")));
                return;
            }
            if (stats.Feats.Contains(featId) && !feat.Repeatable)
            {
                errors.Add(LocalizedText.Create(l => l.Pick($"Le don {feat.Name[l]} est déjà acquis ({source[l]}).", $"Feat {feat.Name[l]} is already taken ({source[l]}).")));
                return;
            }
            stats.Feats.Add(featId);
            stats.Features.Add(new FeatureEntry(feat.Name, feat.Description, source));
            Process(scope is null ? feat.Grants : feat.Grants.Select(g => Scope(g, scope)), feat.Name);
        }

        /// <summary>The grant with its choice ids (and references to choice ids) prefixed by <paramref name="scope"/>.</summary>
        private static Grant Scope(Grant grant, string scope) => grant switch
        {
            SpellChoiceGrant g => g with
            {
                ChoiceId = scope + g.ChoiceId,
                FromChoice = g.FromChoice is null ? null : scope + g.FromChoice,
                AbilityChoiceId = g.AbilityChoiceId is null ? null : scope + g.AbilityChoiceId,
            },
            OptionChoiceGrant g => g with
            {
                ChoiceId = scope + g.ChoiceId,
                Options = g.Options.Select(o => o with { Grants = o.Grants.Select(x => Scope(x, scope)).ToList() }).ToList(),
            },
            ChoiceGrant g => g with { ChoiceId = scope + g.ChoiceId },
            KnownSpellGrant g => g with { AbilityChoiceId = scope + g.AbilityChoiceId },
            _ => grant,
        };

        private void Process(Grant grant, LocalizedText source)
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
                case UnarmoredArmorClassBonusGrant g:
                    UnarmoredArmorClassBonuses.Add((g.Bonus, source));
                    break;
                case UnarmoredBaseArmorClassGrant g:
                    if (stats.UnarmoredBaseArmorClass is null || stats.UnarmoredBaseArmorClass.Value.ArmorClass < g.ArmorClass)
                        stats.UnarmoredBaseArmorClass = (g.ArmorClass, source);
                    break;
                case MagicSaveAdvantageGrant:
                    stats.MagicSaveAdvantageSource ??= source;
                    break;
                case RangedArmorClassBonusGrant g:
                    if (stats.RangedArmorClassBonus is null || stats.RangedArmorClassBonus.Value.Bonus < g.Bonus)
                        stats.RangedArmorClassBonus = (g.Bonus, source);
                    break;
                case DisplacementGrant:
                    stats.DisplacementSource ??= source;
                    break;
                case SpellcastingBonusGrant g:
                    stats.SpellAttackBonuses.Add(new(source, g.Bonus));
                    if (g.SaveDc)
                        stats.SpellSaveDcExtra += g.Bonus;
                    break;
                case SkillBonusFromAbilityGrant g:
                    stats.SkillBonuses.Add((g, source));
                    break;
                case FeatGrant g:
                    ProcessFeat(g.FeatId, source);
                    break;
                case RangedAttackBonusGrant g:
                    stats.RangedAttackBonuses.Add(new D20Modifier(source, g.Bonus));
                    break;
                case GreatWeaponFightingGrant:
                    stats.GreatWeaponFightingSource ??= source;
                    break;
                case TwoWeaponFightingGrant:
                    stats.TwoWeaponFightingSource ??= source;
                    break;
                case InitiativeProficiencyGrant:
                    stats.InitiativeBonuses.Add(new D20Modifier(source, stats.ProficiencyBonus));
                    break;
                case SavageAttackerGrant:
                    stats.SavageAttackerSource ??= source;
                    break;
                case GrapplerGrant:
                    stats.GrapplerSource ??= source;
                    break;
                case ResourcefulGrant:
                    stats.ResourcefulSource ??= source;
                    break;
                case InstinctivePounceGrant:
                    stats.InstinctivePounceSource ??= source;
                    break;
                case BrutalStrikeGrant g:
                    stats.BrutalStrikeSource ??= source;
                    stats.BrutalStrikeDice = Math.Max(stats.BrutalStrikeDice, g.Dice);
                    break;
                case MindlessRageGrant:
                    stats.MindlessRageSource ??= new LocalizedText("Rage aveugle", "Mindless Rage");
                    break;
                case RetaliationGrant:
                    stats.RetaliationSource ??= new LocalizedText("Représailles", "Retaliation");
                    break;
                case IndomitableGrant g:
                    stats.Indomitable = new LimitedUse(CharacterStats.IndomitableId, source, Math.Max(g.Uses, stats.Indomitable?.Maximum ?? 0));
                    break;
                case TacticalMasterGrant:
                    stats.TacticalMasterSource ??= source;
                    break;
                case HeroicWarriorGrant:
                    stats.HeroicWarriorSource ??= new LocalizedText("Héros du champ d’honneur", "Heroic Warrior");
                    break;
                case EmpoweredStrikesGrant:
                    stats.EmpoweredStrikesSource ??= source;
                    break;
                case EvasionGrant:
                    stats.EvasionSource ??= source;
                    break;
                case SelfRestorationGrant:
                    stats.SelfRestorationSource ??= source;
                    break;
                case HeightenedFocusGrant:
                    stats.HeightenedFocusSource ??= source;
                    break;
                case WholenessOfBodyGrant:
                    stats.WholenessOfBodySource ??= new LocalizedText("Plénitude physique", "Wholeness of Body");
                    break;
                case ReliableTalentGrant:
                    stats.ReliableTalentSource ??= source;
                    break;
                case RelentlessRageGrant:
                    stats.RelentlessRageSource ??= source;
                    break;
                case ImprovedBrutalStrikeGrant:
                    stats.ImprovedBrutalStrikeSource ??= source;
                    break;
                case PersistentRageGrant:
                    stats.PersistentRage = new LimitedUse(CharacterStats.PersistentRageId, source, 1);
                    break;
                case IntimidatingPresenceGrant:
                    stats.IntimidatingPresence = new LimitedUse(CharacterStats.IntimidatingPresenceId, source, 1);
                    break;
                case StudiedAttacksGrant:
                    stats.StudiedAttacksSource ??= source;
                    break;
                case FleetStepGrant:
                    stats.FleetStepSource ??= source;
                    break;
                case DeflectEnergyGrant:
                    stats.DeflectEnergySource ??= source;
                    break;
                case DisciplinedSurvivorGrant:
                    stats.DisciplinedSurvivorSource ??= source;
                    break;
                case PerfectFocusGrant:
                    stats.PerfectFocusSource ??= source;
                    break;
                case ImprovedCunningStrikeGrant:
                    stats.ImprovedCunningStrikeSource ??= source;
                    break;
                case DeviousStrikesGrant:
                    stats.DeviousStrikesSource ??= source;
                    break;
                case GreaterBrutalStrikeGrant:
                    stats.GreaterBrutalStrikeSource ??= source;
                    break;
                case IndomitableMightGrant:
                    stats.IndomitableMightSource ??= source;
                    break;
                case AbilityScoreFlatIncreaseGrant g:
                    foreach (var ability in g.Abilities)
                    {
                        int add = Math.Min(g.Amount, g.Maximum - Score(ability));
                        if (add <= 0)
                            continue;
                        AbilityIncreases[ability] = AbilityIncreases.GetValueOrDefault(ability) + add;
                        if (g.Maximum > AbilityScores.CharacterMaximum)
                            stats.AbilityMaximums[ability] = Math.Max(stats.AbilityMaximums.GetValueOrDefault(ability, AbilityScores.CharacterMaximum), g.Maximum);
                    }
                    break;
                case SurvivorGrant:
                    stats.SurvivorSource ??= source;
                    break;
                case QuiveringPalmGrant:
                    stats.QuiveringPalmSource ??= source;
                    break;
                case SuperiorDefenseGrant:
                    stats.SuperiorDefenseSource ??= source;
                    break;
                case ThiefsReflexesGrant:
                    stats.ThiefsReflexesSource ??= source;
                    break;
                case ElusiveGrant:
                    stats.ElusiveSource ??= source;
                    break;
                case StrokeOfLuckGrant:
                    stats.StrokeOfLuck = new LimitedUse(CharacterStats.StrokeOfLuckId, source, 1, ShortRestRecovery: 1);
                    break;
                case SneakAttackGrant:
                    stats.SneakAttack = new FeatureDice((ClassLevel + 1) / 2, source);
                    break;
                case SecondWindGrant g:
                    stats.SecondWind = new LimitedUse(CharacterStats.SecondWindId, source, g.UsesAt(ClassLevel), g.ShortRestRecovery);
                    break;
                case ActionSurgeGrant g:
                    stats.ActionSurge = new LimitedUse(CharacterStats.ActionSurgeId, source, g.Uses, g.Uses);
                    break;
                case TacticalMindGrant:
                    stats.TacticalMindSource ??= source;
                    break;
                case CunningActionGrant:
                    stats.CunningActionSource ??= source;
                    break;
                case ChannelDivinityGrant g:
                    stats.ChannelDivinity = new LimitedUse(CharacterStats.ChannelDivinityId, source, g.Uses, g.ShortRestRecovery);
                    stats.ChannelDivinityEffects.UnionWith(g.Effects ?? []);
                    break;
                case ImprovedCriticalGrant g:
                    stats.CriticalMinimum = Math.Min(stats.CriticalMinimum, g.Minimum);
                    break;
                case RemarkableAthleteGrant:
                    // Subclass features come from an option (the subclass): named after the feature.
                    stats.RemarkableAthleteSource ??= new LocalizedText("Athlète accompli", "Remarkable Athlete");
                    break;
                case SteadyAimGrant:
                    stats.SteadyAimSource ??= source;
                    break;
                case DiscipleOfLifeGrant:
                    stats.DiscipleOfLifeSource ??= new LocalizedText("Disciple de la Vie", "Disciple of Life");
                    break;
                case PreserveLifeGrant:
                    stats.PreserveLifeSource ??= new LocalizedText("Survivance", "Preserve Life");
                    break;
                case ElementalAffinityGrant g:
                    stats.ElementalAffinity = g.DamageType;
                    stats.Resistances.Add(g.DamageType);
                    break;
                case SculptSpellsGrant:
                    stats.SculptSpellsSource ??= new LocalizedText("Façonneur de sorts", "Sculpt Spells");
                    break;
                case EmpoweredEvocationGrant:
                    stats.EmpoweredEvocationSource ??= new LocalizedText("Évocation améliorée", "Empowered Evocation");
                    break;
                case SorceryIncarnateGrant:
                    stats.SorceryIncarnateSource ??= new LocalizedText("Sorcellerie incarnée", "Sorcery Incarnate");
                    break;
                case ArcaneApotheosisGrant:
                    stats.ArcaneApotheosisSource ??= new LocalizedText("Apothéose arcanique", "Arcane Apotheosis");
                    break;
                case PotentCantripGrant:
                    stats.PotentCantripSource ??= new LocalizedText("Sort mineur appuyé", "Potent Cantrip");
                    break;
                case ExtraAttackGrant { PactWeapon: true } pact:
                    stats.PactWeaponAttacks = Math.Max(stats.PactWeaponAttacks, pact.Attacks);
                    break;
                case ExtraAttackGrant g:
                    stats.AttacksPerAction = Math.Max(stats.AttacksPerAction, g.Attacks);
                    break;
                case TacticalShiftGrant:
                    stats.TacticalShiftSource ??= source;
                    break;
                case CunningStrikeGrant:
                    stats.CunningStrikeSource ??= source;
                    break;
                case UncannyDodgeGrant:
                    stats.UncannyDodgeSource ??= source;
                    break;
                case SearUndeadGrant:
                    stats.SearUndeadSource ??= source;
                    break;
                case MemorizeSpellGrant:
                    stats.MemorizeSpellSource ??= source;
                    break;
                case LevelUpReplacementGrant g:
                    var known = stats.LevelUpReplacement;
                    stats.LevelUpReplacement = new LevelUpReplacementGrant(g.Spells || known?.Spells == true, g.Cantrips || known?.Cantrips == true, g.Metamagic || known?.Metamagic == true);
                    break;
                case MartialArtsGrant g:
                    stats.MartialArtsDie = g.DieAt(ClassLevel);
                    stats.MartialArtsSource ??= source;
                    break;
                case FocusPointsGrant:
                    stats.Focus = new LimitedUse(CharacterStats.FocusId, new LocalizedText("Points de Credo", "Focus Points"), ClassLevel, ClassLevel);
                    break;
                case UncannyMetabolismGrant:
                    stats.UncannyMetabolism = new LimitedUse(CharacterStats.UncannyMetabolismId, source, 1);
                    break;
                case DeflectAttacksGrant:
                    stats.DeflectAttacksSource ??= source;
                    break;
                case StunningStrikeGrant:
                    stats.StunningStrikeSource ??= source;
                    break;
                case OpenHandTechniqueGrant:
                    stats.OpenHandSource ??= new LocalizedText("Technique de la Paume", "Open Hand Technique");
                    break;
                case WildShapeGrant g:
                    stats.WildShape = new LimitedUse(CharacterStats.WildShapeId, source, g.Uses, g.ShortRestRecovery);
                    break;
                case WildResurgenceGrant:
                    stats.WildResurgence = true;
                    break;
                case LandsAidGrant:
                    stats.LandsAidSource ??= new LocalizedText("Aval de la terre", "Land’s Aid");
                    break;
                case BardicInspirationGrant g:
                    stats.BardicInspirationDie = g.DieAt(ClassLevel);
                    stats.BardicInspirationSource ??= source;
                    break;
                case FontOfInspirationGrant:
                    stats.FontOfInspiration = true;
                    break;
                case JackOfAllTradesGrant:
                    stats.JackOfAllTradesSource ??= source;
                    break;
                case CuttingWordsGrant:
                    stats.CuttingWordsSource ??= new LocalizedText("Mots cinglants", "Cutting Words");
                    break;
                case CountercharmGrant:
                    stats.CountercharmSource ??= new LocalizedText("Contre-charme", "Countercharm");
                    break;
                case LifedrinkerGrant:
                    stats.LifedrinkerSource ??= new LocalizedText("Buveuse de vie", "Lifedrinker");
                    break;
                case DarkOnesOwnLuckGrant:
                    stats.DarkOnesOwnLuckSource ??= new LocalizedText("Chance du ténébreux", "Dark One’s Own Luck");
                    break;
                case PeerlessSkillGrant:
                    stats.PeerlessSkillSource ??= new LocalizedText("Compétence hors pair", "Peerless Skill");
                    break;
                case HurlThroughHellGrant:
                    stats.HurlThroughHell = new LimitedUse(CharacterStats.HurlThroughHellId, new LocalizedText("Traversée des enfers", "Hurl Through Hell"), 1);
                    break;
                case SuperiorInspirationGrant:
                    stats.SuperiorInspirationSource ??= new LocalizedText("Inspiration supérieure", "Superior Inspiration");
                    break;
                case AgonizingBlastGrant:
                    stats.AgonizingBlastSource ??= source;
                    break;
                case RepellingBlastGrant:
                    stats.RepellingBlastSource ??= source;
                    break;
                case EldritchMindGrant:
                    stats.EldritchMindSource ??= source;
                    break;
                case PactOfTheBladeGrant:
                    stats.PactOfTheBladeSource ??= source;
                    break;
                case DarkOnesBlessingGrant:
                    stats.DarkOnesBlessingSource ??= new LocalizedText("Bénédiction du ténébreux", "Dark One’s Blessing");
                    break;
                case InnateSorceryGrant g:
                    stats.InnateSorcery = new LimitedUse(CharacterStats.InnateSorceryId, source, g.Uses);
                    break;
                case SorceryPointsGrant:
                    stats.SorceryPoints = new LimitedUse(CharacterStats.SorceryPointsId, new LocalizedText("Points de Sorcellerie", "Sorcery Points"), ClassLevel);
                    break;
                case MetamagicGrant g:
                    // Level 10 offers the whole list again: an option already known is not a new one.
                    if (!stats.Metamagic.Add(g.Option))
                        errors.Add(new LocalizedText($"Option de Métamagie déjà connue : « {g.Option} ».", $"Metamagic option already known: \"{g.Option}\"."));
                    break;
                case SorcerousRestorationGrant:
                    stats.SorcerousRestoration = new LimitedUse(CharacterStats.SorcerousRestorationId, source, 1);
                    break;
                case ColossusSlayerGrant:
                    stats.ColossusSlayerSource ??= new LocalizedText("Goût du sang", "Colossus Slayer");
                    break;
                case AuraOfProtectionGrant:
                    stats.AuraOfProtectionSource ??= new LocalizedText("Aura de protection", "Aura of Protection");
                    break;
                case AuraImmunityGrant g:
                    stats.AuraImmunities[g.Condition] = g.Condition == Conditions.Condition.Charmed ? new LocalizedText("Aura de dévotion", "Aura of Devotion") : new LocalizedText("Aura de courage", "Aura of Courage");
                    break;
                case EscapeTheHordeGrant:
                    stats.EscapeTheHordeSource ??= new LocalizedText("Cauchemar de la horde", "Escape the Horde");
                    break;
                case MultiattackDefenseGrant:
                    stats.MultiattackDefenseSource ??= new LocalizedText("Défense contre les attaques multiples", "Multiattack Defense");
                    break;
                case TirelessGrant:
                    stats.TirelessSource ??= new LocalizedText("Infatigable", "Tireless");
                    break;
                case HordeBreakerGrant:
                    stats.HordeBreakerSource ??= new LocalizedText("Briseur de hordes", "Horde Breaker");
                    break;
                case RadiantStrikesGrant:
                    stats.RadiantStrikesSource ??= new LocalizedText("Frappes radiantes", "Radiant Strikes");
                    break;
                case RestoringTouchGrant:
                    stats.RestoringTouchSource ??= new LocalizedText("Toucher réparateur", "Restoring Touch");
                    break;
                case SmiteOfProtectionGrant:
                    stats.SmiteOfProtectionSource ??= new LocalizedText("Châtiment de protection", "Smite of Protection");
                    break;
                case SuperiorHuntersPreyGrant:
                    stats.SuperiorHuntersPreySource ??= new LocalizedText("Proie du chasseur supérieure", "Superior Hunter's Prey");
                    break;
                case RelentlessHunterGrant:
                    stats.RelentlessHunterSource ??= new LocalizedText("Chasseur implacable", "Relentless Hunter");
                    break;
                case NaturesVeilGrant:
                    stats.NaturesVeilSource ??= new LocalizedText("Voile de la nature", "Nature's Veil");
                    break;
                case SuperiorHuntersDefenseGrant:
                    stats.SuperiorHuntersDefenseSource ??= new LocalizedText("Défense de chasseur supérieure", "Superior Hunter's Defense");
                    break;
                case AuraExpansionGrant:
                    stats.AuraExpanded = true;
                    break;
                case HolyNimbusGrant:
                    stats.HolyNimbusSource ??= new LocalizedText("Nimbe sacré", "Holy Nimbus");
                    break;
                case PreciseHunterGrant:
                    stats.PreciseHunterSource ??= new LocalizedText("Chasseur précis", "Precise Hunter");
                    break;
                case FeralSensesGrant:
                    stats.FeralSensesSource ??= new LocalizedText("Sens sauvages", "Feral Senses");
                    break;
                case FoeSlayerGrant:
                    stats.FoeSlayerSource ??= new LocalizedText("Tueur implacable", "Foe Slayer");
                    break;
                case OverchannelGrant:
                    stats.OverchannelSource ??= new LocalizedText("Surcharge magique", "Overchannel");
                    break;
                case DragonWingsGrant:
                    stats.DragonWingsSource ??= new LocalizedText("Ailes de dragon", "Dragon Wings");
                    break;
                case ChannelDivinityEffectGrant g:
                    stats.ChannelDivinityEffects.Add(g.Effect);
                    break;
                case LayOnHandsGrant g:
                    stats.LayOnHands = new LimitedUse(CharacterStats.LayOnHandsId, source, g.PerLevel * ClassLevel);
                    break;
                case RageGrant g:
                    stats.Rage = new LimitedUse(CharacterStats.RageId, source, g.UsesAt(ClassLevel), g.ShortRestRecovery);
                    stats.RageDamage = g.DamageAt(ClassLevel);
                    break;
                case UnarmoredDefenseGrant g:
                    stats.UnarmoredDefense ??= (g, source);
                    break;
                case SaveAdvantageGrant { Always: true } g:
                    stats.AlwaysSaveAdvantages.TryAdd(g.Ability, source);
                    break;
                case SaveAdvantageGrant g:
                    stats.SaveAdvantages.TryAdd(g.Ability, source);
                    break;
                case AtLevelGrant g:
                    if (sheet.Level >= g.Level)
                        Process(g.Grants, source);
                    break;
                case BreathWeaponGrant g:
                    stats.BreathWeapon = new LimitedUse(CharacterStats.BreathWeaponId, new LocalizedText("Souffle", "Breath Weapon"), stats.ProficiencyBonus);
                    stats.BreathWeaponType = g.DamageType;
                    break;
                case GiantAncestryGrant g:
                    stats.GiantAncestry = new LimitedUse(CharacterStats.GiantAncestryId, source, stats.ProficiencyBonus);
                    stats.GiantBoon = g.Boon;
                    break;
                case LargeFormGrant:
                    stats.LargeForm = new LimitedUse(CharacterStats.LargeFormId, CharacterStats.LargeFormName, 1);
                    break;
                case EnlargeGrant:
                    stats.EnlargedBy ??= source;
                    break;
                case PowerfulBuildGrant:
                    stats.PowerfulBuildSource ??= source;
                    break;
                case AdrenalineRushGrant:
                    stats.AdrenalineRush = new LimitedUse(CharacterStats.AdrenalineRushId, source, stats.ProficiencyBonus, stats.ProficiencyBonus);
                    break;
                case BoonOfFateGrant:
                    // One use; a Short Rest regains it (so does a Long Rest, every LimitedUse's default) and so does rolling
                    // Initiative (Combat/Fight.cs's Setup, like Persistent Rage and Perfect Focus).
                    stats.BoonOfFate = new LimitedUse(CharacterStats.BoonOfFateId, source, 1, ShortRestRecovery: 1);
                    break;
                case ArmorClassBonusGrant g:
                    stats.ArmorClassBonuses.Add(new D20Modifier(source, g.Bonus));
                    break;
                case SavingThrowBonusGrant g:
                    stats.SavingThrowBonuses.Add(new D20Modifier(source, g.Bonus));
                    break;
                case AbilityCheckBonusGrant g:
                    stats.AbilityCheckBonuses.Add(new D20Modifier(source, g.Bonus));
                    break;
                case AbilityScoreMinimumGrant g:
                    stats.AbilityMinimums[g.Ability] = Math.Max(stats.AbilityMinimums.GetValueOrDefault(g.Ability), g.Score);
                    break;
                case SkillAdvantageGrant g:
                    stats.SkillAdvantages.TryAdd(g.Skill, source);
                    break;
                case InitiativeAdvantageGrant:
                    stats.InitiativeAdvantageSource ??= source;
                    break;
                case RangedWeaponDamageBonusGrant g:
                    stats.RangedWeaponDamageBonus = Math.Max(stats.RangedWeaponDamageBonus, g.Bonus);
                    break;
                case SwimSpeedGrant g:
                    SwimSpeeds.Add(g.Feet);
                    break;
                case ClimbSpeedGrant g:
                    ClimbSpeeds.Add(g.Feet);
                    break;
                case FlySpeedGrant g:
                    FlySpeeds.Add(g.Feet);
                    break;
                case FreedomOfMovementGrant:
                    stats.FreedomOfMovementSource ??= source;
                    break;
                case BreathingGrant { Anywhere: true }:
                    stats.BreathAnywhereSource ??= source;
                    stats.WaterBreathingSource ??= source;
                    break;
                case BreathingGrant:
                    stats.WaterBreathingSource ??= source;
                    break;
                case MinimumSpeedGrant g:
                    MinimumSpeed = Math.Max(MinimumSpeed ?? 0, g.Feet);
                    break;
                case SpellDamageImmunityGrant g:
                    stats.SpellDamageImmunities.Add(g.Spell);
                    break;
                case MissileSnaringGrant:
                    stats.MissileSnaringSource ??= source;
                    break;
                case DeathSaveMinimumGrant g:
                    if (stats.DeathSaveMinimum is not { } current || current.Minimum < g.Minimum)
                        stats.DeathSaveMinimum = (g.Minimum, source);
                    break;
                case DoubleHitDieHealingGrant:
                    stats.DoubleHitDieHealingSource ??= source;
                    break;
                case RelentlessEnduranceGrant:
                    stats.RelentlessEndurance = new LimitedUse(CharacterStats.RelentlessEnduranceId, source, 1);
                    break;
                case RecklessAttackGrant:
                    stats.RecklessAttackSource ??= source;
                    break;
                case SpeedBonusGrant g:
                    SpeedBonuses.Add(g);
                    break;
                case FrenzyGrant:
                    stats.FrenzySource ??= new LocalizedText("Frénésie", "Frenzy");
                    break;
                case BlessedHealerGrant:
                    stats.BlessedHealerSource ??= new LocalizedText("Guérisseur béni", "Blessed Healer");
                    break;
                case DivineStrikeGrant:
                    stats.DivineStrikeSource ??= new LocalizedText("Impact divin", "Divine Strike");
                    break;
                case PrimalStrikeGrant:
                    stats.PrimalStrikeSource ??= new LocalizedText("Attaques primitives", "Primal Strike");
                    break;
                case PotentSpellcastingGrant g:
                    stats.PotentSpellcastingLists.Add(g.List);
                    break;
                case ConditionImmunityGrant g:
                    stats.ConditionImmunities.Add(g.Condition);
                    break;
                case DivineInterventionGrant:
                    stats.FreeCasts.Add(new LimitedUse(CharacterStats.DivineInterventionId, source, 1));
                    break;
                case NaturalRecoveryGrant:
                    stats.FreeCasts.Add(new LimitedUse(CharacterStats.NaturalRecoverySlotsId, source, 1));
                    break;
                case ImprovedBlessedStrikesGrant:
                    stats.ImprovedBlessedStrikesSource ??= new LocalizedText("Impacts bénis améliorés", "Improved Blessed Strikes");
                    break;
                case ImprovedElementalFuryGrant:
                    stats.ImprovedElementalFurySource ??= new LocalizedText("Fureur élémentaire améliorée", "Improved Elemental Fury");
                    break;
                case NaturesSanctuaryGrant:
                    stats.NaturesSanctuarySource ??= new LocalizedText("Sanctuaire de dame Nature", "Nature's Sanctuary");
                    break;
                case SupremeHealingGrant:
                    stats.SupremeHealingSource ??= new LocalizedText("Guérison suprême", "Supreme Healing");
                    break;
                case EvergreenWildShapeGrant:
                    stats.EvergreenWildShapeSource ??= new LocalizedText("Forme sauvage immarcescible", "Evergreen Wild Shape");
                    break;
                case BeastSpellsGrant:
                    stats.BeastSpellsSource ??= new LocalizedText("Incantation animale", "Beast Spells");
                    break;
                case NatureMagicianGrant:
                    stats.FreeCasts.Add(new LimitedUse(CharacterStats.NatureMagicianId, new LocalizedText("Mage de dame Nature", "Nature Magician"), 1));
                    break;
                case AlwaysPreparedSpellsGrant g:
                    // Added once every other spell is known: a spell already prepared is not added twice.
                    _alwaysPrepared.Add((g, source, ClassLevel));
                    break;
                case SpellcastingGrant g:
                    stats.SpellcastingAbilities[g.List] = g.Ability;
                    // The slots once every class is walked: a single class's table, else the Multiclass Spellcaster table.
                    _spellcasting.Add((g, ClassLevel));
                    break;
                case RitualAdeptGrant:
                    stats.RitualAdept = true;
                    break;
                case ArcaneRecoveryGrant:
                    stats.ArcaneRecovery = new LimitedUse(CharacterStats.ArcaneRecoveryId, source, 1);
                    break;
                case KnownSpellGrant g:
                    // The ability may be chosen later in the walk: resolved in Finish().
                    _knownSpells.Add((g, source));
                    break;
                case SpellChoiceGrant:
                    // Depends on the class spellcasting, ability choices and other spell choices: resolved in Finish().
                    _deferred.Add(((ChoiceGrant)grant, source));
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
                    throw new NotSupportedException($"Unsupported grant kind: {grant.GetType().Name}.");
            }
        }

        private void Error(ChoiceGrant grant, LocalizedText source, Func<Language, string> french, Func<Language, string> english) =>
            errors.Add(LocalizedText.Create(l => $"{grant.Prompt[l]} ({source[l]}) {l.Pick(":", "—")} {(l == Language.English ? english(l) : french(l))}."));

        private void ApplyChoice(ChoiceGrant grant, IReadOnlyList<string> selection, LocalizedText source)
        {
            // Ability score increases list one ability per point: the same one twice is +2.
            if (selection.Count != grant.Count || (grant is not AbilityScoreIncreaseChoiceGrant && selection.Distinct().Count() != selection.Count))
            {
                Error(grant, source,
                    _ => $"{grant.Count} choix distinct(s) attendu(s), {selection.Count} fourni(s)",
                    _ => $"{grant.Count} distinct choice(s) expected, {selection.Count} given");
                return;
            }

            switch (grant)
            {
                case SkillChoiceGrant g:
                    foreach (var id in selection)
                    {
                        if (!Enum.TryParse<Skill>(id, out var skill) || (g.From.Count > 0 && !g.From.Contains(skill)))
                            Error(g, source, _ => $"compétence non autorisée « {id} »", _ => $"skill not allowed \"{id}\"");
                        else
                            AddSkill(skill, source, fromChoice: true);
                    }
                    break;

                case FeatChoiceGrant g:
                    if (!catalog.Feats.TryGetValue(selection[0], out var feat) || !g.AllowedCategories.Contains(feat.Category))
                        Error(g, source, _ => $"don non autorisé « {selection[0]} »", _ => $"feat not allowed \"{selection[0]}\"");
                    else if (!Qualifies(feat))
                        Error(g, source, l => $"conditions du don {feat.Name[l]} non remplies", l => $"prerequisites of the {feat.Name[l]} feat not met");
                    else
                        ProcessFeat(feat.Id, source, g.Scoped ? g.ChoiceId + "/" : null);
                    break;

                case WildShapeFormsChoiceGrant g:
                    foreach (var id in selection)
                    {
                        if (!WildShapeOffers(g, id))
                            Error(g, source, _ => $"forme non autorisée « {id} »", _ => $"form not allowed \"{id}\"");
                        else
                            stats.WildShapeForms.Add(id);
                    }
                    break;

                case AbilityScoreIncreaseChoiceGrant g:
                    foreach (var id in selection)
                    {
                        if (!Enum.TryParse<Ability>(id, out var ability) || !g.Abilities.Contains(ability))
                            Error(g, source, _ => $"caractéristique non autorisée « {id} »", _ => $"ability not allowed \"{id}\"");
                        else if (Score(ability) >= g.Maximum)
                            Error(g, source, l => $"{RulesText.Name(ability)[l]} ne peut pas dépasser {g.Maximum}", l => $"{RulesText.Name(ability)[l]} cannot go above {g.Maximum}");
                        else
                        {
                            AbilityIncreases[ability] = AbilityIncreases.GetValueOrDefault(ability) + 1;
                            // An Epic Boon feat (Maximum 30) raises this ability's cap for ResolveAbilityScores's final check.
                            if (g.Maximum > AbilityScores.CharacterMaximum)
                                stats.AbilityMaximums[ability] = Math.Max(stats.AbilityMaximums.GetValueOrDefault(ability, AbilityScores.CharacterMaximum), g.Maximum);
                            // Boon of Irresistible Offense: remembers which ability for Overwhelming Strike's extra damage.
                            if (g.ForOverwhelmingStrike)
                                stats.IrresistibleOffenseAbility = ability;
                        }
                    }
                    break;

                case OptionChoiceGrant g:
                    foreach (var id in selection)
                    {
                        var option = g.Options.FirstOrDefault(o => o.Id == id);
                        if (option is null)
                        {
                            Error(g, source, _ => $"option inconnue « {id} »", _ => $"unknown option \"{id}\"");
                            continue;
                        }
                        if (option.Description is not null)
                            stats.Features.Add(new FeatureEntry(option.Name, option.Description, source));
                        Process(option.Grants, option.Name);
                        foreach (var later in option.Features.Where(f => f.Level <= ClassLevel))
                        {
                            stats.Features.Add(new FeatureEntry(later.Feature.Name, later.Feature.Description, option.Name));
                            Process(later.Feature.Grants, later.Feature.Name);
                        }
                    }
                    break;

                case LanguageChoiceGrant g:
                    foreach (var id in selection)
                    {
                        if (!catalog.Languages.TryGetValue(id, out var language) || (g.StandardOnly && language.Rare))
                            Error(g, source, _ => $"langue non autorisée « {id} »", _ => $"language not allowed \"{id}\"");
                        else
                            AddLanguage(id, source, fromChoice: true);
                    }
                    break;

                case ExpertiseChoiceGrant g:
                    foreach (var id in selection)
                    {
                        if (!Enum.TryParse<Skill>(id, out var skill) || !stats.SkillProficiencies.Contains(skill) || (g.From is { } from && !from.Contains(skill)))
                            Error(g, source, _ => $"l'Expertise exige la maîtrise de la compétence « {id} »", _ => $"Expertise requires proficiency in the skill \"{id}\"");
                        else if (!stats.Expertise.Add(skill))
                            Error(g, source, l => $"Expertise déjà acquise en {RulesText.Name(skill)[l]}", l => $"Expertise already gained in {RulesText.Name(skill)[l]}");
                    }
                    break;

                case SpellcastingAbilityChoiceGrant g:
                    if (!Enum.TryParse<Ability>(selection[0], out var chosen) || !g.From.Contains(chosen))
                        Error(g, source, _ => $"caractéristique non autorisée « {selection[0]} »", _ => $"ability not allowed \"{selection[0]}\"");
                    else
                        _abilityChoices[g.ChoiceId] = chosen;
                    break;

                case SpellChoiceGrant g:
                {
                    var ability = g.Ability ?? SpellAbility(g.List, g.AbilityChoiceId, g, source);
                    var allowed = g.FromChoice is { } from ? sheet.Choices.GetValueOrDefault(from) ?? []
                        : g.FromSpellbook ? stats.Spellbook.Select(s => s.Id).ToList()
                        : null;
                    foreach (var id in selection)
                    {
                        bool replaced = sheet.ReplacedSpells.Contains(id);
                        // A spell swapped in on a level-up may be of any level the class can cast (list and cantrip-ness stay).
                        if (!catalog.Spells.TryGetValue(id, out var spell)
                            || !(g.Offers(spell) || (replaced && g.List.Split('|').Any(spell.Lists.Contains) && (spell.Level == 0) == (g.Level == 0 && !g.UpToLevel)))
                            || (!replaced && allowed is not null && !allowed.Contains(id)))
                        {
                            Error(g, source, _ => $"sort non autorisé « {id} »", _ => $"spell not allowed \"{id}\"");
                            continue;
                        }
                        if (g.Spellbook)
                        {
                            stats.Spellbook.Add(spell);
                            continue;
                        }
                        AddSpell(spell, ability, source, fromChoice: true, g.FreeCast, atWill: g.AtWill, shortRestRecovery: g.FreeCastShortRest ? 1 : 0);
                    }
                    break;
                }

                case WeaponMasteryChoiceGrant g:
                    foreach (var id in selection)
                    {
                        if (!catalog.Items.TryGetValue(id, out var item) || item is not WeaponDefinition weapon || !g.Offers(weapon) || !stats.IsProficientWith(weapon))
                            Error(g, source, _ => $"arme non autorisée « {id} »", _ => $"weapon not allowed \"{id}\"");
                        else
                            stats.WeaponMasteries.Add(id);
                    }
                    break;
            }
        }

        /// <summary>The ability of spells chosen through a grant: an ability choice, else the class spellcasting of the list.</summary>
        private Ability SpellAbility(string list, string? abilityChoiceId, ChoiceGrant grant, LocalizedText source)
        {
            if (abilityChoiceId is not null)
                return _abilityChoices.GetValueOrDefault(abilityChoiceId, Ability.Intelligence); // pending choice: placeholder
            if (stats.SpellcastingAbilities.TryGetValue(list, out var ability))
                return ability;
            Error(grant, source, _ => $"aucune incantation de la liste « {list} »", _ => $"no spellcasting for the \"{list}\" list");
            return Ability.Intelligence;
        }

        private void AddSpell(SpellDefinition spell, Ability ability, LocalizedText source, bool fromChoice, bool freeCast, int freeCasts = 1, bool atWill = false, string? pool = null, int shortRestRecovery = 0)
        {
            string? freeCastId = null;
            // Spells sharing one free cast (Natural Recovery: one of the circle spells, once per Long Rest).
            if (pool is not null && !spell.IsCantrip)
            {
                freeCastId = CharacterStats.FreeCastIdOf(pool);
                if (stats.FreeCasts.All(f => f.Id != freeCastId))
                    stats.FreeCasts.Add(new LimitedUse(freeCastId, LocalizedText.Create(l => l.Pick("Sort de cercle sans emplacement", "Circle spell without a slot")), 1));
            }
            else
            if (freeCast && !spell.IsCantrip && freeCasts > 0)
            {
                freeCastId = CharacterStats.FreeCastIdOf(spell.Id);
                // Wizard Signature Spells: the use also comes back on a Short Rest (shortRestRecovery = freeCasts).
                stats.FreeCasts.Add(new LimitedUse(freeCastId, LocalizedText.Create(l => l.Pick($"{spell.Name[l]} sans emplacement", $"{spell.Name[l]} without a slot")), freeCasts, shortRestRecovery));
            }
            stats.Spells.Add(new CharacterSpell(spell, ability, source, freeCastId, atWill));
            Sources(_spellSources, spell.Id).Add((source, fromChoice));
        }

        private void AddSkill(Skill skill, LocalizedText source, bool fromChoice)
        {
            stats.SkillProficiencies.Add(skill);
            Sources(_skillSources, skill).Add((source, fromChoice));
        }

        private void AddLanguage(string language, LocalizedText source, bool fromChoice)
        {
            if (!catalog.Languages.ContainsKey(language))
                errors.Add(LocalizedText.Create(l => l.Pick($"Langue inconnue : « {language} » ({source[l]}).", $"Unknown language: \"{language}\" ({source[l]}).")));
            stats.Languages.Add(language);
            Sources(_languageSources, language).Add((source, fromChoice));
        }

        private static List<(LocalizedText, bool)> Sources<TKey>(Dictionary<TKey, List<(LocalizedText, bool)>> map, TKey key) where TKey : notnull
        {
            if (!map.TryGetValue(key, out var list))
                map[key] = list = [];
            return list;
        }

        private void AddSlots(IReadOnlyList<int> slotCounts, bool shortRest)
        {
            for (int level = 1; level <= slotCounts.Count; level++)
            {
                int lvl = level;
                var slots = new LimitedUse(CharacterStats.SpellSlotId(level),
                    LocalizedText.Create(l => l.Pick($"Emplacements de sorts du niveau {lvl}", $"Level {lvl} spell slots")), slotCounts[level - 1],
                    shortRest ? slotCounts[level - 1] : 0);
                if (stats.SpellSlots.Count >= level)
                    stats.SpellSlots[level - 1] = slots with
                    {
                        Maximum = stats.SpellSlots[level - 1].Maximum + slots.Maximum,
                        ShortRestRecovery = stats.SpellSlots[level - 1].ShortRestRecovery + slots.ShortRestRecovery,
                    };
                else
                    stats.SpellSlots.Add(slots);
            }
        }

        /// <summary>Resolves deferred choices, reports duplicates, and builds the pending choice list with valid options.</summary>
        public void Finish()
        {
            var regular = _spellcasting.Where(s => !s.Grant.ShortRest).ToList();
            if (regular.Count == 1)
                AddSlots(regular[0].Grant.SlotsAt(regular[0].ClassLevel), shortRest: false);
            else if (regular.Count > 1)
                AddSlots(SpellcastingGrant.MulticlassSlots[Math.Clamp(regular.Sum(s => s.Grant.CasterLevels(s.ClassLevel)), 1, 20) - 1], shortRest: false);
            // Pact Magic stays apart: its slots are regained on a Short Rest (counted on the slots of the same level).
            foreach (var (pact, level) in _spellcasting.Where(s => s.Grant.ShortRest))
                AddSlots(pact.SlotsAt(level), shortRest: true);

            foreach (var (grant, source) in _knownSpells)
            {
                if (!catalog.Spells.TryGetValue(grant.Spell, out var spell))
                {
                    errors.Add(LocalizedText.Create(l => l.Pick($"Sort inconnu : « {grant.Spell} » ({source[l]}).", $"Unknown spell: \"{grant.Spell}\" ({source[l]}).")));
                    continue;
                }
                // A spell of a species trait known already (prepared by a class): its free casts are not given twice.
                if (stats.Spells.Any(s => s.Spell == spell))
                    continue;
                AddSpell(spell, _abilityChoices.GetValueOrDefault(grant.AbilityChoiceId, Ability.Intelligence), source, fromChoice: false,
                    freeCast: grant.FreeCast || grant.ProficiencyUses, freeCasts: grant.ProficiencyUses ? stats.ProficiencyBonus : 1);
            }

            // Spell choices last: they need the class spellcasting and the ability choices.
            // Spells prepared from the whole spellbook: after every spellbook choice.
            foreach (var (grant, source) in _deferred.OrderBy(d => d.Grant is SpellChoiceGrant { FromSpellbook: true } ? 2 : d.Grant is SpellChoiceGrant ? 1 : 0))
            {
                if (sheet.Choices.TryGetValue(grant.ChoiceId, out var selection))
                    ApplyChoice(grant, selection, source);
                else
                    _unresolved.Add((grant, source));
            }

            foreach (var (grant, source, classLevel) in _alwaysPrepared.Where(p => p.ClassLevel >= p.Grant.Level))
                foreach (var id in grant.Spells)
                {
                    if (!catalog.Spells.TryGetValue(id, out var spell))
                        errors.Add(LocalizedText.Create(l => l.Pick($"Sort inconnu : « {id} » ({source[l]}).", $"Unknown spell: \"{id}\" ({source[l]}).")));
                    else if (grant.AtWill && stats.Spells.FindIndex(s => s.Spell == spell) is var index and >= 0)
                        stats.Spells[index] = stats.Spells[index] with { AtWill = true };
                    // Dragon Companion (Draconic Sorcery level 18): Summon Dragon, already always prepared since level 9,
                    // gains a free cast (no slot) once per Long Rest.
                    else if (grant.FreeCastsAt(classLevel) is > 0 and var upgradeCasts && stats.Spells.FindIndex(s => s.Spell == spell) is var freeIndex and >= 0
                        && stats.Spells[freeIndex].FreeCastId is null)
                    {
                        string freeCastId = CharacterStats.FreeCastIdOf(spell.Id);
                        stats.FreeCasts.Add(new LimitedUse(freeCastId, LocalizedText.Create(l => l.Pick($"{spell.Name[l]} sans emplacement", $"{spell.Name[l]} without a slot")), upgradeCasts));
                        stats.Spells[freeIndex] = stats.Spells[freeIndex] with { FreeCastId = freeCastId };
                    }
                    else if (!stats.Spells.Any(s => s.Spell == spell))
                        AddSpell(spell, stats.SpellcastingAbilities.GetValueOrDefault(grant.List, Ability.Wisdom), source, fromChoice: false,
                            freeCast: grant.FreeCastsAt(classLevel) > 0, freeCasts: grant.FreeCastsAt(classLevel), atWill: grant.AtWill,
                            pool: grant.FreeCastPool is not null && classLevel >= grant.FreeCastFromLevel ? grant.FreeCastPool : null);
                }

            ReportDuplicates(_skillSources, RulesText.Name, new("La compétence", "Skill"));
            ReportDuplicates(_languageSources, l => catalog.Languages.TryGetValue(l, out var def) ? def.Name : LocalizedText.Invariant(l), new("La langue", "Language"));

            ReportDuplicates(_spellSources, s => catalog.Spells.TryGetValue(s, out var def) ? def.Name : LocalizedText.Invariant(s), new("Le sort", "Spell"));

            foreach (var (grant, source) in _unresolved)
            {
                // Spells prepared from the spellbook are chosen once the spellbook is.
                if (grant is SpellChoiceGrant { FromChoice: { } from } && !sheet.Choices.ContainsKey(from))
                    continue;
                if (grant is SpellChoiceGrant { FromSpellbook: true } && _unresolved.Any(u => u.Item1 is SpellChoiceGrant { Spellbook: true }))
                    continue;
                Pending.Add(ToPending(grant, source));
            }
        }

        private void ReportDuplicates<TKey>(Dictionary<TKey, List<(LocalizedText Source, bool FromChoice)>> map, Func<TKey, LocalizedText> name, LocalizedText label) where TKey : notnull
        {
            foreach (var (key, sources) in map)
            {
                if (sources.Count > 1 && sources.Any(s => s.FromChoice))
                    errors.Add(LocalizedText.Create(l => l.Pick(
                        $"{label[l]} {name(key)[l]} est obtenue plusieurs fois ({string.Join(", ", sources.Select(s => s.Source[l]))}) : choisissez-en une autre.",
                        $"{label[l]} {name(key)[l]} is gained more than once ({string.Join(", ", sources.Select(s => s.Source[l]))}): choose another one.")));
            }
        }

        private PendingChoice ToPending(ChoiceGrant grant, LocalizedText source)
        {
            if (grant is SpellChoiceGrant spells)
                return new PendingChoice(grant.ChoiceId, PendingChoiceKind.Spells, grant.Prompt, grant.Count, SpellOptions(spells), source);
            (PendingChoiceKind kind, IEnumerable<ChoiceOptionView> options) = grant switch
            {
                SkillChoiceGrant g => (PendingChoiceKind.Skills,
                    (g.From.Count > 0 ? g.From : Skills.All)
                        .Where(s => !stats.SkillProficiencies.Contains(s))
                        .Select(s => new ChoiceOptionView(s.ToString(), RulesText.Name(s)))),
                ExpertiseChoiceGrant g => (PendingChoiceKind.Expertise,
                    stats.SkillProficiencies.Where(s => !stats.Expertise.Contains(s) && (g.From is null || g.From.Contains(s))).Order()
                        .Select(s => new ChoiceOptionView(s.ToString(), RulesText.Name(s)))),
                FeatChoiceGrant g => (PendingChoiceKind.Feat,
                    catalog.Feats.Values
                        .Where(f => g.AllowedCategories.Contains(f.Category) && (f.Repeatable || !stats.Feats.Contains(f.Id)) && Qualifies(f))
                        .Select(f => new ChoiceOptionView(f.Id, f.Name, f.Description))),
                OptionChoiceGrant g => (PendingChoiceKind.Option,
                    g.Options.Select(o => new ChoiceOptionView(o.Id, o.Name, o.Description))),
                LanguageChoiceGrant g => (PendingChoiceKind.Languages,
                    catalog.Languages.Values
                        .Where(l => (!g.StandardOnly || !l.Rare) && !stats.Languages.Contains(l.Id))
                        .Select(l => new ChoiceOptionView(l.Id, l.Name))),
                WeaponMasteryChoiceGrant g => (PendingChoiceKind.WeaponMastery,
                    catalog.ItemsOf<WeaponDefinition>()
                        .Where(w => g.Offers(w) && stats.IsProficientWith(w) && !stats.WeaponMasteries.Contains(w.Id))
                        .Select(w => new ChoiceOptionView(w.Id, w.Name, RulesText.Name(w.Mastery!.Value)))),
                WildShapeFormsChoiceGrant g => (PendingChoiceKind.WildShapeForms,
                    catalog.Monsters.Values.Where(m => WildShapeOffers(g, m.Id) && !stats.WildShapeForms.Contains(m.Id))
                        .Select(m => new ChoiceOptionView(m.Id, m.Name, LocalizedText.Create(l => l.Pick($"FP {m.ChallengeRating}, CA {m.ArmorClass}, Vitesse {RulesText.Distance(m.Speed, l)}",
                            $"CR {m.ChallengeRating}, AC {m.ArmorClass}, Speed {RulesText.Distance(m.Speed, l)}"))))),
                AbilityScoreIncreaseChoiceGrant g => (PendingChoiceKind.AbilityScoreIncrease,
                    g.Abilities.Where(a => Score(a) < g.Maximum)
                        .Select(a => new ChoiceOptionView(a.ToString(), RulesText.Name(a), LocalizedText.Invariant(Score(a).ToString())))),
                SpellcastingAbilityChoiceGrant g => (PendingChoiceKind.SpellcastingAbility,
                    g.From.Select(a => new ChoiceOptionView(a.ToString(), RulesText.Name(a)))),
                _ => throw new NotSupportedException(grant.GetType().Name),
            };
            return new PendingChoice(grant.ChoiceId, kind, grant.Prompt, grant.Count, options.ToList(), source);
        }

        /// <summary>
        /// The spells a choice offers, listed when they are read: a character raised by several levels at once has dozens of
        /// these choices among the whole catalog, evaluated again after each answer, and only one of them is looked at.
        /// </summary>
        private LazyOptions SpellOptions(SpellChoiceGrant grant)
        {
            HashSet<string> spellbook = [.. stats.Spellbook.Select(s => s.Id)];
            HashSet<string> known = grant.Spellbook ? spellbook : [.. stats.Spells.Select(s => s.Spell.Id)];
            var among = grant.FromChoice is { } from ? sheet.Choices.GetValueOrDefault(from) ?? [] : null;
            return new LazyOptions(() => [.. catalog.Spells.Values
                .Where(s => grant.Offers(s) && among?.Contains(s.Id) != false && (!grant.FromSpellbook || spellbook.Contains(s.Id)) && !known.Contains(s.Id))
                .OrderBy(s => s.Level).ThenBy(s => s.Name.English, StringComparer.Ordinal)
                .Select(s => new ChoiceOptionView(s.Id, s.Name, SpellText.Summary(s)))]);
        }
    }
}
