using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// The SRD content as the player browses it (<see cref="IGameRules.Glossary"/>): the classes, the spells and the monsters of
/// the catalog, in the official terms of each language. Built from the definitions only; the stat blocks' actions are
/// written from their figures (the content keeps no text for them).
/// </summary>
public sealed partial class Srd521Glossary(RulesCatalog catalog)
{
    public const string Classes = "classes";
    public const string Spells = "spells";
    public const string Monsters = "monsters";

    private static LocalizedText L(string fr, string en) => new(fr, en);

    /// <summary>The monsters listed: the SRD's stat blocks, not those the summoning spells create.</summary>
    private IEnumerable<MonsterDefinition> ListedMonsters => catalog.Monsters.Values.Where(m => !m.Summoned);

    public IReadOnlyList<GlossaryCategory> Categories() =>
    [
        new(Classes, L("Classes", "Classes"), [.. catalog.Classes.Values.OrderBy(c => c.Name.French, StringComparer.Ordinal).Select(ClassEntry)]),
        new(Spells, L("Sorts", "Spells"), [.. catalog.Spells.Values.OrderBy(s => s.Level).ThenBy(s => s.Id, StringComparer.Ordinal).Select(SpellEntry)]),
        new(Monsters, L("Monstres", "Monsters"), [.. ListedMonsters.OrderBy(m => ChallengeRatings.Value(m.ChallengeRating)).ThenBy(m => m.Id, StringComparer.Ordinal).Select(MonsterEntry)]),
        new(Items, L("Objets", "Items"), [.. ListedItems.Select(ItemEntry)]),
        new(Feats, L("Dons", "Feats"), [.. catalog.Feats.Values.OrderBy(f => f.Category).ThenBy(f => f.Name.French, StringComparer.Ordinal).Select(FeatEntry)]),
        new(Species, L("Espèces", "Species"), [.. catalog.Species.Values.OrderBy(s => s.Name.French, StringComparer.Ordinal).Select(SpeciesEntry)]),
        new(Backgrounds, L("Historiques", "Backgrounds"), [.. catalog.Backgrounds.Values.OrderBy(b => b.Name.French, StringComparer.Ordinal).Select(BackgroundEntry)]),
        new(Rules, L("Règles", "Rules"), [.. catalog.Rules.Values.OrderBy(r => r.Name.French, StringComparer.Ordinal).Select(RuleEntry)]),
    ];

    public GlossaryArticle? Article(string category, string id) => category switch
    {
        Classes => catalog.Classes.TryGetValue(id, out var c) ? ClassArticle(c) : null,
        Spells => catalog.Spells.TryGetValue(id, out var s) ? SpellArticle(s) : null,
        Monsters => catalog.Monsters.TryGetValue(id, out var m) && !m.Summoned ? MonsterArticle(m) : null,
        Items => catalog.Items.TryGetValue(id, out var i) && i.Use is not ScrollItemUse ? ItemArticle(i) : null,
        Feats => catalog.Feats.TryGetValue(id, out var f) ? FeatArticle(f) : null,
        Species => catalog.Species.TryGetValue(id, out var sp) ? SpeciesArticle(sp) : null,
        Backgrounds => catalog.Backgrounds.TryGetValue(id, out var b) ? BackgroundArticle(b) : null,
        Rules => catalog.Rules.TryGetValue(id, out var r) ? RuleArticle(r) : null,
        _ => null,
    };

    // --- Classes ---

    private static LocalizedText PrimaryAbilities(ClassDefinition c) => LocalizedText.Create(l =>
        string.Join(c.PrimaryAbilitiesAny ? l.Pick(" ou ", " or ") : l.Pick(" et ", " and "), c.PrimaryAbilities.Select(a => RulesText.Name(a)[l])));

    private static GlossaryEntry ClassEntry(ClassDefinition c) =>
        new(c.Id, c.Name, LocalizedText.Create(l => l.Pick($"Dé de vie d{c.HitDie}, ", $"Hit Die d{c.HitDie}, ") + PrimaryAbilities(c)[l]));

    private static GlossaryArticle ClassArticle(ClassDefinition c) => new(
        c.Name,
        L("Classe", "Class"),
        [
            new(L("Dé de vie", "Hit Die"), LocalizedText.Invariant($"d{c.HitDie}")),
            new(L("Caractéristique principale", "Primary Ability"), PrimaryAbilities(c)),
            new(L("Niveau maximal", "Highest level"), LocalizedText.Invariant(c.MaxLevel.ToString())),
        ],
        c.Description,
        [
            new(L("Aptitudes de classe", "Class Features"), [.. c.Features.OrderBy(f => f.Level).Select(f => Feature(f.Level, f.Feature.Name, f.Feature.Description))]),
            .. Subclasses(c),
        ]);

