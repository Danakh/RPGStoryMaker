using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Definitions;

namespace Rpg.Systems.Hitloaw.Game;

/// <summary>
/// The content as the player browses it (<see cref="IGameRules.Glossary"/>), built from the definitions; the terms of the
/// rules are in Content/Data/rules.json.
/// </summary>
/// <remarks>
/// It hides nothing from the player: the secret jobs, the conditions, the card slots are there, under the heading
/// <see cref="Unknown"/> (HitloawGlossary.Secrets.cs). The GM never reads the glossary.
/// </remarks>
public static partial class HitloawGlossary
{
    public const string Jobs = "jobs", Skills = "skills", Species = "species", Monsters = "monsters", Cards = "cards", Items = "items", IsekaiOptions = "isekai", Rules = "rules";

    private static Catalog Content => Catalog.Instance;

    private static LocalizedText L(string fr, string en) => new(fr, en);

    private static LocalizedText Number(int value) => LocalizedText.Invariant(value.ToString());

    private static LocalizedText Join(IEnumerable<LocalizedText> texts) => LocalizedText.Create(l => string.Join(", ", texts.Select(t => t[l])));

    /// <summary>A paragraph without a name.</summary>
    private static GlossaryItem Line(LocalizedText text) => new(LocalizedText.Empty, text);

    private static IEnumerable<SkillDefinition> KnownSkills => Content.Skills.Where(s => !IsHidden(s));

    private static IEnumerable<JobDefinition> Holders(SkillDefinition skill) => Content.Jobs.Where(j => j.Skills.Contains(skill.Id));

    /// <summary>The bonus ring is an isekai option, not an item one finds.</summary>
    private static IEnumerable<ItemDefinition> ListedItems => Content.Items.Where(i => i.Id != Isekai.BonusRing);

    public static IReadOnlyList<GlossaryCategory> Categories() =>
    [
        new(Rules, L("Règles", "Rules"), [.. Content.Rules.OrderBy(r => r.Group).Select(RuleEntry)]),
        new(Jobs, L("Classes", "Jobs"), [.. Content.Jobs.OrderBy(FamilyOf).Select(JobEntry)]),
        new(Skills, L("Compétences", "Skills"), [.. Content.Skills.OrderBy(IsHidden).Select(SkillEntry)]),
        new(Species, L("Espèces", "Species"), [.. Content.Species.Select(SpeciesEntry)]),
        new(Monsters, L("Monstres", "Monsters"), [.. Content.Monsters.OrderBy(m => m.Band).Select(MonsterEntry)]),
        new(Cards, L("Cartes de monstre", "Monster cards"), [.. CardSpecies.Select(CardEntry)]),
        new(Items, L("Objets", "Items"), [.. ListedItems.OrderBy(i => i.Kind).ThenBy(i => i.Tier).Select(ItemEntry)]),
        new(IsekaiOptions, L("Points bonus (isekai)", "Bonus points (isekai)"), [.. Isekai.Options.OrderBy(FamilyOf).Select(OptionEntry)]),
    ];

    public static GlossaryArticle? Article(string category, string id) => category switch
    {
        Rules => Content.Rules.FirstOrDefault(r => r.Id == id) is { } rule ? RuleArticle(rule) : null,
        Jobs => Content.Jobs.FirstOrDefault(j => j.Id == id) is { } job ? JobArticle(job) : null,
        Skills => Content.Skills.FirstOrDefault(s => s.Id == id) is { } skill ? SkillArticle(skill) : null,
        Species => Content.Species.FirstOrDefault(s => s.Id == id) is { } species ? SpeciesArticle(species) : null,
        Monsters => Content.Monsters.FirstOrDefault(m => m.Id == id) is { } monster ? MonsterArticle(monster) : null,
        Cards => CardSpecies.FirstOrDefault(m => m.Id == id) is { } card ? CardArticle(card) : null,
        Items => ListedItems.FirstOrDefault(i => i.Id == id) is { } item ? ItemArticle(item) : null,
        IsekaiOptions => Isekai.Options.FirstOrDefault(o => o.Id == id) is { } option ? OptionArticle(option) : null,
        _ => null,
    };

