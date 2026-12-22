using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Definitions;

namespace Rpg.Systems.Hitloaw.Game;

// Monsters, their cards, items.
public static partial class HitloawGlossary
{
    // ───── Monsters ─────

    private static LocalizedText Name(MonsterKind kind) => kind switch
    {
        MonsterKind.Plant => L("Plante", "Plant"),
        MonsterKind.Insect => L("Insecte", "Insect"),
        MonsterKind.Humanoid => L("Humanoïde", "Humanoid"),
        MonsterKind.Aquatic => L("Aquatique", "Aquatic"),
        MonsterKind.Mineral => L("Minéral", "Mineral"),
        _ => L("Bête", "Beast"),
    };

    /// <summary>The last floor of the band a species is at home on: which floor of the band changes from one labyrinth to another.</summary>
    private static int LastHome(MonsterSpecies species) => species.FirstFloor + MonsterStats.FloorsPerBand - 1;

    private static LocalizedText Band(MonsterSpecies species) => L($"Étages {species.FirstFloor} à {LastHome(species)}", $"Floors {species.FirstFloor} to {LastHome(species)}");

    private static LocalizedText Elements(IReadOnlyList<Element> elements) => elements.Count == 0 ? L("Aucune connue", "None known") : Join(elements.Select(Terms.Name));

    /// <summary>A figure on the first and on the last floor of the band.</summary>
    private static LocalizedText Between(MonsterSpecies species, bool boss, Func<MonsterStats, string> figure)
    {
        string first = figure(new(species, species.FirstFloor, boss)), last = figure(new(species, LastHome(species), boss));
        return first == last ? LocalizedText.Invariant(first) : L($"{first} à {last}", $"{first} to {last}");
    }

    private static GlossaryEntry MonsterEntry(MonsterSpecies species) => new(species.Id, species.Name, LocalizedText.Create(l =>
        Name(species.Kind)[l] + (species.Weaknesses.Count == 0 ? "" : l.Pick(", craint : ", ", weak to: ") + Elements(species.Weaknesses)[l])), Band(species), [Name(species.Kind)]);

    private static GlossaryArticle MonsterArticle(MonsterSpecies species)
    {
        List<SheetEntry> facts =
        [
            new(L("PV", "HP"), Between(species, false, m => $"{m.HitPoints}")),
            new(L("Précision", "Accuracy"), Between(species, false, m => $"+{m.Accuracy}")),
            new(L("Esquive", "Evasion"), Between(species, false, m => $"{m.Evasion}")),
            new(L("Défense", "Defense"), Between(species, false, m => $"{m.Defense}")),
            new(L("Dégâts", "Damage"), Between(species, false, m => $"{m.Dice}d6+{m.DamageBonus}")),
            new(L("PX", "XP"), Between(species, false, m => $"{m.Experience}"), L("À partager entre les membres du groupe", "For the members of the party to share")),
            new(L("Faiblesses", "Weaknesses"), Elements(species.Weaknesses)),
            new(L("Résistances", "Resistances"), Elements(species.Resistances)),
        ];
        var ordinary = new MonsterStats(species, species.FirstFloor, false);
        var sections = new List<GlossarySection>();
        if (Habits(ordinary) is { Count: > 0 } habits)
            sections.Add(new(L("Particularités", "Peculiarities"), habits));
        if (Drops(species) is { Count: > 0 } drops)
            sections.Add(new(L("Butin", "Loot"), drops));
        sections.Add(new(L("Son boss", "Its boss"), BossLines(species)));
        return new(species.Name, LocalizedText.Create(l => $"{Name(species.Kind)[l]}, {Band(species)[l].ToLowerInvariant()}"), facts,
            L("Les chiffres vont du premier au dernier étage de sa tranche ; l'étage où l'espèce vit change d'un labyrinthe à l'autre, et elle descend encore sur les trois suivants. Hors d'un labyrinthe, un monstre est toujours de niveau 1.",
                "The figures go from the first to the last floor of its band; the floor the species lives on changes from one labyrinth to another, and it is still met on the next three. Outside a labyrinth, a monster is always level 1."), sections);
    }