    private static GlossaryItem Feature(int level, LocalizedText name, LocalizedText text) =>
        new(LocalizedText.Create(l => l.Pick($"Niveau {level} : ", $"Level {level}: ") + name[l]), text);

    /// <summary>The subclass options of the class (those carrying features of later levels), each with its features by level.</summary>
    private static IEnumerable<GlossarySection> Subclasses(ClassDefinition c) =>
        from feature in c.Features.OrderBy(f => f.Level)
        from grant in feature.Feature.Grants.OfType<OptionChoiceGrant>()
        from option in grant.Options
        where option.Features.Count > 0
        select new GlossarySection(
            LocalizedText.Create(l => l.Pick($"Sous-classe : {option.Name[l]}", $"Subclass: {option.Name[l]}")),
            [
                .. option.Description is { } description ? [Feature(feature.Level, option.Name, description)] : Array.Empty<GlossaryItem>(),
                .. option.Features.OrderBy(f => f.Level).Select(f => Feature(f.Level, f.Feature.Name, f.Feature.Description)),
            ]);

    // --- Spells ---

    private IReadOnlyList<LocalizedText> SpellLists(SpellDefinition spell) =>
        [.. spell.Lists.Select(id => catalog.Classes.TryGetValue(id, out var c) ? c.Name : LocalizedText.Invariant(id))];

    private static LocalizedText SpellGroup(SpellDefinition spell) => spell.IsCantrip
        ? L("Sorts mineurs", "Cantrips")
        : LocalizedText.Create(l => l.Pick($"Niveau {spell.Level}", $"Level {spell.Level}"));

    private GlossaryEntry SpellEntry(SpellDefinition spell) => new(spell.Id, spell.Name, LocalizedText.Create(l =>
        SpellText.Kind(spell)[l]
        + (spell.Concentration ? l.Pick(", concentration", ", Concentration") : "")
        + (spell.Ritual ? l.Pick(", rituel", ", Ritual") : "")), SpellGroup(spell), SpellLists(spell));

    private GlossaryArticle SpellArticle(SpellDefinition spell) => new(
        spell.Name,
        SpellText.Kind(spell),
        [
            new(L("Temps d’incantation", "Casting Time"), LocalizedText.Create(l => SpellText.Name(spell.CastingTime)[l] + (spell.Ritual ? l.Pick(" ou rituel", " or Ritual") : ""))),
            new(L("Portée", "Range"), SpellText.Range(spell)),
            new(L("Composantes", "Components"), LocalizedText.Invariant(spell.Components), spell.Material),
            new(L("Durée", "Duration"), spell.Duration),
            new(L("Listes de sorts", "Spell Lists"), LocalizedText.Create(l => string.Join(", ", SpellLists(spell).Select(n => n[l])))),
        ],
        spell.Description,
        []);

    // --- Monsters ---

    private static LocalizedText Strength(MonsterDefinition m) => LocalizedText.Create(l =>
        l.Pick($"FP {m.ChallengeRating} ({m.Experience} PX)", $"CR {m.ChallengeRating} ({m.Experience} XP)"));

    private static LocalizedText Kind(MonsterDefinition m) => LocalizedText.Create(l =>
        l.Pick($"{m.Type[l]} de taille {RulesText.Name(m.Size)[l]}", $"{RulesText.Name(m.Size)[l]} {m.Type[l]}"));

    private static GlossaryEntry MonsterEntry(MonsterDefinition m) => new(m.Id, m.Name,
        LocalizedText.Create(l => $"{Kind(m)[l]}, {Strength(m)[l]}"),
        LocalizedText.Create(l => l.Pick($"FP {m.ChallengeRating}", $"CR {m.ChallengeRating}")));

