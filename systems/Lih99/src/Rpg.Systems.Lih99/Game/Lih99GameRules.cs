using System.Text.Json;
using Rpg.Game.Adventures;
using Rpg.Game.Images;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.Storage;
using Rpg.Localization;
using Rpg.Systems.Lih99.Characters;
using Rpg.Systems.Lih99.Combat;
using Rpg.Systems.Lih99.Definitions;

namespace Rpg.Systems.Lih99.Game;

/// <summary>What LIH99 brings to the game master loop.</summary>
public sealed partial class Lih99GameRules : IGameRules
{
    /// <summary>The terrain of a labyrinth's floors: setting foot there is a deed.</summary>
    public const string LabyrinthTerrain = "labyrinth";

    private readonly Lazy<IReadOnlyList<WorldDefinition>> _worlds;
    private readonly Lazy<IReadOnlyList<Adventure>> _adventures;
    private readonly Lazy<IReadOnlyList<CampaignDefinition>> _campaigns;
    private readonly Lazy<Lih99Quests> _quests;

    private static readonly Lazy<ShippedPictures> ShippedPictures = new(() => Rpg.Game.Images.ShippedPictures.Load(typeof(Lih99GameRules).Assembly, "Rpg.Systems.Lih99.Pictures.json"));

    public ShippedPictures Pictures => ShippedPictures.Value;

    /// <summary>The picture of a creature, for the views of a fight.</summary>
    internal static string? PictureOf(string? creature) => ShippedPictures.Value.Creature(creature);

    private Lih99GameRules()
    {
        var content = new EmbeddedContent(typeof(Lih99GameRules).Assembly, "Rpg.Systems.Lih99");
        _worlds = new(() => content.Worlds(this));
        _adventures = new(() => content.Adventures(this));
        _campaigns = new(() => content.Campaigns(this));
        _quests = new(() => new Lih99Quests(content.QuestFrames()));
    }

    public static Lih99GameRules Instance { get; } = new();

    public string SystemId => Lih99System.SystemId;
    public LocalizedText Name => Lih99System.Instance.Name;
    public LocalizedText? Attribution => Lih99System.Instance.Attribution;

    public IReadOnlyList<Adventure> Adventures => _adventures.Value;
    public IReadOnlyList<WorldDefinition> Worlds => _worlds.Value;
    public IReadOnlyList<CampaignDefinition> Campaigns => _campaigns.Value;

    /// <summary>Generic quests embedded in this assembly (Content/Quests/*.json).</summary>
    public Rpg.Game.Quests.IQuestRules Quests => _quests.Value;

    /// <summary>The state of whoever committed a crime of blood (RULES.md, 9.3), until a pardon.</summary>
    public const string OutlawState = "outlaw";

    public IReadOnlyList<HeroState> HeroStates { get; } = [new(OutlawState, Catalog.Instance.Job("outlaw").Name)];

    private static readonly Lazy<IReadOnlyList<GlossaryCategory>> Categories = new(Lih99Glossary.Categories);
    private static readonly Lazy<CompendiumIndex> Compendium = new(Lih99Glossary.Index);

    public IReadOnlyList<GlossaryCategory> Glossary => Categories.Value;

    public GlossaryArticle? GlossaryArticle(string category, string id) => Lih99Glossary.Article(category, id);

    public IReadOnlyList<CompendiumLink> CompendiumLinks(LocalizedText text) => Compendium.Value.LinksIn(text);

