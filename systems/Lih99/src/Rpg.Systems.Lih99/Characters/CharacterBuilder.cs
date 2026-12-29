using Rpg.AI;
using Rpg.Localization;
using Rpg.Systems.Lih99.Definitions;

namespace Rpg.Systems.Lih99.Characters;

/// <summary>Creates sheets (RULES.md, 3): native heroes, pregenerated characters, recruits.</summary>
public static class CharacterBuilder
{
    /// <summary>Points added to the species' attributes, and the most in one.</summary>
    public const int Points = 3, MaximumPerAttribute = 2;

    public const string Villager = "villager", Explorer = "explorer";

    /// <summary>The attributes of a species with the points the player adds.</summary>
    public static Dictionary<Stat, int> Attributes(SpeciesDefinition species, IReadOnlyDictionary<Stat, int> added) =>
        Enum.GetValues<Stat>().ToDictionary(s => s, s => 3 + species.Attributes.GetValueOrDefault(s) + added.GetValueOrDefault(s));

    /// <summary>A native, at level 5: Villager (10 silver), or Explorer (5 silver, Villager 3). Club, clothes, mana stone, three days of food.</summary>
    public static CharacterSheet Native(string id, string name, SpeciesDefinition species, IReadOnlyDictionary<Stat, int> attributes, string start, string? trade)
    {
        bool explorer = start == Explorer;
        var sheet = new CharacterSheet
        {
            Id = id,
            Name = name,
            Species = species.Id,
            Attributes = attributes,
            ActiveJob = explorer ? Explorer : Villager,
            Jobs = explorer ? new Dictionary<string, JobLevel> { [Villager] = new(3), [Explorer] = new(5) } : new Dictionary<string, JobLevel> { [Villager] = new(5) },
            Trade = trade,
            Money = (explorer ? 5 : 10) * Terms.CopperPerSilver,
            ManaStone = 0,
            Deeds = explorer ? [Deeds.Labyrinth] : [],
        };
        return sheet.Receive("club", 1).Receive("worn-clothes", 1).Receive("travel-food", 3);
    }

    /// <summary>Someone brought from our world as they were (RULES.md, 12): a human, level 1 Villager, with a club and 3 silver, and no mana stone.</summary>
    public static CharacterSheet Arrival(string id, string name, IReadOnlyDictionary<Stat, int> attributes) => new CharacterSheet
    {
        Id = id,
        Name = name,
        Species = "human",
        Attributes = attributes,
        ActiveJob = Villager,
        Jobs = new Dictionary<string, JobLevel> { [Villager] = new(1) },
        Money = 3 * Terms.CopperPerSilver,
    }.Receive("club", 1);

    /// <summary>A person of the world with a job at a level, equipped for it: a companion.</summary>
    public static CharacterSheet Recruit(string name, SpeciesDefinition species, JobDefinition job, int level)
    {
        // The three points go to what the job lives on: its first growth attribute twice, the second once.
        var added = new Dictionary<Stat, int> { [job.Growth[0]] = 2, [job.Growth[1]] = 1 };
        var sheet = Native(TextKeys.Normalize(name).Replace(' ', '-'), name, species, Attributes(species, added), Villager, null) with
        {
            ActiveJob = job.Id,
            Money = 0,
            Deeds = [Deeds.Labyrinth, Deeds.Fight],
        };
        var jobs = new Dictionary<string, JobLevel> { [Villager] = new(5) };
        jobs[job.Id] = new JobLevel(level);
        sheet = sheet with { Jobs = jobs };
        var weapon = job.Id switch
        {
            "mage" or "priest" or "monk" or "grand-mage" or "high-priest" or "hermit" => "copper-staff",
            "outlaw" => "copper-axe",
            "explorer" or "herbalist" or "alchemist" => "copper-spear",
            "warrior" => "copper-axe",
            "knight" or "paladin" => "copper-long-sword",
            "assassin" => "copper-dagger",
            "beast-king" => "copper-short-sword",
            "master-blacksmith" => "copper-hammer",
            "blacksmith" => "copper-hammer",
            "dragon-knight" => "copper-two-handed-sword",
            "forest-ranger" => "simple-bow",
            "fisher" => "copper-spear",
            "farmer" or "villager" or "innkeeper" => "club",
            _ => "copper-short-sword",
        };
        return sheet.Receive(weapon, 1).Receive("leather-jacket", 1);
    }

    /// <summary>Someone to fight: as a recruit, with the equipment usual at their Rank where the catalog has it, and nothing else on them.</summary>
    public static CharacterSheet Person(string name, PersonFoe person)
    {
        var sheet = Recruit(name, Catalog.Instance.FindSpecies(person.Job.Unlock.Species ?? "human"), person.Job, person.Level);
        int tier = Ranks.UsualTier(Ranks.Of(person.Level));
        string Usual(string item) => item switch
        {
            _ when tier < 2 => item,
            "leather-jacket" => Jackets[tier - 1],
            "simple-bow" => $"{Metals[tier - 1]}-bow",
            _ when item.StartsWith("copper-", StringComparison.Ordinal) => Metals[tier - 1] + item["copper".Length..],
            _ => item,
        };
        var bare = sheet with { Items = new Dictionary<string, int>(), Equipped = new Dictionary<string, string>(), ManaStone = null };
        return sheet.Equipped.Values.Aggregate(bare, (worn, item) => worn.Receive(Usual(item), 1));
    }