    /// <summary>
    /// The terms the engine's lines name. Of the rules, the conditions only: the others are ordinary words. Nor what only secret
    /// jobs have: "Hero", "Bond" are ordinary words too, and a link would point at a secret in the middle of a game.
    /// </summary>
    public static CompendiumIndex Index() => new(
    [
        .. Content.Rules.Where(r => r.Group == RuleGroup.Conditions).Select(r => new CompendiumLink(Rules, r.Id, r.Name)),
        .. KnownSkills.Select(s => new CompendiumLink(Skills, s.Id, s.Name)),
        .. Content.Monsters.Select(m => new CompendiumLink(Monsters, m.Id, m.Name)),
        .. CardSpecies.Select(m => new CompendiumLink(Cards, m.Id, CardName(m))),
        .. ListedItems.Select(i => new CompendiumLink(Items, i.Id, i.Name)),
        .. Content.Species.Select(s => new CompendiumLink(Species, s.Id, s.Name)),
        .. Content.KnownJobs.Select(j => new CompendiumLink(Jobs, j.Id, j.Name)),
    ]);

    // ───── Rules ─────

    private static LocalizedText Name(RuleGroup group) => group switch
    {
        RuleGroup.Checks => L("Tests", "Checks"),
        RuleGroup.Character => L("Personnage", "Character"),
        RuleGroup.Jobs => L("Classes et niveaux", "Jobs and levels"),
        RuleGroup.Combat => L("Combat", "Combat"),
        RuleGroup.Magic => L("Magie", "Magic"),
        RuleGroup.Conditions => L("Altérations", "Conditions"),
        RuleGroup.Party => L("Groupe et compagnons", "Party and companions"),
        RuleGroup.Loot => L("Butin et équipement", "Loot and equipment"),
        RuleGroup.Society => L("Société", "Society"),
        RuleGroup.Labyrinths => L("Labyrinthes", "Labyrinths"),
        _ => L("Mode Isekai", "Isekai mode"),
    };

    /// <summary>The first sentence stands for the summary.</summary>
    private static GlossaryEntry RuleEntry(RuleDefinition rule) => new(rule.Id, rule.Name, LocalizedText.Create(l =>
        rule.Description[l] is var text && text.IndexOf(". ", StringComparison.Ordinal) is > 0 and var end ? text[..(end + 1)] : text), Name(rule.Group), IsHidden(rule) ? [Unknown] : null);

    private static GlossaryArticle RuleArticle(RuleDefinition rule) => new(rule.Name, IsHidden(rule) ? Hidden(Name(rule.Group)) : Name(rule.Group), [], rule.Description,
        rule.Unknown is { } unknown ? [new(Unknown, [Line(unknown)])] : []);

    // ───── Jobs ─────

    private enum JobFamily { Common, Guarded, Racial, Advanced, Secret }

    /// <summary>From this level asked in another job, a job is an advanced one.</summary>
    private const int AdvancedFrom = 50;

    private static JobFamily FamilyOf(JobDefinition job) => job.Secret ? JobFamily.Secret : job.Unlock.Levels?.Values.Any(v => v >= AdvancedFrom) == true ? JobFamily.Advanced
        : job.Unlock.Species is not null ? JobFamily.Racial : job.Guarded ? JobFamily.Guarded : JobFamily.Common;

    private static LocalizedText Name(JobFamily family) => family switch
    {
        JobFamily.Common => L("Classe commune", "Common job"),
        JobFamily.Guarded => L("Classe gardée", "Guarded job"),
        JobFamily.Racial => L("Classe d'espèce", "Racial job"),
        JobFamily.Advanced => L("Classe avancée", "Advanced job"),
        _ => L("Classe secrète", "Secret job"),
    };

    private static GlossaryEntry JobEntry(JobDefinition job) => new(job.Id, job.Name, LocalizedText.Create(l =>
        l.Pick("Croissance : ", "Growth: ") + Growth(job)[l] + (job.Civilian ? l.Pick(", civile", ", civilian") : "")), Name(FamilyOf(job)),
        [job.Civilian ? L("Classe civile", "Civilian job") : L("Classe de combat", "Fighting job"), .. job.Secret ? [Unknown] : Array.Empty<LocalizedText>()]);

    private static LocalizedText Growth(JobDefinition job) => job.NoGrowth ? L("aucune", "none") : Join(job.Growth.Select(Terms.Name));