    public LocalizedText GmGuidelines { get; } = new(
        """
        Règles (LIH99) :
        - Les règles sont des lois du monde : les habitants parlent de classes, de niveaux et de compétences, comme du temps qu'il fait. Mais personne ne voit un niveau, un attribut, des PV ni des PX, ni les siens ni ceux d'un autre : aucun PNJ ne donne de chiffre. La carte d'âme montre nom, âge, classe active et statut légal, rien de plus.
        - Test (request_check) : 2d10 + attribut + aptitude contre une difficulté : Facile 10, Normal 13, Difficile 16, Très difficile 20, Héroïque 25, Légendaire 30. Force : soulever, forcer. Vitalité : tenir, résister au poison. Agilité : courir, se cacher, grimper. Dextérité : gestes précis. Intelligence : savoir, remarquer, déduire. Esprit : volonté, convaincre, intimider, soigner. Choisis le domaine de la tâche : le moteur sait si la classe du personnage le couvre.
        - Pas de test pour ce qui va de soi, ni pour ce qui n'a pas de conséquence.
        - Labyrinthes : vivants, sans autre lumière que celle de leurs parois ; les monstres de l'étage N sont de niveau N. Un monstre vaincu se change en fumée et laisse un objet : ni cadavre, ni prisonnier, ni discussion. Les monstres ne parlent pas ; un cercle de lumière annonce leur magie. Hors d'un labyrinthe, un monstre est toujours de niveau 1 et n'attaque pas le premier, sauf si le labyrinthe déborde.
        - Explorer un étage au-delà de ce que la scène prévoit : explore_labyrinth, un tronçon à la fois ; le moteur tient la jauge et dit ce qui arrive. Étage exploré en entier et bien trop facile pour le groupe : hunt.
        - Cartes de monstre : une carte vierge se nomme à un autel de guilde (identify_card), un Forgeron la fond dans un objet (fuse_card). L'échec est fréquent et personne ne sait pourquoi : on parle de chance. Un Forgeron du groupe forge avec ses matériaux (forge_item).
        - Un corps laissé dans un labyrinthe disparaît dans l'heure. Les morts ne reviennent jamais.
        - Dans un labyrinthe, personne ne se fie à un inconnu : ni témoin ni corps, et certains y tuent les gens isolés. Les rares rencontres d'autres gens au hasard sont tirées par explore_labyrinth ; un blessé trouvé là se soigne par tend_wounded.
        - Pas de mercenaires : personne ne rejoint le personnage pour de l'argent, une solde ou une part de butin, ni comme compagnon, ni pour un moment. Les trahisons sont courantes dans les labyrinthes, tout le monde le sait : une telle offre est refusée, ou celui qui l'accepte est un traître. On se fie à ses esclaves, dont le lien répond, et à qui a déjà fait ses preuves ou partage la même cause. Ne propose jamais d'embaucher.
        - Un labyrinthe n'est jamais à la mesure du groupe : au joueur de se renseigner (cartes des Explorateurs, buy_labyrinth_map ; ceux qui sont descendus) et de changer de labyrinthe s'il le faut. Le premier à vaincre le boss d'un étage que personne n'avait atteint touche une prime du seigneur (claim_floor_reward).
        - Combat (start_combat) : dès qu'un affrontement avec des monstres est inévitable. Un adulte de niveau 5 armé et protégé vaut à peu près un monstre d'étage 1 ou 2 ; plus que cela est dangereux. Ne raconte ni coup ni blessure toi-même. Contre des personnes : fight_people, avec la raison que la loi en retiendra ; un vaincu est à terre et vivant le plus souvent, et c'est le joueur qui décide de son sort (decide_fate). Beaucoup de gens préfèrent parler, fuir ou se rendre que mourir.
        - Loi : qui tue ou vole avec violence un habitant sans raison légitime devient Hors-la-loi (record_crime hors combat), témoin ou non ; plus rien ne le protège, les gardes lisent sa carte, et seul un noble ou le temple le pardonne (pardon). Les Chevaliers paient la carte d'âme d'un Hors-la-loi mort (claim_bounty). Un duel est légal entre gens libres, sous les yeux des Chevaliers, à un contre un.
        - Classes : une classe nouvelle commence au niveau 1, tout le monde le sait et le dit avant l'offrande. On en change à l'autel de la guilde de cette classe (change_job), ou au lointain temple de l'Oracle, où l'on ne choisit pas (consult_oracle). Un rêve étrange rapporté par le moteur est un indice : raconte-le tel quel, sans l'expliquer. Tu ne sais pas ce qui débloque une classe : tu ne peux que rapporter ce que les gens racontent. Ne dis jamais au joueur qu'une classe est débloquée. record_deed note en silence certaines premières fois.
        - Une exception, l'Épicurien (réservé aux Humains, mal vu, guilde discrète) : c'est toi qui décides. Quand un personnage s'est vraiment abandonné aux plaisirs de la vie dans une scène de tranche de vie (festin, ivresse, fête jusqu'à l'aube, nuit en galante compagnie entre adultes consentants…), note-le par record_deed ; un verre ou un bon repas n'y suffit pas. Raconte la scène selon les réglages de la partie et ce que tu peux écrire : une ellipse suffit, les détails passés sous silence comptent autant. Ne pousse jamais le joueur vers une telle scène.
        - Argent : 1 or = 100 argent, 1 argent = 100 cuivre. Une journée de travail : 2 d'argent ; un pain : 8 de cuivre ; une nuit d'auberge : 2 d'argent et 60 de cuivre. Le personnage est libre et doit 10 d'or d'impôt chaque hiver. Le monde est rude : un chasseur ordinaire met des années à épargner 15 d'or, le prix d'un esclave capable de se battre, et les premiers étages ne paient pas l'entrée. L'argent rapide se paie en danger (bandits, étages profonds) ou vient d'une chance rare que la campagne prévoit : ne distribue pas d'or pour un petit service, et dis le danger d'une grosse prime.
        - Tous les personnages sont adultes.
        """,
        """
        Rules (LIH99):
        - The rules are laws of the world: its inhabitants talk about jobs, levels and skills as they do about the weather. But nobody sees a level, an attribute, HP or XP, neither their own nor anyone's: no NPC gives a figure. The Soul Card shows name, age, active job and legal standing, nothing more.
        - Check (request_check): 2d10 + attribute + aptitude against a difficulty: Easy 10, Normal 13, Hard 16, Very hard 20, Heroic 25, Legendary 30. Strength: lifting, forcing. Vitality: enduring, resisting poison. Agility: running, hiding, climbing. Dexterity: precise work. Intelligence: knowing, noticing, deducing. Spirit: willpower, persuading, intimidating, tending. Choose the field of the task: the engine knows whether the character's job covers it.
        - No check for what goes without saying, nor for what has no consequence.
        - Labyrinths: alive, with no light but that of their walls; the monsters of floor N are level N. A defeated monster turns into smoke and leaves an item: no corpse, no prisoner, no talk. Monsters do not speak; a circle of light announces their magic. Outside a labyrinth, a monster is always level 1 and does not attack first, unless the labyrinth overflows.
        - Exploring a floor beyond what the scene plans: explore_labyrinth, one stretch at a time; the engine keeps the track and says what happens. A floor explored in full and far too easy for the party: hunt.
        - Monster cards: a blank card is named at a guild's altar (identify_card), a Blacksmith melts it into an item (fuse_card). Failure is frequent and nobody knows why: people speak of luck. A Blacksmith of the party forges with their materials (forge_item).
        - A body left in a labyrinth is gone within the hour. The dead never come back.
        - In a labyrinth, nobody trusts a stranger: neither witness nor body, and some kill lone people there. The rare chance meetings with other people are drawn by explore_labyrinth; a wounded person found there is tended with tend_wounded.
        - No mercenaries: nobody joins the character for money, a wage or a share of the loot, neither as a companion nor for a while. Betrayals are common in labyrinths and everyone knows it: such an offer is turned down, or whoever takes it is a traitor. People trust their slaves, whose bond answers for them, and those who have already proven themselves or share the same cause. Never suggest hiring.
        - A labyrinth is never fitted to the party: the player finds out (the Explorers' maps, buy_labyrinth_map; those who went down) and changes labyrinth if need be. The first to defeat the boss of a floor nobody had reached earns a bounty from the lord (claim_floor_reward).
        - Fight (start_combat): as soon as a clash with monsters cannot be avoided. A level 5 adult with a weapon and armor is worth about one monster of floor 1 or 2; more than that is dangerous. Never tell blows or wounds yourself. Against people: fight_people, with the reason the law will see in it; the defeated are down and mostly alive, and the player decides their fate (decide_fate). Many people would rather talk, run or yield than die.
        - Law: whoever kills or violently robs an inhabitant without lawful reason becomes an Outlaw (record_crime outside a fight), witness or not; nothing protects them any more, guards read their card, and only a noble or the temple pardons them (pardon). The Knights pay for the Soul Card of a dead Outlaw (claim_bounty). A duel is lawful between free people, under the eyes of the Knights, one against one.
        - Jobs: a new job starts at level 1, everyone knows it and says so before the fee is paid. One changes at the altar of that job's guild (change_job), or at the Oracle's distant temple, where one does not choose (consult_oracle). A strange dream reported by the engine is a clue: tell it as is, without explaining it. You do not know what unlocks a job: you can only report what people say. Never tell the player that a job is unlocked. record_deed silently notes certain first times.
        - One exception, the Epicurean (Humans only, frowned upon, a discreet guild): you decide. When a character truly gave themselves up to the pleasures of life in a slice-of-life scene (a feast, drunkenness, a celebration until dawn, a night in amorous company between consenting adults…), note it with record_deed; a drink or a good meal is not enough. Tell the scene within the game's settings and what you are able to write: an ellipsis is enough, details left unsaid count just as much. Never push the player towards such a scene.
        - Money: 1 gold = 100 silver, 1 silver = 100 copper. A day's work: 2 silver; a loaf: 8 copper; a night at an inn: 2 silver and 60 copper. The character is free and owes a tax of 10 gold every winter. The world is harsh: an ordinary hunter takes years to save 15 gold, the price of a slave able to fight, and the first floors do not pay for the entry. Fast money is paid for in danger (bandits, deep floors) or comes from a rare stroke of luck the campaign plans: hand out no gold for a small favor, and tell the danger of a large bounty.
        - Every character is an adult.
        """);