    /// <summary>What an ordinary monster of the species does or suffers that the figures do not say.</summary>
    private static List<GlossaryItem> Habits(MonsterStats monster)
    {
        var species = monster.Species;
        var lines = new List<GlossaryItem>();
        void Add(bool holds, string fr, string en) => lines.AddRange(holds ? [Line(L(fr, en))] : Array.Empty<GlossaryItem>());
        if (monster.Skill is { } skill)
            lines.Add(SkillOf(skill, monster.SkillOn));
        Add(monster.Level >= MonsterStats.AreaFloor && species.Skill?.Kind != MonsterSkillKind.Area, "Comme tout monstre à partir de cet étage, a une attaque de zone, sur un 5 au d10.", "Like every monster from this floor on, has an area attack, on a 5 of a d10.");
        if (monster.PoisonFrom is { } from)
            lines.Add(PoisonFrom(from));
        Add(species.TargetsBack, "Attaque l'arrière.", "Attacks the back row.");
        Add(species.Flies, "Vole : les attaques de mêlée contre lui sont défavorables.", "Flies: melee attacks against it are unfavorable.");
        Add(species.SoftBody, "Corps mou : les dégâts des armes sont réduits de moitié.", "Soft body: weapon damage is halved.");
        Add(species.Flees, "S'enfuit sous le tiers de ses PV, avec son butin.", "Flees below a third of its HP, with its loot.");
        return lines;
    }

    private static GlossaryItem PoisonFrom(int from) => Line(from == 18 ? L("Ses coups critiques empoisonnent.", "Its critical hits poison.")
        : L($"Ses attaques empoisonnent sur un {from} naturel ou plus.", $"Its attacks poison on a natural {from} or more."));

    private static GlossaryItem SkillOf(MonsterSkill skill, int on)
    {
        var (name, text) = skill.Kind switch
        {
            MonsterSkillKind.Bolt => (skill.Element is { } element ? LocalizedText.Create(l => l.Pick("Trait : ", "Bolt: ") + Terms.Name(element)[l]) : L("Trait sans élément", "Bolt without element"),
                L("Un cercle, puis à la fin du round (Rang)d6 + Rang sur une cible, sans jet d'attaque, qui ignorent la Défense", "A circle, then at the end of the round (Rank)d6 + Rank on one target, without an attack roll, ignoring Defense")),
            MonsterSkillKind.Web => (L("Toile", "Web"), L("Une cible perd sa prochaine action", "One target loses its next action")),
            MonsterSkillKind.Shot => (L("Tir", "Shot"), L("Une attaque ordinaire qui atteint l'arrière", "An ordinary attack that reaches the back row")),
            MonsterSkillKind.PoisonStrike => (L("Attaque empoisonnée", "Poisoned attack"), L("Une attaque ordinaire qui empoisonne si elle touche", "An ordinary attack that poisons on a hit")),
            MonsterSkillKind.Poison => (L("Poison", "Poison"), L("Une cible fait un test de Vitalité normal, ou est Empoisonnée", "One target makes a Normal Vitality check, or is Poisoned")),
            MonsterSkillKind.Sleep => (L("Sommeil", "Sleep"), L("Une cible fait un test de Vitalité normal, ou est Endormie", "One target makes a Normal Vitality check, or is Asleep")),
            _ => (L("Attaque de zone", "Area attack"), L("Un cercle, puis à la fin du round la moitié d'un trait sur chaque ennemi", "A circle, then at the end of the round half of a bolt on every enemy")),
        };
        return new(name, LocalizedText.Create(l => text[l] + l.Pick($" (sur 1 à {on} au d10, à la place de son attaque).", $" (on 1 to {on} of a d10, instead of its attack).")));
    }

    private static List<GlossaryItem> Drops(MonsterSpecies species)
    {
        var lines = new List<GlossaryItem>();
        if (species.Drop is { } drop)
            lines.Add(new(L("Butin ordinaire", "Ordinary drop"), Content.Item(drop).Name));
        // 1 on the d100 is the monster card's.
        if (species.RareDrop is { } rare)
            lines.Add(new(L("Butin rare", "Rare drop"), LocalizedText.Create(l => Content.Item(rare).Name[l] + l.Pick($", {species.RareUpTo - 1} fois sur 100", $", {species.RareUpTo - 1} times in 100"))));
        return lines;
    }