    private static GlossaryArticle JobArticle(JobDefinition job)
    {
        var facts = new List<SheetEntry>
        {
            new(L("Croissance", "Growth"), Growth(job), job.NoGrowth ? null : L("+1 à chaque Rang après le premier pour le premier attribut ; aux Rangs 3, 5, 7 et 9 pour le second", "+1 at each Rank after the first for the first attribute; at Ranks 3, 5, 7 and 9 for the second")),
            new(L("Rang de combat", "Combat Rank"), job.Civilian ? L("Moitié du Rang", "Half the Rank") : L("Rang entier", "Full Rank"), job.Civilian ? L("Classe civile, arrondi au-dessus", "Civilian job, rounded up") : null),
        };
        if (job.Unlock.Species is { } people)
            facts.Add(new(L("Espèce", "Species"), Content.FindSpecies(people).Name));
        if (job.HeavyArmor)
            facts.Add(new(L("Armure lourde", "Heavy armor"), L("Oui", "Yes")));
        if (job.Skills.Contains("item-box"))
            facts.Add(new(L("Coffre d'objets", "Item Box"), job.ItemBox is not { } size ? L("Selon le niveau", "By level") : job.ItemBoxGrows ? L($"Selon le niveau, {size} au moins", $"By level, at least {size}") : Number(size),
                L("Autant de cases, d'autant d'objets identiques chacune", "So many boxes, of as many identical items each")));

        var sections = new List<GlossarySection>();
        if (job.Effects.Count > 0)
            sections.Add(new(L("Effets de groupe", "Party effects"), [.. job.Effects.Select(e => PartyEffect(e.Key, e.Value))]));
        if (job.Skills.Count > 0)
            sections.Add(new(L("Compétences", "Skills"), [.. job.Skills.Select(Content.Skill).Select(s => new GlossaryItem(s.Name, s.Cost is null ? s.Description : LocalizedText.Create(l => $"{s.Description[l]} ({Cost(s)[l]})")))]));
        if (job.Fields.Count > 0)
            sections.Add(new(L("Domaines d'aptitude", "Fields of aptitude"), [Line(Join(job.Fields.Select(id => Content.Fields.First(f => f.Id == id).Name)))]));
        sections.Add(new(L("Ce qu'on en dit", "What people say"), [Line(job.Hearsay)]));
        if (IsConditionKnown(job))
            sections.Add(new(L("Condition, connue de tous", "Condition, which everyone knows"), [Line(Condition(job))]));
        if (SecretsOf(job) is { Count: > 0 } secrets)
            sections.Add(new(Unknown, secrets));
        return new(job.Name, job.Secret ? Hidden(Name(FamilyOf(job))) : Name(FamilyOf(job)), facts, null, sections);
    }

    /// <summary>The first Rank of each of the three bands of the table of party effects (RULES.md, 4.1).</summary>
    private static readonly IReadOnlyList<(int Rank, string Label)> EffectBands = [(1, "1–3"), (4, "4–6"), (7, "7–10")];

    private static GlossaryItem PartyEffect(string key, EffectSize size)
    {
        var name = key switch
        {
            "hp" => L("PV maximum", "Maximum HP"),
            "mp" => L("PM maximum", "Maximum MP"),
            _ => Terms.Name(Enum.Parse<Stat>(key, ignoreCase: true)),
        };
        int factor = key is "hp" or "mp" ? 5 : 1;
        var strength = size switch { EffectSize.Slight => L("infime", "slight"), EffectSize.Small => L("faible", "small"), EffectSize.Medium => L("moyen", "medium"), _ => L("fort", "large") };
        return new(LocalizedText.Create(l => $"{name[l]} ({strength[l]})"), LocalizedText.Create(l =>
            string.Join(", ", EffectBands.Select(b => $"+{factor * Ranks.Effect(size, b.Rank)} {l.Pick("aux Rangs", "at Ranks")} {b.Label}"))));
    }

    // ───── Skills ─────

    private static LocalizedText Cost(SkillDefinition skill) => LocalizedText.Create(l => skill.Cost is not [var fixedPart, var perRank] ? ""
        : perRank == 0 ? $"{fixedPart} {l.Pick("PM", "MP")}" : $"{fixedPart} + {(perRank == 1 ? "" : $"{perRank} × ")}{l.Pick("Rang PM", "Rank MP")}");

    private static GlossaryEntry SkillEntry(SkillDefinition skill) => new(skill.Id, skill.Name, skill.Description, Tags: [.. Holders(skill).Where(j => !j.Secret || IsHidden(skill)).Select(j => j.Name), .. IsHidden(skill) ? [Unknown] : Array.Empty<LocalizedText>()]);