    public LocalizedText GmReminder { get; } = new(
        "Aucun PNJ ne donne de niveau ni de chiffre de règles. Les monstres vaincus partent en fumée.",
        "No NPC gives a level or a rules figure. Defeated monsters go up in smoke.");

    // ───── Characters ─────

    public IPlayerCharacter LoadCharacter(JsonElement state) =>
        new Lih99Character(state.Deserialize<CharacterSheet>(CharacterSheet.JsonOptions) ?? throw new InvalidDataException("Empty character."));

    public IPartyRules Party(Party party) => new Lih99Party(party);

    public ICharacterStore Characters(IDocumentStore store) => new CharacterStore(store);

    /// <summary>Jobs a recruit may have: people met in the first cities.</summary>
    private static readonly IReadOnlyList<string> RecruitJobs = ["warrior", "swordsman", "explorer", "monk", "mage", "priest", "herbalist", "villager",
        "blacksmith", "beast-warrior", "fisher", "dragon-knight", "forest-ranger", "innkeeper"];

    public IReadOnlyList<string> RecruitClasses(Language language) => [.. RecruitJobs.Select(id => Catalog.Instance.Job(id).Name[language])];

    public IReadOnlyList<GmActionParameter> RecruitParameters(Language language) =>
        [
            new("species", GmSchema.Enum(Catalog.Instance.Species.Select(s => s.Name[language])), new("L'espèce du PNJ", "The NPC's species")),
            new("bond", GmSchema.Enum([Bond[language], FreeCompanion[language]]), new("Esclave du personnage (acheté, donné, légué ; après write_bond, ou avec lui), ou libre : quelqu'un qui a déjà fait ses preuves à ses côtés, lui doit la vie ou partage sa cause ; jamais pour un salaire, un prix ou une part", "The character's slave (bought, given, bequeathed; after write_bond, or with it), or free: someone who has already proven themselves at their side, owes them their life or shares their cause; never for a wage, a price or a share"), true),
        ];