    private static List<GlossaryItem> BossLines(MonsterSpecies species)
    {
        var boss = new MonsterStats(species, species.FirstFloor, true);
        List<GlossaryItem> lines =
        [
            new(L("PV", "HP"), Between(species, true, m => $"{m.HitPoints}")),
            new(L("Attaques par tour", "Attacks per turn"), Between(species, true, m => $"{m.Attacks}")),
        ];
        if (species.Boss is not { } traits)
            return lines;
        void Add(bool holds, string fr, string en) => lines.AddRange(holds ? [Line(L(fr, en))] : Array.Empty<GlossaryItem>());
        if (traits.Skill is { } skill)
            lines.Add(SkillOf(skill, boss.SkillOn));
        if (traits.PoisonFrom is { } from)
            lines.Add(PoisonFrom(from));
        Add(traits.Evasion != 0, $"+{traits.Evasion} en Esquive.", $"+{traits.Evasion} Evasion.");
        Add(traits.StaysPut, "Ne s'enfuit pas.", "Does not flee.");
        Add(traits.CriticalTriples, "Un coup critique contre lui triple les dés.", "A critical hit against it triples the dice.");
        Add(traits.DodgesSpells, "Évite un sort sur 6 ou plus au d10.", "Dodges a spell on 6 or more on a d10.");
        Add(traits.Grounded, "Ne vole pas.", "Does not fly.");
        if (traits.Drop is { } drop)
            lines.Add(new(L("Butin", "Drop"), Content.Item(drop).Name));
        return lines;
    }

    // ───── Monster cards ─────

    /// <summary>The species whose card is known to do something, the Kobold's included.</summary>
    private static IEnumerable<MonsterSpecies> CardSpecies => Content.Monsters.Where(m => m.Id == Catalog.Kobold || CardOf(m) is not null);

    private static CardDefinition? CardOf(MonsterSpecies species) => Content.Cards.FirstOrDefault(c => c.Id == species.Id);

    private static LocalizedText CardName(MonsterSpecies species) => Content.Item(Catalog.CardPrefix + species.Id).Name;

    private static readonly LocalizedText KoboldPower = L("Ne fait rien seule ; fondue avec une autre carte, dans le même objet, elle en renforce le pouvoir",
        "Does nothing alone; fused with another card, into the same item, it strengthens its power");

    private static LocalizedText Name(CardHost host) => host switch { CardHost.Weapon => L("Arme", "Weapon"), CardHost.Armor => L("Armure", "Armor"), _ => L("Accessoire", "Accessory") };

    private static GlossaryEntry CardEntry(MonsterSpecies species) => new(species.Id, CardName(species), CardOf(species)?.Description ?? KoboldPower,
        Tags: [.. (CardOf(species)?.On ?? []).Select(Name)]);

    private static GlossaryArticle CardArticle(MonsterSpecies species)
    {
        var facts = new List<SheetEntry>();
        var sections = new List<GlossarySection>();
        if (CardOf(species) is { } card)
        {
            facts.Add(new(L("Se fond dans", "Fused into"), Join(card.On.Select(Name))));
            facts.Add(new(L("Prix ajouté à l'objet", "Added to the item's price"), Terms.Money(card.Price), L("Le triple avec une carte de Kobold", "Three times as much with a Kobold card")));
            sections.Add(new(L("Nom de l'objet", "Name of the item"), [Line(LocalizedText.Create(l => l.Pick($"« … {card.Mark[l]} » ; « … {card.GreatMark[l]} » avec une carte de Kobold.", $"\"… {card.Mark[l]}\"; \"… {card.GreatMark[l]}\" with a Kobold card.")))]));
        }
        facts.Insert(0, new(L("Prix de la carte", "Price of the card"), Terms.Money(Content.Item(Catalog.CardPrefix + species.Id).Price)));
        return new(CardName(species), L("Carte de monstre", "Monster card"), facts, CardOf(species)?.Description ?? KoboldPower, sections);
    }

    // ───── Items ─────

    private static LocalizedText Name(ItemKind kind) => kind switch
    {
        ItemKind.Weapon => L("Armes", "Weapons"),
        ItemKind.Armor => L("Armures", "Body armor"),
        ItemKind.Extremity => L("Tête, mains, pieds", "Head, hands, feet"),
        ItemKind.Shield => L("Boucliers", "Shields"),
        ItemKind.Accessory => L("Accessoires", "Accessories"),
        ItemKind.Medicine => L("Médicaments", "Medicines"),
        _ => L("Matériaux et marchandises", "Materials and goods"),
    };