    private GlossaryArticle MonsterArticle(MonsterDefinition m)
    {
        var facts = new List<SheetEntry>
        {
            new(L("CA", "AC"), LocalizedText.Invariant(m.ArmorClass.ToString())),
            new(L("PV", "HP"), LocalizedText.Invariant(m.HitPoints.ToString()), LocalizedText.Invariant(m.HitDice)),
            new(L("Vitesse", "Speed"), LocalizedText.Create(l => RulesText.Distance(m.Speed, l)
                + (m.FlySpeed > 0 ? l.Pick($", vol {RulesText.Distance(m.FlySpeed, l)}", $", Fly {RulesText.Distance(m.FlySpeed, l)}") : "")
                + (m.SwimSpeed > 0 ? l.Pick($", nage {RulesText.Distance(m.SwimSpeed, l)}", $", Swim {RulesText.Distance(m.SwimSpeed, l)}") : ""))),
            new(L("Initiative", "Initiative"), LocalizedText.Invariant(RulesText.Signed(m.Initiative))),
            new(L("FP", "CR"), LocalizedText.Invariant(m.ChallengeRating), LocalizedText.Create(l => l.Pick($"{m.Experience} PX", $"{m.Experience} XP")
                + (m.ExperienceInLair is { } lair ? l.Pick($", {lair} PX dans son antre", $", {lair} XP in lair") : ""))),
        };
        facts.AddRange(AbilityScores.All.Select(a => new SheetEntry(RulesText.Abbreviation(a),
            LocalizedText.Invariant($"{m.Abilities[a]} ({RulesText.Signed(AbilityScores.ModifierFor(m.Abilities[a]))})"), RulesText.Name(a))));

        var sections = new List<GlossarySection>();
        var details = Details(m);
        if (details.Count > 0)
            sections.Add(new(L("Particularités", "Details"), details));
        if (m.Traits.Count > 0)
            sections.Add(new(L("Traits", "Traits"), [.. m.Traits.Select(t => new GlossaryItem(t.Name, t.Description))]));
        var actions = m.Attacks.Select(Attack).Concat(m.SaveAttacks.Select(SaveAttack)).ToList();
        if (actions.Count > 0)
            sections.Add(new(L("Actions", "Actions"), actions));
        if (m.Spells.Count > 0)
            sections.Add(new(L("Sorts", "Spells"), [.. m.Spells.Select(MonsterSpell)]));
        if (m.LegendaryActions is { } legendary)
        {
            var uses = LocalizedText.Create(l => l.Pick($"Utilisations : {legendary.Uses}", $"Uses: {legendary.Uses}")
                + (legendary.UsesInLair is { } lair ? l.Pick($" ({lair} dans son antre)", $" ({lair} in lair)") : "") + ".");
            sections.Add(new(L("Actions légendaires", "Legendary Actions"),
                [new(LocalizedText.Empty, uses), .. legendary.Options.Select(o => new GlossaryItem(o.Name, o.Description))]));
        }
        return new(m.Name, LocalizedText.Create(l => $"{Kind(m)[l]}, {Strength(m)[l]}"), facts, null, sections);
    }

    private static List<GlossaryItem> Details(MonsterDefinition m)
    {
        var items = new List<GlossaryItem>();
        void Add(LocalizedText name, LocalizedText text) => items.Add(new(name, text));
        if (m.SavingThrows.Count > 0)
            Add(L("Jets de sauvegarde", "Saving Throws"), LocalizedText.Create(l =>
                string.Join(", ", m.SavingThrows.Select(s => $"{RulesText.Abbreviation(s.Key)[l]} {RulesText.Signed(s.Value)}"))));
        if (m.Skills.Count > 0)
            Add(L("Compétences", "Skills"), LocalizedText.Create(l =>
                string.Join(", ", m.Skills.Select(s => $"{RulesText.Name(s.Key)[l]} {RulesText.Signed(s.Value)}"))));
        if (m.Vulnerabilities.Count > 0)
            Add(L("Vulnérabilités", "Vulnerabilities"), DamageTypes(m.Vulnerabilities));
        if (m.Resistances.Count > 0)
            Add(L("Résistances", "Resistances"), DamageTypes(m.Resistances));
        if (m.Immunities.Count > 0 || m.ConditionImmunities.Count > 0 || m.ExhaustionImmunity)
            Add(L("Immunités", "Immunities"), LocalizedText.Create(l => string.Join(", ",
                m.Immunities.Select(t => RulesText.Name(t)[l])
                    .Concat(m.ConditionImmunities.Select(c => RulesText.Name(c)[l]))
                    .Concat(m.ExhaustionImmunity ? [RulesText.Exhaustion[l]] : []))));
        if (m.Darkvision > 0)
            Add(L("Sens", "Senses"), LocalizedText.Create(l => l.Pick($"vision dans le noir {RulesText.Distance(m.Darkvision, l)}", $"Darkvision {RulesText.Distance(m.Darkvision, l)}")));
        return items;
    }

    private static LocalizedText DamageTypes(IEnumerable<DamageType> types) =>
        LocalizedText.Create(l => string.Join(", ", types.Select(t => RulesText.Name(t)[l])));