    /// <summary>The species asked for; unsaid, that of a racial job, else a Human.</summary>
    private static SpeciesDefinition? SpeciesOf(Recruit recruit) => recruit.Option("species") is not { } text ? Catalog.Instance.FindSpecies(JobSpecies(recruit) ?? "human")
        : Catalog.Instance.Species.FirstOrDefault(s => s.Id == text || Terms.Same(text, s.Name));

    private static string? JobSpecies(Recruit recruit) => Catalog.Instance.FindJob(recruit.Class)?.Unlock.Species;

    public LocalizedText? ValidateRecruit(Recruit recruit)
    {
        if (SpeciesOf(recruit) is not { } species)
            return new($"Espèce inconnue : « {recruit.Option("species")} ».", $"Unknown species: \"{recruit.Option("species")}\".");
        return JobSpecies(recruit) is not { } people || people == species.Id ? null : LocalizedText.Create(l => l.Pick(
            $"La classe {recruit.Class} est réservée à l'espèce {Catalog.Instance.FindSpecies(people).Name[l]}.", $"The {recruit.Class} job belongs to one species: {Catalog.Instance.FindSpecies(people).Name[l]}."));
    }

    public IPlayerCharacter? CreateCompanion(Recruit recruit) => Catalog.Instance.FindJob(recruit.Class) is { } job && RecruitJobs.Contains(job.Id) && SpeciesOf(recruit) is { } species
        ? new Lih99Character(CharacterBuilder.Recruit(recruit.Name, species, job, recruit.Level) with { Owner = IsSlaveRecruit(recruit) ? Rpg.Game.Rules.Party.HeroId : null }) : null;

    /// <summary>Whoever goes along without joining (villagers defending their own, never a hired band) fights too, as someone of a job.</summary>
    public IReadOnlyList<string> FollowerRoles(Language language) => RecruitClasses(language);

    /// <summary>A grown native is level 5 at least; beside a stronger hero, their level.</summary>
    public string? FollowerCreature(string role, int heroLevel) => RecruitJobs.Select(Catalog.Instance.Job).FirstOrDefault(j => Terms.Same(role, j.Name)) is { } job
        ? $"{job.Id}-{Math.Clamp(heroLevel, 5, PersonFoe.MaximumLevel)}" : null;

    public IReadOnlyList<string> OwnOptions { get; } = [Rpg.Game.GameOptions.FormationFightsId];

    /// <summary>The hero starts alone: companions are met, freed, bought or bequeathed during the game (RULES.md, 7.2).</summary>
    public bool StartsWithCompanions => false;

    public IReadOnlyList<CompanionTacticsOption> CompanionTactics { get; } =
    [
        new(Tactics.Balanced, new("Équilibré", "Balanced"), new("Soigne qui est en danger, frappe avec ses compétences sans vider ses PM", "Heals who is in danger, strikes with skills without running out of MP")),
        new(Tactics.Cautious, new("Prudent", "Cautious"), new("Blessé, se met à l'arrière et se défend", "Once hurt, moves to the back row and defends")),
        new(Tactics.Thrifty, new("Économe", "Thrifty"), new("Garde ses PM : armes et médicaments seulement", "Saves MP: weapons and medicines only")),
    ];