    private static GlossaryArticle SkillArticle(SkillDefinition skill) => new(skill.Name, IsHidden(skill) ? Hidden(L("Compétence", "Skill")) : L("Compétence", "Skill"),
        skill.Cost is null ? [] : [new(L("Coût", "Cost"), Cost(skill), L("Le Rang est celui de la classe qui donne la compétence", "The Rank is that of the job that gives the skill"))],
        skill.Description,
        [
            .. Givers(L("Classes qui la donnent", "Jobs that give it"), Holders(skill).Where(j => !j.Secret)),
            .. Givers(IsHidden(skill) ? L("Classes secrètes qui la donnent", "Secret jobs that give it") : Unknown, Holders(skill).Where(j => j.Secret)),
            .. skill.Id == "domain" ? [new GlossarySection(L("Le Domaine", "The Domain"), DomainRules)] : Array.Empty<GlossarySection>(),
        ]);

    private static GlossarySection[] Givers(LocalizedText title, IEnumerable<JobDefinition> jobs) => jobs.Select(j => j.Name).ToList() is { Count: > 0 } names
        ? [new(title, [new(title == Unknown ? L("Aussi donnée par", "Also given by") : LocalizedText.Empty, Join(names))])] : [];

    // ───── Species ─────

    private static LocalizedText Attributes(SpeciesDefinition species) => LocalizedText.Create(l => string.Join(", ", species.Attributes.Select(a => $"{(a.Value > 0 ? "+" : "−")}{Math.Abs(a.Value)} {Terms.Name(a.Key)[l]}")));

    private static GlossaryEntry SpeciesEntry(SpeciesDefinition species) => new(species.Id, species.Name, Attributes(species));

    private static GlossaryArticle SpeciesArticle(SpeciesDefinition species)
    {
        var own = Content.KnownJobs.Where(j => j.Unlock.Species == species.Id).ToList();
        var sections = new List<GlossarySection> { new(L("Trait", "Trait"), [Line(species.Trait)]) };
        if (species.Id == "dragonkin")
            sections.Add(new(L("Régime", "Diet"), [Line(L("Doit manger de la viande de monstre à coquille tous les dix jours, ou subit −2 en Force et −2 en Vitalité jusqu'à en manger.", "Must eat shell-monster meat every ten days, or suffers −2 Strength and −2 Vitality until they do."))]));
        if (own.Count > 0)
            sections.Add(new(L("Classes réservées à cette espèce", "Jobs of this species only"), [.. own.Select(j => new GlossaryItem(j.Name, j.Hearsay))]));
        return new(species.Name, L("Espèce", "Species"), [new(L("Attributs", "Attributes"), Attributes(species), L("Sur une base de 3", "From a base of 3"))], null, sections);
    }

    // ───── Bonus points ─────

    private enum OptionFamily { Levels, Fixed, Spells, Equipment }

    private static OptionFamily FamilyOf(IsekaiOption option) => Isekai.SlotOf(option.Id) is not null ? OptionFamily.Equipment : option.Levels > 0 ? OptionFamily.Levels
        : IsSpell(option) ? OptionFamily.Spells : OptionFamily.Fixed;

    private static bool IsSpell(IsekaiOption option) => option.Id is Isekai.Starfall or Isekai.StellarBurst or Isekai.TotalRelease or Isekai.LawOf99;

    private static LocalizedText Name(OptionFamily family) => family switch
    {
        OptionFamily.Levels => L("Options à niveaux", "Options in levels"),
        OptionFamily.Fixed => L("Options à coût fixe", "Options at a fixed cost"),
        OptionFamily.Spells => L("Sorts bonus", "Bonus spells"),
        _ => L("Équipement bonus", "Bonus equipment"),
    };

    private static LocalizedText Points(int points) => L(points == 1 ? "1 point" : $"{points} points", points == 1 ? "1 point" : $"{points} points");

    private static LocalizedText CostOf(IsekaiOption option) => option.Levels > 0 ? L($"{option.CostOf(1)} à {option.CostOf(option.Maximum)} points", $"{option.CostOf(1)} to {option.CostOf(option.Maximum)} points")
        : option.Most == 1 ? Points(option.Cost) : L($"{Points(option.Cost).French} par niveau, {option.Most} au plus", $"{Points(option.Cost).English} per level, {option.Most} at most");

    private static GlossaryEntry OptionEntry(IsekaiOption option) => new(option.Id, option.Name, CostOf(option), Name(FamilyOf(option)), [Unknown]);