    private static GlossaryItem Attack(MonsterAttackDefinition a) => new(a.Name, LocalizedText.Create(l =>
    {
        var roll = a.Kind switch
        {
            MonsterAttackKind.Melee => l.Pick($"Jet d’attaque au corps à corps : {RulesText.Signed(a.Bonus)}, allonge {RulesText.Distance(a.Reach, l)}",
                $"Melee Attack Roll: {RulesText.Signed(a.Bonus)}, reach {RulesText.Distance(a.Reach, l)}"),
            MonsterAttackKind.Ranged => l.Pick($"Jet d’attaque à distance : {RulesText.Signed(a.Bonus)}{Range(a, l)}",
                $"Ranged Attack Roll: {RulesText.Signed(a.Bonus)}{Range(a, l)}"),
            _ => l.Pick($"Jet d’attaque au corps à corps ou à distance : {RulesText.Signed(a.Bonus)}, allonge {RulesText.Distance(a.Reach, l)}{Range(a, l)}",
                $"Melee or Ranged Attack Roll: {RulesText.Signed(a.Bonus)}, reach {RulesText.Distance(a.Reach, l)}{Range(a, l)}"),
        };
        var hit = $"{a.Damage} {RulesText.Name(a.DamageType)[l]}"
            + (a.ExtraDamage is { } extra ? l.Pick(" plus ", " plus ") + extra + (a.ExtraDamageType is { } type ? " " + RulesText.Name(type)[l] : "") : "")
            + (a.ExtraDamageWithAdvantage is { } advantage ? l.Pick($" (+{advantage} avec l’Avantage)", $" (+{advantage} with Advantage)") : "")
            + (a.ConditionOnHit is { } condition ? l.Pick($" ; état {RulesText.Name(condition)[l]}", $"; {RulesText.Name(condition)[l]} condition") : "");
        return $"{roll}. {l.Pick("Touché : ", "Hit: ")}{hit}.";
    }));

    private static string Range(MonsterAttackDefinition a, Language l) => a.RangeNormal is { } normal
        ? l.Pick(", portée ", ", range ") + RulesText.Distance(normal, l) + (a.RangeLong is { } far ? "/" + RulesText.Distance(far, l) : "")
        : "";

    private static GlossaryItem SaveAttack(MonsterSaveAttackDefinition a) => new(
        LocalizedText.Create(l => a.Name[l]
            + (a.Recharge is { } recharge ? l.Pick($" (Recharge {recharge}–6)", $" (Recharge {recharge}–6)").Replace("6–6", "6") : "")
            + (a.PerDay is { } perDay ? l.Pick($" ({perDay}/jour)", $" ({perDay}/Day)") : "")),
        LocalizedText.Create(l =>
        {
            var save = l.Pick($"Jet de sauvegarde de {RulesText.Name(a.Ability)[l]} : DD {a.Dc}", $"{RulesText.Name(a.Ability)[l]} Saving Throw: DC {a.Dc}");
            var failure = new List<string>();
            if (a.Damage is { } damage)
                failure.Add($"{damage} {(a.DamageType is { } type ? RulesText.Name(type)[l] : "")}".TrimEnd());
            if (a.Condition is { } condition)
                failure.Add(l.Pick($"état {RulesText.Name(condition)[l]}", $"{RulesText.Name(condition)[l]} condition"));
            if (a.Grapple is not null)
                failure.Add(l.Pick("agrippé", "Grappled"));
            var text = save + (failure.Count > 0 ? l.Pick(". Échec : ", ". Failure: ") + string.Join(l.Pick(" ; ", "; "), failure) : "") + ".";
            if (a.HalfOnSuccess)
                text += l.Pick(" Réussite : moitié des dégâts.", " Success: Half damage.");
            return text;
        }));

    private GlossaryItem MonsterSpell(MonsterSpellDefinition s) => new(
        catalog.Spells.TryGetValue(s.Spell, out var spell) ? spell.Name : LocalizedText.Invariant(s.Spell),
        LocalizedText.Create(l => l.Pick($"Niveau {s.Level}, DD {s.Dc}, attaque {RulesText.Signed(s.AttackBonus)}", $"Level {s.Level}, DC {s.Dc}, attack {RulesText.Signed(s.AttackBonus)}")
            + (s.PerDay is { } perDay ? l.Pick($", {perDay}/jour", $", {perDay}/Day") : l.Pick(", à volonté", ", at will")) + "."));
}