    public ITradeRules? Trade { get; } = new Lih99Trade();

    public IReadOnlyList<Terrain> Terrains { get; } =
    [
        new(LabyrinthTerrain, new("labyrinthe", "labyrinth"), Outdoors: false)
        {
            Guidance = new("Parois tièdes qui luisent faiblement ; l'air bouge comme un souffle. Rien n'y vit que les monstres.", "Warm walls with a faint glow; the air moves like a breath. Nothing lives there but monsters."),
        },
        new("road", new("route", "road")) { Color = "#b59a6a" }, new("fields", new("champs", "fields")) { Color = "#c3b254" },
        new("forest", new("forêt", "forest")) { Color = "#4f8a4c" }, new("hills", new("collines", "hills")) { Color = "#b08a4e" },
        new("town", new("ville", "town")) { Color = "#b5765a" }, new("indoors", new("intérieur", "indoors"), Outdoors: false),
    ];

    public IReadOnlyList<GmAction>? NameFoe(GmAction action, string creature, string name) =>
        action.Type is StartCombat or FightPeople && ValidateFight(action) is null && ParseFoes(action).Foe.Id == creature ? FoeGroups.NameOne(action, name) : null;

    // ───── Content checks ─────

    public LocalizedText? ValidateRoll(GmAction roll) => roll.Type switch
    {
        RequestCheck => CheckRequest.Parse(roll, out _),
        Hazard => HazardRequest.Parse(roll, out _),
        _ => new($"Un test prévu est un request_check ou un hazard, pas « {roll.Type} ».", $"A planned roll is a request_check or a hazard, not \"{roll.Type}\"."),
    };

    public LocalizedText? ValidateReward(GmAction grant) => grant.Type switch
    {
        AwardXp => grant.GetInt("amount") is >= 1 and <= 10_000 ? null : new("award_xp : « amount » de 1 à 10 000.", "award_xp: \"amount\" from 1 to 10,000."),
        GiveMoney => ParseMoney(grant) is null ? new("give_money : « amount » et « currency » (copper, silver, gold).", "give_money: \"amount\" and \"currency\" (copper, silver, gold).") : null,
        GiveItem => Catalog.Instance.FindItem(grant.GetText("item")) is null ? new($"give_item : objet inconnu « {grant.GetText("item")} ».", $"give_item: unknown item \"{grant.GetText("item")}\".") : null,
        RecordDeed => ParseDeed(grant) is null ? new("record_deed : « deed » inconnu.", "record_deed: unknown \"deed\".") : null,
        _ => new($"« {grant.Type} » n'est pas une récompense.", $"\"{grant.Type}\" is not a reward."),
    };

    public LocalizedText? ValidateConsequence(GmAction consequence) => consequence.Type == Hazard ? HazardRequest.Parse(consequence, out _)
        : new($"Une conséquence d'échec est un hazard, pas « {consequence.Type} ».", $"A consequence on failure is a hazard, not \"{consequence.Type}\".");

    /// <summary>Nobody goes down for money (RULES.md, 7.1): only a slave is bought. No recruit of the content has a price either (<see cref="IGameRules.ValidateHire"/>).</summary>
    public LocalizedText? RefusesHire(Recruit? recruit) => recruit is not null && IsSlaveRecruit(recruit) ? null : new(
        "personne ne se loue pour descendre ni pour se battre. Les trahisons sont courantes dans les labyrinthes, et nul ne croit à la loyauté d'un mercenaire : l'offre est refusée, ou cache un piège. Seul un esclave s'achète",
        "nobody is hired to go down or to fight. Betrayals are common in labyrinths, and no one believes in a mercenary's loyalty: the offer is turned down, or hides a trap. Only a slave is bought");

    public LocalizedText? DescribeAction(GmAction action) => action.Type switch
    {
        RequestCheck => CheckRequest.Parse(action, out var check) is null ? check!.Describe() : null,
        Hazard => HazardRequest.Parse(action, out var hazard) is null ? hazard!.Describe() : null,
        _ => null,
    };

    public LocalizedText? ValidateEncounter(IReadOnlyList<AdventureFoe> foes)
    {
        var people = foes.Where(f => Catalog.Instance.FindCreature(f.Creature) is PersonFoe).ToList();
        var monsters = foes.Except(people).ToList();
        if (people.Sum(f => f.Count) > PersonFoe.MaximumInFight)
            return TooManyPeople;
        if (monsters.Count == 0)
            return null;
        int floor = monsters.Max(f => Catalog.Instance.FindCreature(f.Creature)!.Level);
        return monsters.Sum(f => f.Count) > MonsterStats.MaximumInFight(floor) ? TooMany(floor) : null;
    }