    private static LocalizedText Tier(ItemDefinition item) => L($"Palier {item.Tier}", $"Tier {item.Tier}");

    private static LocalizedText Price(ItemDefinition item) => item.Price == 0 ? L("Pas à vendre", "Not for sale") : Terms.Money(item.Price);

    private static GlossaryEntry ItemEntry(ItemDefinition item) => new(item.Id, item.Name, LocalizedText.Create(l =>
        (item.Host is null ? "" : Tier(item)[l] + ", ") + (item.Die > 0 ? $"d{item.Die}, " : "") + Price(item)[l]), Name(item.Kind), item.Host is null ? null : [Tier(item)]);

    private static GlossaryArticle ItemArticle(ItemDefinition item)
    {
        var facts = new List<SheetEntry>();
        void Fact(LocalizedText label, LocalizedText value, LocalizedText? hint = null) => facts.Add(new(label, value, hint));
        if (item.Host is not null)
            Fact(L("Palier", "Tier"), Number(item.Tier));
        if (item.Kind == ItemKind.Weapon)
        {
            Fact(L("Dé d'arme", "Weapon die"), LocalizedText.Invariant($"d{item.Die}"), L("Autant de dés que le Rang de combat", "As many dice as the Combat Rank"));
            Fact(L("Dégâts", "Damage"), LocalizedText.Create(l => $"+{2 * item.Tier} + {Terms.Name(item.Ranged ? Stat.Dex : Stat.Str)[l]}"), L("Deux fois le Palier, et l'attribut", "Twice the Tier, and the attribute"));
            Fact(L("Mains", "Hands"), Number(item.TwoHanded ? 2 : 1));
            if (item.Accuracy != 0)
                Fact(L("Précision", "Accuracy"), LocalizedText.Invariant(item.Accuracy > 0 ? $"+{item.Accuracy}" : $"−{-item.Accuracy}"));
        }
        if (item.Kind == ItemKind.Armor)
        {
            Fact(L("Défense", "Defense"), LocalizedText.Invariant($"+{item.Tier * (1 + (int)item.Weight)}"));
            Fact(L("Poids", "Weight"), item.Weight switch { ArmorWeight.Light => L("Légère", "Light"), ArmorWeight.Medium => L("Moyenne", "Medium"), _ => L("Lourde", "Heavy") });
            if (item.Weight != ArmorWeight.Light)
                Fact(L("Esquive", "Evasion"), LocalizedText.Invariant(item.Weight == ArmorWeight.Medium ? "−1" : "−3"));
        }
        if (item.Kind == ItemKind.Shield)
        {
            Fact(L("Esquive", "Evasion"), LocalizedText.Invariant("+1"));
            if (item.Tower)
                Fact(L("Défense", "Defense"), LocalizedText.Invariant($"+{item.Tier}"));
        }
        Fact(L("Prix", "Price"), Price(item));
        if (item.Price > 0)
            Fact(L("Revente en boutique", "Sold to a shop"), Terms.Money(item.Price * item.SalePercent / 100));

        var sections = new List<GlossarySection>();
        if (Uses(item) is { Count: > 0 } uses)
            sections.Add(new(L("Usage", "Use"), [.. uses.Select(Line)]));
        if (item.Recipe is { } recipe)
            sections.Add(new(L("Forge", "Forge"), [Line(LocalizedText.Create(l => l.Pick("Un Forgeron en fait avec : ", "A Blacksmith makes it from: ")
                + string.Join(", ", recipe.Select(r => $"{Content.Item(r.Key).Name[l]} × {r.Value}")) + "."))]));
        if (Sources(item) is { Count: > 0 } sources)
            sections.Add(new(L("Laissé par", "Left by"), [Line(Join(sources))]));
        if (SecretsOf(item) is { Count: > 0 } secrets)
            sections.Add(new(Unknown, secrets));
        return new(item.Name, Name(item.Kind), facts, null, sections);
    }

    /// <summary>The monsters that leave it, as their ordinary or rare drop, or their boss.</summary>
    private static List<LocalizedText> Sources(ItemDefinition item) =>
        [.. Content.Monsters.SelectMany(m => m.Drop == item.Id ? [m.Name]
            : m.RareDrop == item.Id ? [LocalizedText.Create(l => $"{m.Name[l]} ({l.Pick("rare", "rare")})")]
            : m.Boss?.Drop == item.Id ? [LocalizedText.Create(l => $"{m.Name[l]} (boss)")] : Array.Empty<LocalizedText>())];