    /// <summary>The metal of each Tier in the ids of the catalog, and the light armor of each.</summary>
    private static readonly string[] Metals = ["copper", "iron", "steel", "damascus", "mithril", "orichalcum"],
        Jackets = ["leather-jacket", "hard-leather-jacket", "lizard-leather-jacket", "dragon-leather-jacket", "mithril-shirt", "orichalcum-shirt"];

    /// <summary>What can be taken from them.</summary>
    public static IReadOnlyList<string> Equipment(PersonFoe person) => [.. Person("x", person).Equipped.Values];
}

/// <summary>Characters shipped with the system: four natives of level 5 who spent their first money on a weapon and a jacket.</summary>
public static class Pregenerated
{
    public const string Prefix = "pregen-";

    public static IReadOnlyList<CharacterSheet> All { get; } =
    [
        Make("maren", "Maren", "human", CharacterBuilder.Villager, "farming", "copper-short-sword", new() { [Stat.Str] = 1, [Stat.Vit] = 1, [Stat.Dex] = 1 }),
        Make("sive", "Sive", "catkin", CharacterBuilder.Explorer, null, "copper-spear", new() { [Stat.Vit] = 1, [Stat.Str] = 1, [Stat.Int] = 1 }),
        Make("dorrik", "Dorrik", "dwarf", CharacterBuilder.Villager, "forge", "copper-hammer", new() { [Stat.Agi] = 1, [Stat.Dex] = 2 }),
        Make("ilwen", "Ilwen", "elf", CharacterBuilder.Explorer, null, "simple-bow", new() { [Stat.Vit] = 1, [Stat.Dex] = 1, [Stat.Agi] = 1 }),
    ];

    public static bool IsPregenerated(string id) => All.Any(c => c.Id == id);

    /// <summary>Who each one is, beyond the sheet: what their portrait shows (<see cref="Portrait"/>). Adults, like everyone in the game.</summary>
    private static readonly Dictionary<string, LocalizedText> Descriptions = new()
    {
        [Prefix + "maren"] = new("Femme de vingt-quatre ans, fille de fermiers, cheveux châtains attachés à la hâte, hâlée par les champs, une épée courte en cuivre achetée avec ses premières économies.",
            "Woman of twenty-four, a farmers’ daughter, brown hair hastily tied back, tanned by the fields, a copper short sword bought with her first savings."),
        [Prefix + "sive"] = new("Femme-chat de vingt-trois ans, oreilles de chat noires, cheveux noirs courts, yeux verts attentifs, une lance en cuivre à la main, habituée aux couloirs des labyrinthes.",
            "Catkin woman of twenty-three, black cat ears, short black hair, watchful green eyes, a copper spear in hand, at home in the corridors of labyrinths."),
        [Prefix + "dorrik"] = new("Nain de trente ans, forgeron, large d’épaules, barbe rousse tressée roussie par endroits, un marteau de cuivre sur l’épaule.",
            "Dwarf man of thirty, a smith, broad-shouldered, a braided red beard singed in places, a copper hammer on his shoulder."),
        [Prefix + "ilwen"] = new("Elfe d’apparence jeune mais adulte, longs cheveux blond cendré noués, regard gris et calme, un arc simple à la main.",
            "Elf woman, young-looking but grown, long ash-blond hair tied back, calm grey eyes, a simple bow in hand."),
    };

    /// <summary>Who a pregenerated character is, beyond their sheet; null for any other id.</summary>
    public static LocalizedText? Description(string id) => Descriptions.GetValueOrDefault(id);

    /// <summary>
    /// The portrait shipped with a pregenerated character (embedded <c>Characters/Portraits/&lt;name&gt;.jpg</c>, drawn by
    /// <c>tools/pictures.py</c>); null for any other id. Copied into each game they start.
    /// </summary>
    public static GeneratedImage? Portrait(string id) => IsPregenerated(id)
        ? GeneratedImage.Embedded(typeof(Pregenerated).Assembly, $"Rpg.Systems.Lih99.Portraits.{id[Prefix.Length..]}.jpg")
        : null;

    /// <summary>The second member of a simulated or tested party: Sive the Explorer, or Maren for an Explorer.</summary>
    public static CharacterSheet CompanionFor(CharacterSheet hero) => hero.ActiveJob == CharacterBuilder.Explorer ? All[0] : All[1];

    private static CharacterSheet Make(string id, string name, string species, string start, string? trade, string weapon, Dictionary<Stat, int> added)
    {
        var definition = Catalog.Instance.FindSpecies(species);
        var sheet = CharacterBuilder.Native(Prefix + id, name, definition, CharacterBuilder.Attributes(definition, added), start, trade);
        var bought = new[] { weapon, "leather-jacket" }.Where(i => start == CharacterBuilder.Villager || i == weapon).ToList();
        foreach (var item in bought)
            sheet = sheet.Receive(item, 1) with { Money = sheet.Money - Catalog.Instance.Item(item).Price };
        return sheet;
    }
}