    public LocalizedText? ValidateFoe(AdventureFoe foe) => Catalog.Instance.FindCreature(foe.Creature) is not { } monster
        ? new($"Monstre inconnu : « {foe.Creature} » (« <espèce>-<étage> », « boss-<espèce>-<étage> »).", $"Unknown monster: \"{foe.Creature}\" (\"<species>-<floor>\", \"boss-<species>-<floor>\").")
        : monster is PersonFoe ? foe.Count is >= 1 and <= PersonFoe.MaximumInFight ? null : TooManyPeople
        : foe.Count < 1 ? new($"{foe.Creature} : 1 monstre au moins.", $"{foe.Creature}: 1 monster at least.")
        : TooManyBosses(monster.Level, foe.Count, monster.Boss, monster is MonsterStats { Guardian: true }) is { } bosses ? bosses
        : foe.Count > MonsterStats.MaximumInFight(monster.Level) ? TooMany(monster.Level) : null;

    public LocalizedText DescribeFoe(AdventureFoe foe) => Catalog.Instance.FindCreature(foe.Creature) is PersonFoe person
        ? LocalizedText.Create(l => l.Pick($"{foe.Count} × {person.Name[l]} : {FightPeople} job « {person.Name[l]} », level {person.Level}, count {foe.Count}", $"{foe.Count} × {person.Name[l]}: {FightPeople} job \"{person.Name[l]}\", level {person.Level}, count {foe.Count}"))
        : Catalog.Instance.FindCreature(foe.Creature) is not MonsterStats monster ? LocalizedText.Invariant($"{foe.Count} × {foe.Creature}")
        : LocalizedText.Create(l => l.Pick(
            $"{foe.Count} × {monster.Name[l]} (étage {monster.Level}) : start_combat monster « {monster.Species.Name[l]} », level {monster.Level}, count {foe.Count}, kind « {KindName(monster)[l]} »",
            $"{foe.Count} × {monster.Name[l]} (floor {monster.Level}): start_combat monster \"{monster.Species.Name[l]}\", level {monster.Level}, count {foe.Count}, kind \"{KindName(monster)[l]}\""));

    public LocalizedText DescribeCreature(string creature) => Catalog.Instance.FindCreature(creature)?.Describe() ?? LocalizedText.Invariant(creature);

    /// <summary>The floors whose monsters the editor lists: beyond, the same species come back and their ids follow the same pattern.</summary>
    private const int ListedFloors = 50;

    public IReadOnlyList<string> Creatures { get; } =
    [
        .. new[] { 5, 10, 15, 20, 30 }.SelectMany(level => Catalog.Instance.KnownJobs.Select(j => new PersonFoe(j, level).Id)),
        .. Enumerable.Range(MonsterStats.MinimumLevel, ListedFloors).SelectMany(level => Catalog.Instance.Monsters.Where(m => Catalog.Walks(m, level, false)).Select(m => new MonsterStats(m, level, false).Id)),
        .. Enumerable.Range(MonsterStats.MinimumLevel, ListedFloors).SelectMany(level => Catalog.Instance.Monsters.Where(m => MonsterStats.IsHome(m, level)).Select(m => new MonsterStats(m, level, true).Id)),
    ];

    /// <summary>A scene written during a game: no boss, ordinary monsters a party of these levels beats (levels − 3), one per member and one more.</summary>
    public IReadOnlyList<LocalizedText> ValidateGeneratedScene(AdventureScene scene, IReadOnlyList<int> levels)
    {
        var (floor, count, xp) = GeneratedBounds(levels);
        var errors = new List<LocalizedText>();
        foreach (var encounter in scene.Encounters)
        {
            var monsters = encounter.Foes.Select(f => (Foe: f, Monster: Catalog.Instance.FindCreature(f.Creature))).ToList();
            if (monsters.Any(m => m.Monster is { Boss: true }))
                errors.Add(new("Pas de boss dans une scène improvisée.", "No boss in an improvised scene."));
            if (monsters.Any(m => m.Monster is PersonFoe && m.Monster.Level > floor + 4))
                errors.Add(new($"Personnes de niveau {floor + 4} au plus.", $"People of level {floor + 4} at most."));
            if (monsters.Any(m => m.Monster is MonsterStats && m.Monster.Level > floor))
                errors.Add(new($"Monstres d'étage {floor} au plus.", $"Monsters of floor {floor} at most."));
            if (monsters.Sum(m => m.Foe.Count) > count)
                errors.Add(new($"{count} adversaires au plus par combat.", $"{count} foes per fight at most."));
        }
        int granted = scene.PlannedRewards.SelectMany(r => r.Grants).Where(g => g.TryGetProperty("type", out var type) && type.GetString() == AwardXp && g.TryGetProperty("amount", out _))
            .Sum(g => g.GetProperty("amount").TryGetInt32(out int amount) ? amount : 0);
        if (granted > xp)
            errors.Add(new($"{xp} PX de récompense au plus.", $"{xp} XP of rewards at most."));
        return errors;
    }