    private static GlossaryArticle OptionArticle(IsekaiOption option)
    {
        var facts = new List<SheetEntry> { new(L("Coût", "Cost"), CostOf(option)) };
        if (option.Requires is { } required)
            facts.Add(new(L("Demande", "Requires"), Isekai.Find(required)!.Name));
        if (IsSpell(option))
            facts.Add(new(L("PM", "MP"), option.Id == Isekai.TotalRelease ? L("Tous", "All of it") : SpellCost(option.Id)));
        var levels = Enumerable.Range(1, option.Levels).Select(n => (Level: n, Effect: Isekai.EffectAt(option, n))).Where(x => x.Effect is not null)
            .Select(x => new GlossaryItem(LocalizedText.Create(l => $"{l.Pick("Niveau", "Level")} {x.Level} ({Points(option.CostOf(x.Level))[l]})"), x.Effect!)).ToList();
        return new(option.Name, Hidden(Name(FamilyOf(option))), facts, OptionText(option), levels.Count == 0 ? [] : [new(L("Niveaux, avec leur coût total", "Levels, with their total cost"), levels)]);
    }

    /// <summary>An option in a Character Reset: its family, and what it does, level by level.</summary>
    internal static (LocalizedText Family, LocalizedText Help) InReset(IsekaiOption option) => (Name(FamilyOf(option)), LocalizedText.Create(l =>
        OptionText(option)[l]
        + (option.Requires is { } required ? l.Pick(" Demande : ", " Requires: ") + Isekai.Find(required)!.Name[l] + "." : "")
        + string.Concat(Enumerable.Range(1, option.Levels).Where(n => Isekai.EffectAt(option, n) is not null).Select(n => $"\n{n} ({Points(option.CostOf(n))[l]}){l.Pick(" : ", ": ")}{Isekai.EffectAt(option, n)![l]}"))));

    private static LocalizedText SpellCost(string spell)
    {
        int first = Isekai.SpellCost(spell, 1)!.Value, perRank = Isekai.SpellCost(spell, 2)!.Value - first;
        return perRank == 0 ? Number(first) : L($"{first - perRank} + {perRank} × Rang", $"{first - perRank} + {perRank} × Rank");
    }