    private static List<LocalizedText> Uses(ItemDefinition item)
    {
        var uses = new List<LocalizedText>();
        void Add(bool holds, string fr, string en) { if (holds) uses.Add(L(fr, en)); }
        Add(item.Reach, "Frappe depuis l'arrière.", "Strikes from the back row.");
        Add(item.Ranged, "Arme à distance : atteint tous les ennemis.", "Ranged weapon: reaches every enemy.");
        Add(item.Weapon == "staff", "Ajoute son Palier aux sorts et aux soins.", "Adds its Tier to spells and healing.");
        Add(item.Weapon is "hammer" or "club", "Permet le balayage : deux ennemis d'un coup.", "Allows a sweep: two enemies in one swing.");
        Add(item.Kind == ItemKind.Extremity, "+1 en Défense en tout pour la tête, les mains et les pieds, dès la première pièce portée.", "+1 Defense in all for head, hands and feet, from the first piece worn.");
        if (item.Kind == ItemKind.Armor && item.Weight == ArmorWeight.Heavy)
            uses.Add(LocalizedText.Create(l => l.Pick("Discrétion défavorable. Réservée à ces classes : ", "Stealth is unfavorable. For these jobs only: ") + Join(Content.KnownJobs.Where(j => j.HeavyArmor).Select(j => j.Name))[l] + "."));
        if (item.Tower)
            uses.Add(LocalizedText.Create(l => l.Pick("Réservé à la classe ", "For one job only: ") + Join(Content.KnownJobs.Where(j => j.Skills.Contains("double-grip")).Select(j => j.Name))[l] + "."));
        Add(item.Kind == ItemKind.Accessory, "Ne fait rien par lui-même : on y fond une carte de monstre.", "Does nothing by itself: a monster card is fused into it.");
        Add(item.Hp is not null, $"Rend {item.Hp} PV.", $"Gives back {item.Hp} HP.");
        Add(item.Mp is not null, $"Rend {item.Mp} PM.", $"Gives back {item.Mp} MP.");
        Add(item.Cures, "Met fin à l'altération Empoisonné.", "Ends Poisoned.");
        Add(item.Frees, "Met fin à l'altération Paralysé.", "Ends Paralyzed.");
        Add(item.Remedies is not null, $"Sur {item.Remedies} ou plus au d10, met fin à une altération.", $"On {item.Remedies} or more on a d10, ends one condition.");
        Add(item.Restores, "Rend tous les PV et tous les PM, et met fin à toutes les altérations.", "Gives back all HP and MP, and ends every condition.");
        Add(item.Grows, "+1 niveau dans la classe active, qui n'apporte ni PV, ni PM, ni croissance. Mal vue.", "+1 level in the active job, which brings neither HP, MP nor growth. Frowned upon.");
        if (item.Remedy is { } remedy)
            uses.Add(LocalizedText.Create(l => l.Pick("Un Herboriste en prépare : ", "An Herbalist makes of it: ") + Content.Item(remedy).Name[l] + "."));
        Add(item.Food, "Se mange.", "Can be eaten.");
        if (Note(item.Id) is { } note)
            uses.Add(note);
        return uses;
    }

    private static LocalizedText? Note(string item) => item switch
    {
        "altar-orb" => L("Laissé par un gardien du cœur vaincu, il fonde un autel de guilde. Les nobles se le disputent.", "Left by a defeated heart guardian, it founds a guild altar. Nobles fight over it."),
        Catalog.BlankCard => L("Un autel de guilde dit de quelle espèce elle vient, et donc quel pouvoir elle porte.", "A guild altar tells which species it comes from, and so which power it holds."),
        "ruin-orb" => L("Brisé en combat, libère une magie d'attaque : 10 dégâts par niveau de l'utilisateur, sur une cible. Qui le brise en meurt.", "Broken in a fight, it releases attack magic: 10 damage per level of the user, on one target. Whoever breaks it dies of it."),
        "shell-monster-meat" => L("Un Drakéide doit en manger tous les dix jours.", "A Dragonkin must eat some every ten days."),
        "travel-food" => L("De quoi manger un jour : une nuit sans repas est une mauvaise nuit.", "Food for one day: a night without a meal is a rough night."),
        _ => null,
    };
}