    private static (int Floor, int Count, int Xp) GeneratedBounds(IReadOnlyList<int> levels)
    {
        int level = levels.Count == 0 ? 5 : levels.Min();
        int floor = Math.Clamp(level - 4, 1, MonsterStats.DeepestFloor);
        return (floor, Math.Clamp(levels.Count, 1, MonsterStats.MaximumInFight(floor)), 50 * floor);
    }

    public LocalizedText GeneratedSceneGuide(IReadOnlyList<int> levels)
    {
        var (floor, count, xp) = GeneratedBounds(levels);
        return new($"Combats : {count} monstre(s) d'étage {floor} au plus, ou {count} personne(s) de niveau {floor + 4} au plus (« <classe>-<niveau> »), jamais de boss. Récompenses : {xp} PX au plus.", $"Fights: {count} monster(s) of floor {floor} at most, or {count} person(s) of level {floor + 4} at most (\"<job>-<level>\"), never a boss. Rewards: {xp} XP at most.");
    }

    public LocalizedText AuthoringGuide => LocalizedText.Create(l => l.Pick(
        "Système LIH99.\n- Monstres (\"creature\") : « <espèce>-<étage> », « boss-<espèce>-<étage> » ou « guardian-<espèce>-<étage> » (gardien du cœur, au dernier étage d'un labyrinthe, qui meurt avec lui), étages 1 à 99 ; espèces, avec leurs étages (elles reviennent toutes, évoluées, 33 étages plus bas) : ",
        "LIH99 system.\n- Monsters (\"creature\"): \"<species>-<floor>\", \"boss-<species>-<floor>\" or \"guardian-<species>-<floor>\" (heart guardian, on the last floor of a labyrinth, which dies with it), floors 1 to 99; species, with their floors (they all come back, evolved, 33 floors deeper): ")
        + string.Join(", ", Catalog.Instance.Monsters.Select(m => $"{m.Id} ({m.Name[l]}, {m.FirstFloor}–{m.LastFloor})"))
        + l.Pick(". Classes : ", ". Jobs: ") + string.Join(", ", Catalog.Instance.KnownJobs.Select(j => j.Id))
        + l.Pick(
            """
            . Hors d'un labyrinthe : étage 1.
            - Nombre de monstres d'un combat, au plus et toutes espèces confondues : 1 à l'étage 1, 2 aux étages 2 et 3, 3 aux étages 4 à 7, 4 aux étages 8 à 15, 5 aux étages 16 à 31, 6 aux étages 32 à 63, 7 ensuite (l'étage du monstre le plus profond). Au-delà, l'aventure est refusée.
            - Salle du boss : le boss seul aux étages 1 à 11, avec 1 monstre de l'étage aux étages 12 à 22, 2 aux étages 23 à 33, puis 2 boss.
            - Un labyrinthe n'est jamais ajusté au groupe : le nombre de monstres ne dépend que de l'étage, et c'est au joueur de se renseigner et de choisir où descendre. Repères : deux personnages de niveau 5 équipés battent un ou deux monstres d'étage 1 ou 2 ; trois à la fois les mettent en danger ; un boss d'étage 1 demande quatre personnages.
            - Un labyrinthe du monde porte ses données sur son lieu (celui des étages, terrain "labyrinth") : "rules": { "labyrinth": { "floors": 22, "reached": 20, "species": [espèce de l'étage 1, de l'étage 2…] } } ; "floors" sa profondeur (secrète, le cœur au dernier étage), "reached" l'étage le plus profond jamais atteint (on vend les cartes jusqu'à 90 % de celui-ci), "species" une espèce par étage jusqu'au 33ᵉ au plus, onze de chaque tranche (1–11, 12–22, 23–33) dans l'ordre qu'on veut. Le moteur en tire les rencontres ; ne recopie pas ces espèces dans la description.
            - "recruit" : jamais de "cost" ni de salaire ou de part dans "terms" (personne ne se loue, les trahisons sont courantes) ; "options" : { "species", "bond" : { "fr": "esclave", "en": "slave" } ou { "fr": "libre", "en": "free" } }, un compagnon libre ayant une raison crédible d'être loyal.
            - Personnes à combattre ("creature") : « <classe>-<niveau> » (« outlaw-8 », « warrior-12 »), 6 au plus ; un personnage de niveau 5 vaut une personne de niveau 5. Seul un Hors-la-loi (outlaw) peut être tué ou dépouillé sans crime. Pas de PX pour elles : prévoir une récompense.
            - Test prévu : { "type": "request_check", "attribute": "Agility", "field": "labyrinths", "difficulty": "Normal" } ; attributs Strength, Vitality, Agility, Dexterity, Intelligence, Spirit ; difficultés Easy, Normal, Hard, Very hard, Heroic, Legendary ; domaines ("field", ou "none") :
            """,
            """
            . Outside a labyrinth: floor 1.
            - Number of monsters in a fight, at most and all species together: 1 on floor 1, 2 on floors 2 and 3, 3 on floors 4 to 7, 4 on floors 8 to 15, 5 on floors 16 to 31, 6 on floors 32 to 63, then 7 (the floor of the deepest monster). Beyond that, the adventure is refused.
            - Boss room: the boss alone on floors 1 to 11, with 1 monster of the floor on floors 12 to 22, 2 on floors 23 to 33, then 2 bosses.
            - A labyrinth is never fitted to the party: how many monsters depends on the floor only, and it is up to the player to find out and choose where to go down. Landmarks: two equipped level 5 characters beat one or two monsters of floor 1 or 2; three at once put them in danger; a boss of floor 1 asks for four characters.
            - A labyrinth of the world carries its data on its place (that of the floors, terrain "labyrinth"): "rules": { "labyrinth": { "floors": 22, "reached": 20, "species": [species of floor 1, of floor 2…] } }; "floors" its depth (secret, the heart on the last floor), "reached" the deepest floor ever reached (maps are sold down to 90 % of it), "species" one species per floor up to the 33rd at most, eleven from each band (1–11, 12–22, 23–33) in any order. The engine draws the encounters from it; do not copy these species into the description.
            - "recruit": never a "cost", nor a wage or a share in "terms" (nobody is for hire, betrayals are common); "options": { "species", "bond": { "fr": "esclave", "en": "slave" } or { "fr": "libre", "en": "free" } }, a free companion having a credible reason to be loyal.
            - People to fight ("creature"): "<job>-<level>" ("outlaw-8", "warrior-12"), 6 at most; a level 5 character is worth a level 5 person. Only an Outlaw may be killed or stripped without crime. No XP for them: plan a reward.
            - Planned check: { "type": "request_check", "attribute": "Agility", "field": "labyrinths", "difficulty": "Normal" }; attributes Strength, Vitality, Agility, Dexterity, Intelligence, Spirit; difficulties Easy, Normal, Hard, Very hard, Heroic, Legendary; fields ("field", or "none"):
            """).TrimEnd() + " " + string.Join(", ", Catalog.Instance.Fields.Select(f => f.Id))
        + l.Pick(
            """
            .
            - Conséquence d'échec : { "type": "hazard", "damage": "1d6", "resist": "Agility", "difficulty": "Normal" } ("condition": "Poisoned" en option).
            - Récompenses : { "type": "award_xp", "amount": 50 } (50 × le niveau de la tâche, partagés), { "type": "give_money", "amount": 5, "currency": "silver" }, { "type": "give_item", "item": "healing-pill", "quantity": 2 }.
            - État du héros ("state", "stateRules") : outlaw, le héros est Hors-la-loi (un crime de sang l'y met, le pardon d'un noble ou du temple l'en sort).
            - Terrains : labyrinth (chaque étage d'un labyrinthe), road, fields, forest, hills, town, indoors. Tous les personnages sont adultes. Personne dans le monde ne connaît les niveaux ni les conditions exactes des classes.
            - Pouvoir d'une carte dans un objet : « <objet>+<espèce> » (« thread-bracelet+green-caterpillar » : amulette de sacrifice) ; carte seule : « card-<espèce> ».
            - Objets :
            """,
            """
            .
            - Consequence on failure: { "type": "hazard", "damage": "1d6", "resist": "Agility", "difficulty": "Normal" } ("condition": "Poisoned" optional).
            - Rewards: { "type": "award_xp", "amount": 50 } (50 × the level of the task, shared), { "type": "give_money", "amount": 5, "currency": "silver" }, { "type": "give_item", "item": "healing-pill", "quantity": 2 }.
            - State of the hero ("state", "stateRules"): outlaw, the hero is an Outlaw (a crime of blood makes them one, the pardon of a noble or of the temple undoes it).
            - Terrains: labyrinth (each floor of a labyrinth), road, fields, forest, hills, town, indoors. Every character is an adult. Nobody in the world knows levels or the exact conditions of jobs.
            - Power of a card in an item: "<item>+<species>" ("thread-bracelet+green-caterpillar": sacrifice charm); a card alone: "card-<species>".
            - Items:
            """).TrimEnd() + " " + string.Join(", ", Catalog.Instance.Items.Select(i => i.Id)) + ".");
}