    private static LocalizedText OptionText(IsekaiOption option) => option.Id switch
    {
        Isekai.AdditionalJobs => L("Plusieurs classes actives à la fois. Le niveau du personnage est celui de la plus haute ; chacune reçoit tous les PX et apporte ses effets de groupe et ses compétences, à son propre Rang. Pour chaque attribut, seule la meilleure croissance compte. La carte d'âme ne montre que la première classe.",
            "Several active jobs at once. The character level is that of the highest; each receives the full XP and brings its own party effects and skills, at its own Rank. For each attribute, only the best growth counts. The Soul Card shows the first job only."),
        Isekai.GreaterGain => L("Multiplie les PX reçus. Se cumule avec le Besoin réduit. Ne compte que si l'option est active du début à la fin du combat ou de la chasse.", "Multiplies the XP received, on top of Lower Need. Counts only if active from the start to the end of the fight or the hunt."),
        Isekai.LowerNeed => L("Divise les PX demandés pour un niveau, pour le héros seulement. Ne compte que si l'option est active du début à la fin du combat ou de la chasse.", "Divides the XP needed for a level, for the hero only. Counts only if active from the start to the end of the fight or the hunt."),
        Isekai.ManaFlow => L("Les PM reviennent plus vite, au repos comme en combat.", "MP come back faster, at rest and in a fight."),
        Isekai.CriticalEdge => L("Les coups critiques arrivent plus souvent : sans cette option, il faut 18 ou plus aux dés.", "Critical hits come more often: without this option, they take 18 or more on the dice."),
        Isekai.BuyingDiscount => L("Baisse les prix demandés par un vendeur qui se sert de la compétence Calcul. Qui compte par soi-même n'est pas touché, et un témoin qui sait compter voit que la somme est fausse.", "Lowers the prices of a seller who uses the Reckoning skill. Someone who counts by themselves is not affected, and a witness who can count sees that the sum is wrong."),
        Isekai.SellingBonus => L("Augmente ce que paie un acheteur qui se sert de la compétence Calcul, aux mêmes conditions que la Remise à l'achat.", "Raises what a buyer who uses the Reckoning skill pays, under the same conditions as Buying Discount."),
        Isekai.Crystallization => L("Multiplie les charges que laissent dans la pierre de mana les monstres achevés par le héros ; dans une chasse, sa part. Ne compte que si l'option est active du début à la fin.", "Multiplies the charges left in the mana stone by the monsters the hero finishes off; in a hunt, their share. Counts only if active from start to end."),
        Isekai.Appraisal => L("Voir le nom, l'âge, l'espèce, la classe, le niveau et l'équipement d'une personne ; l'espèce et le niveau d'un monstre ; le nom, les pouvoirs et les emplacements de carte d'un objet, même vides.", "See the name, age, species, job, level and equipment of a person; the species and level of a monster; the name, powers and card slots of an item, empty ones included."),
        Isekai.JobSetting => L("Voir la liste de ses classes débloquées, secrètes comprises, et en changer pendant une réinitialisation, sans autel ni offrande.", "See the list of your unlocked jobs, secret ones included, and change them during a reset, without altar or fee."),
        Isekai.PartySharing => L("Le Gain accru vaut aussi pour les membres du groupe.", "Greater Gain also applies to the members of the party."),
        Isekai.PartyJobSetting => L("Voir les classes débloquées d'un membre du groupe et en changer. Il ne s'en aperçoit pas de lui-même ; s'il apprend qu'on l'a fait sans le lui dire, il perd un point de Confiance.", "See the unlocked jobs of a member of the party and change them. They do not notice by themselves; if they learn that it was done without telling them, they lose a point of Trust."),
        Isekai.ShortChant => L("Le nom d'une compétence suffit : vos sorts agissent à votre tour, sans attendre la fin du round. On les entend toujours.", "The name of a skill is enough: your spells take effect on your turn, without waiting for the end of the round. They are still heard."),
        Isekai.SilentCasting => L("Penser à la compétence suffit : personne n'entend rien, et être réduit au silence n'empêche rien.", "Thinking of the skill is enough: nobody hears anything, and being Silenced prevents nothing."),
        Isekai.ReserveHp => L("+5 PV maximum par point.", "+5 maximum HP per point."),
        Isekai.ReserveMp => L("+5 PM maximum par point.", "+5 maximum MP per point."),
        Isekai.Warp => L("Une porte, depuis n'importe quel mur, vers tout lieu déjà vu : labyrinthe, ville ou maison. 1 PM par personne, 2 pour un long trajet. Les murs scellés ne l'arrêtent pas. Pas en combat.", "A gate from any wall to any place already seen: labyrinth, town or house. 1 MP per person, 2 for a long journey. Sealed walls do not stop it. Not in a fight."),
        Isekai.Starfall => L("Tous les ennemis subissent (3 × Rang + 3)d6 de Feu et de Terre ; le plus favorable des deux compte. Même sous terre.", "Every enemy takes (3 × Rank + 3)d6 of Fire and Earth; the more favorable of the two counts. Even underground."),
        Isekai.StellarBurst => L("Tous les ennemis subissent (5 × Rang + 5)d6 sans élément, dans un éclair aveuglant.", "Every enemy takes (5 × Rank + 5)d6 without element, in a blinding flash."),
        Isekai.TotalRelease => L("Une cible perd 2 PV par PM dépensé. Si elle tient encore debout, elle et vous perdez vos PV un pour un jusqu'à ce que l'un des deux tombe : rien ne peut l'arrêter.", "One target loses 2 HP per MP spent. If it still stands, you and it lose HP one for one until one of you falls: there is no way to stop."),
        Isekai.LawOf99 => L("Tue une personne de niveau 99, et personne d'autre. Une amulette de sacrifice l'absorbe une fois.", "Kills a person of level 99, and nobody else. A sacrifice charm absorbs it once."),
        _ when Isekai.SlotOf(option.Id) is not null => L("L'objet apparaît sur le héros, d'un Palier égal au niveau de l'option, et disparaît quand les points sont repris ; il faut l'avoir sur soi pour les reprendre. Il ne se vend jamais.",
            "The item appears on the hero, of a Tier equal to the level of the option, and vanishes when the points are taken back; the hero must have it with them to do so. It is never sold."),
        _ when option.Id.StartsWith(Isekai.AttributePrefix, StringComparison.Ordinal) => L("+1 à cet attribut par point.", "+1 to this attribute per point."),
        _ => throw new InvalidOperationException($"No text for the option \"{option.Id}\"."),
    };
}
