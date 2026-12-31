using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Images;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;
using Rpg.Game.Storage;

namespace Rpg.Systems.Srd521.Game;

/// <summary>SRD 5.2.1 side of the game master loop: rules guidance, GM actions and the player character.</summary>
public sealed class Srd521GameRules : IGameRules
{
    private static readonly Lazy<ShippedPictures> ShippedPictures = new(() => Rpg.Game.Images.ShippedPictures.Load(typeof(Srd521GameRules).Assembly, "Rpg.Systems.Srd521.Pictures.json"));

    public ShippedPictures Pictures => ShippedPictures.Value;

    /// <summary>The picture of a creature, for the views of a fight.</summary>
    internal static string? PictureOf(string? creature) => ShippedPictures.Value.Creature(creature);

    public Srd521GameRules(RulesCatalog catalog)
    {
        Catalog = catalog;
        GmGuidelines = Guidelines(GmContext.None);
        var content = new EmbeddedContent(typeof(Srd521GameRules).Assembly, "Rpg.Systems.Srd521");
        _adventures = new(() => content.Adventures(this, AuthoringExample));
        _worlds = new(() => content.Worlds(this));
        _campaigns = new(() => content.Campaigns(this));
        _quests = new(() => new Srd521Quests(Catalog, content.QuestFrames()));
    }

    public IReadOnlyList<string> OwnOptions { get; } = [Rpg.Game.GameOptions.TacticalCombatId];

    private readonly Lazy<IReadOnlyList<Adventure>> _adventures;
    private readonly Lazy<IReadOnlyList<WorldDefinition>> _worlds;
    private readonly Lazy<IReadOnlyList<CampaignDefinition>> _campaigns;

    /// <summary>Adventures embedded in this assembly (Content/Adventures/*.json), loaded and validated once.</summary>
    public IReadOnlyList<Adventure> Adventures => _adventures.Value;

    /// <summary>Worlds embedded in this assembly (Content/Worlds/*.json), loaded and validated once.</summary>
    public IReadOnlyList<WorldDefinition> Worlds => _worlds.Value;

    /// <summary>Campaigns embedded in this assembly (Content/Campaigns/*.json), loaded and validated once.</summary>
    public IReadOnlyList<CampaignDefinition> Campaigns => _campaigns.Value;

    private readonly Lazy<Srd521Quests> _quests;

    /// <summary>Generic quests embedded in this assembly (Content/Quests/*.json).</summary>
    public Rpg.Game.Quests.IQuestRules Quests => _quests.Value;

    public LocalizedText AuthoringGuide => Srd521Authoring.Guide(Catalog);

    public LocalizedText CampaignGuide => Srd521Authoring.CampaignGuide(Catalog);

    public LocalizedText? Attribution => Srd521System.Instance.Attribution;

    private Srd521Glossary? _glossary;
    private Srd521Glossary GlossaryContent => _glossary ??= new(Catalog);

    public IReadOnlyList<GlossaryCategory> Glossary => GlossaryContent.Categories();

    public GlossaryArticle? GlossaryArticle(string category, string id) => GlossaryContent.Article(category, id);

    private CompendiumIndex? _compendium;

    public IReadOnlyList<CompendiumLink> CompendiumLinks(LocalizedText text) => (_compendium ??= Srd521Compendium.Index(Catalog)).LinksIn(text);

    public LocalizedText? ValidateRoll(GmAction roll) => Srd521PlayerCharacter.ValidatePlannedRoll(roll);

    public LocalizedText? ValidateReward(GmAction grant) => Srd521PlayerCharacter.ValidatePlannedReward(grant);

    /// <summary>
    /// What a failed planned check inflicts: a hazard (its saving throw, if any, is rolled at once); a recruit's price
    /// (take_money): the sum, "10 po" / "10 GP".
    /// </summary>
    public LocalizedText? DescribeAction(GmAction action) => action.Type switch
    {
        Hazard => Srd521PlayerCharacter.DescribeHazard(action),
        TakeMoney when Srd521PlayerCharacter.ParseMoney(action) is { } price => LocalizedText.Create(price.Format),
        _ => null,
    };

    /// <summary>Trade at the catalog's prices (<see cref="Srd521Trade"/>).</summary>
    public ITradeRules Trade => _trade ??= new Srd521Trade(Catalog);

    private Srd521Trade? _trade;

    /// <summary>A recruit's price is money the hero pays: take_money with an amount and a currency.</summary>
    public LocalizedText? ValidateHire(GmAction price) => price.Type != TakeMoney
        ? new($"Le prix d'une recrue est take_money, pas {price.Type}.", $"A recruit's price is take_money, not {price.Type}.")
        : Srd521PlayerCharacter.ParseMoney(price) is null
            ? new($"Prix invalide : {price.GetInt("amount")} {price.GetString("currency")} (montant et monnaie : po, pa, pc…).",
                $"Invalid price: {price.GetInt("amount")} {price.GetString("currency")} (amount and currency: gp, sp, cp…).")
            : null;

    public LocalizedText? ValidateConsequence(GmAction consequence) => consequence.Type == Hazard
        ? Srd521PlayerCharacter.ValidateHazardParameters(consequence)
        : new($"Une conséquence d'échec est un hazard, pas {consequence.Type}.", $"A consequence on failure is a hazard, not {consequence.Type}.");

    public IReadOnlyList<LocalizedText> ValidateGeneratedScene(AdventureScene scene, IReadOnlyList<int> levels) => GeneratedScenes.Validate(Catalog, scene, levels);

    public LocalizedText GeneratedSceneGuide(IReadOnlyList<int> levels) => GeneratedScenes.Guide(levels);

    public LocalizedText? ValidateFoe(AdventureFoe foe)
    {
        if (!Catalog.Monsters.TryGetValue(foe.Creature, out var known) || known.Summoned)
            return new($"Monstre inconnu : « {foe.Creature} ».", $"Unknown monster: \"{foe.Creature}\".");
        return foe.Distance is not null && !CombatRanges.TryParse(foe.Distance, out _)
            ? new($"Distance invalide : « {foe.Distance} ».", $"Invalid distance: \"{foe.Distance}\".")
            : null;
    }

    /// <summary>
    /// A start_combat action, with the engine-only parameter "planned" (not offered to the GM: a fight written by the author
    /// is never refused for its difficulty); a foe that is an NPC also gets the engine-only parameter "name".
    /// </summary>
    public GmAction? FoeAction(AdventureFoe foe, Language language, string? name = null, Surprised? surprise = null)
    {
        var range = foe.Distance is not null && CombatRanges.TryParse(foe.Distance, out var parsed) ? parsed : CombatRange.Near;
        var monster = Catalog.Monsters[foe.Creature].Name[language];
        var distance = Distances.First(d => d.Range == range).Label[language];
        var who = surprise switch { Surprised.Foes => FightSurprise.Enemies, Surprised.Character => FightSurprise.Player, _ => FightSurprise.None };
        var surprised = Surprises.First(s => s.Surprise == who).Label[language];
        return name is null
            ? GmAction.Create(StartCombat, new { monster, count = foe.Count, distance, surprise = surprised, planned = PlannedFight })
            : GmAction.Create(StartCombat, new { monster, count = 1, distance, surprise = surprised, name, planned = PlannedFight });
    }

    /// <summary>The presets of <see cref="Combat.CompanionTactics"/>; custom tactics are a JSON list of rules.</summary>
    public IReadOnlyList<CompanionTacticsOption> CompanionTactics { get; } =
        [.. Combat.CompanionTactics.Presets.Select(p => new CompanionTacticsOption(p.Id, p.Name, p.Description))];

    public LocalizedText? ValidateTactics(string tactics)
    {
        try
        {
            Combat.CompanionTactics.Parse(tactics);
            return null;
        }
        catch (LocalizedException ex)
        {
            return ex.Text;
        }
    }

    /// <summary>
    /// A start_combat of the GM against <paramref name="creature"/> without a name: one foe of the group is the NPC
    /// <paramref name="name"/> (engine-only "name" parameter), the others stay a group of their own.
    /// </summary>
    public IReadOnlyList<GmAction>? NameFoe(GmAction action, string creature, string name) =>
        action.Type == StartCombat && action.GetText("monster") is { } monster && Encounters.FindMonster(Catalog, monster)?.Id == creature ? FoeGroups.NameOne(action, name) : null;

    /// <summary>Value of the engine-only "planned" parameter of start_combat.</summary>
    internal const string PlannedFight = "adventure";

    /// <summary>"2 × Loup (100 PX) : start_combat monster « Loup », count 2, distance « proche »".</summary>
    public IReadOnlyList<string> Creatures => _creatures ??= [.. Catalog.Monsters.Values.Where(m => !m.Summoned)
        .OrderBy(m => m.Experience).ThenBy(m => m.Name.English, StringComparer.Ordinal).Select(m => m.Id)];

    private IReadOnlyList<string>? _creatures;

    public LocalizedText DescribeCreature(string creature) =>
        Catalog.Monsters.TryGetValue(creature, out var monster)
            ? LocalizedText.Create(l => l.Pick($"{monster.Name[l]} (FP {monster.ChallengeRating}, {monster.Experience} PX)", $"{monster.Name[l]} (CR {monster.ChallengeRating}, {monster.Experience} XP)"))
            : LocalizedText.Invariant(creature);

    public LocalizedText DescribeFoe(AdventureFoe foe)
    {
        var monster = Catalog.Monsters[foe.Creature];
        var range = foe.Distance is not null && CombatRanges.TryParse(foe.Distance, out var parsed) ? parsed : CombatRange.Near;
        var distance = Distances.First(d => d.Range == range).Label;
        var experience = monster.Experience * foe.Count;
        return LocalizedText.Create(l => l.Pick(
            $"{foe.Count} × {monster.Name[l]} ({experience} PX) : start_combat monster « {monster.Name[l]} », count {foe.Count}, distance « {distance[l]} », surprise « {Surprises[0].Label[l]} »",
            $"{foe.Count} × {monster.Name[l]} ({experience} XP): start_combat monster \"{monster.Name[l]}\", count {foe.Count}, distance \"{distance[l]}\", surprise \"{Surprises[0].Label[l]}\""));
    }

    /// <summary>The adventure given to content authors as the example.</summary>
    public const string AuthoringExample = "willowford-shrine";

    public const string RequestCheck = GmActionNames.RequestCheck;
    public const string RequestSave = "request_save";
    public const string GiveItem = GmActionNames.GiveItem;
    public const string TakeItem = GmActionNames.TakeItem;
    public const string GiveMoney = GmActionNames.GiveMoney;
    public const string TakeMoney = GmActionNames.TakeMoney;
    public const string AwardXp = GmActionNames.AwardXp;
    public const string StartCombat = GmActionNames.StartCombat;
    public const string Rest = GmActionNames.Rest;
    public const string CastSpell = "cast_spell";
    public const string LightSource = "light_source";
    public const string UseAbility = "use_ability";
    public const string UseItem = "use_item";
    public const string Hazard = "hazard";
    public const string EndCondition = "end_condition";
    public const string Heal = "heal";
    public const string Resurrect = "resurrect";
    public const string HeroicInspiration = "heroic_inspiration";
    public const string Craft = "craft";

    private static readonly Lazy<Srd521GameRules> LazyInstance = new(() => new(Srd521System.Instance.Catalog));

    public static Srd521GameRules Instance => LazyInstance.Value;

    public RulesCatalog Catalog { get; }

    public string SystemId => Srd521System.SystemId;

    public LocalizedText Name { get; } = new("SRD 5.2.1 (cinquième édition, version 2024)", "SRD 5.2.1 (fifth edition, 2024 version)");

    /// <summary>Experience Points needed for levels 1 to 20 (Character Advancement table).</summary>
    public static IReadOnlyList<int> ExperienceThresholds => Advancement.ExperienceThresholds;

    public LocalizedText GmGuidelines { get; }

    public LocalizedText GmReminder { get; } = new(
        "Combat : dès qu'un affrontement commence (le joueur attaque, ou une créature hostile attaque), utilise start_combat ; jamais request_check ni request_save pour une attaque.",
        "Combat: as soon as a fight starts (the player attacks, or a hostile creature attacks), use start_combat; never request_check or request_save for an attack.");

    /// <summary>
    /// The SRD's travel paces ("Travel Pace", "Extended Travel"): Normal (the durations written on the links), Fast (a quarter
    /// faster: 4 miles an hour instead of 3), Slow (2 miles an hour) and a forced march (Normal pace, 12 hours a day: past 8
    /// hours, a Constitution save each hour or 1 Exhaustion level, <see cref="Srd521PlayerCharacter.TravelFatigue"/>).
    /// </summary>
    public IReadOnlyList<TravelPace> TravelPaces { get; } =
    [
        new("normal", new("allure normale", "normal pace"), 1, 8,
            new("En route : Désavantage aux tests de Dextérité (Discrétion).", "On the way: Disadvantage on Dexterity (Stealth) checks.")),
        new("fast", new("allure rapide", "fast pace"), 0.75, 8,
            new("En route : Désavantage aux tests de Sagesse (Perception ou Survie) et de Dextérité (Discrétion).", "On the way: Disadvantage on Wisdom (Perception or Survival) and Dexterity (Stealth) checks.")),
        new("slow", new("allure lente", "slow pace"), 1.5, 8,
            new("En route : Avantage aux tests de Sagesse (Perception ou Survie), Discrétion possible.", "On the way: Advantage on Wisdom (Perception or Survival) checks, Stealth possible.")),
        new("forced", new("marche forcée", "forced march"), 1, ForcedMarchHours,
            new($"Allure normale, {ForcedMarchHours} heures par jour : au-delà de 8 heures, un jet de sauvegarde de Constitution par heure (DD 10 + 1 par heure au-delà de 8) sous peine d'un niveau d'Épuisement.",
                $"Normal pace, {ForcedMarchHours} hours a day: past 8 hours, a Constitution saving throw each hour (DC 10 + 1 per hour past 8) or 1 Exhaustion level.")),
    ];

    public IReadOnlyList<Terrain> Terrains => TravelEncounters.Terrains;

    public Rpg.Game.World.LightLevel AmbientLight(long time) => TravelEncounters.AmbientLight(time);

    /// <summary>Hours on the road per day of a forced march.</summary>
    public const int ForcedMarchHours = 12;

    /// <summary>
    /// Required "rest" field: players announce rests in passing ("I sit down for an hour, then…") and small models forget
    /// the rest action; a field imposed by the schema makes them decide every time.
    /// </summary>
    public IReadOnlyList<GmDecision> Decisions(Language language) =>
    [
        new("rest", language.Pick(
                "Champ « rest » (après les actions) : le repos que le personnage prend au calme dans ta narration, même annoncé en passant dans une longue phrase : une pause d'au moins une heure (souffler, panser ses blessures, manger) ou une nuit de sommeil (il dort jusqu'au matin) ; sinon « aucun ». Jamais un test pour un repos.",
                "\"rest\" field (after the actions): the rest the character takes in peace in your narration, even mentioned in passing in a long sentence: a break of at least an hour (catching their breath, tending wounds, eating) or a night's sleep (they sleep until morning); otherwise \"none\". Never a check for a rest."),
            [
                new(language.Pick("aucun", "none"), null),
                // Phrased after what the character does: with bare "short" / "long", the model answered "short" for a night's sleep.
                new(language.Pick("pause d'une heure (repos court)", "one-hour break (short rest)"), GmAction.Create(Rest, new { kind = RestLabel(RestKind.Short, language) })),
                new(language.Pick("nuit de sommeil (repos long)", "night's sleep (long rest)"), GmAction.Create(Rest, new { kind = RestLabel(RestKind.Long, language) })),
            ]),
    ];

    private static readonly LocalizedText BaseGuidelines = new(
        """
        Règles (SRD 5.2.1) :
        - Test de caractéristique : d20 + modificateur contre un Degré de difficulté (DD). Degrés de difficulté courants : Très facile 5, Facile 10, Modérée 15, Difficile 20, Très difficile 25, Presque impossible 30.
        - Choisis la compétence qui correspond le mieux à l'action : mentir ou bluffer → Tromperie ; convaincre sincèrement → Persuasion ; menacer → Intimidation ; deviner une intention → Intuition ; fouiller, déduire → Investigation ; repérer → Perception ; se cacher → Discrétion. Une caractéristique seule seulement si aucune compétence ne convient.
        - Outils : quand l'action demande un outil, le test porte sur l'outil (« test » = son nom) avec sa caractéristique : crocheter une serrure ou désamorcer un piège → Outils de voleur (DD 15) ; identifier une plante → Matériel d'herboriste (DD 10) ; se maquiller ou se grimer → Accessoires de déguisement (DD 10) ; imiter une écriture → Matériel de contrefaçon (DD 15), un sceau de cire (DD 20) ; tracer un cap → Instruments de navigateur (DD 10) ; repérer un objet empoisonné → Matériel d'empoisonneur (DD 10) ; jouer un air → l'instrument (DD 10). Le personnage doit avoir l'outil sur lui (sinon le moteur refuse : propose une autre approche).
        - Soutien : un compagnon qui aide le personnage dans un test (ou l'inverse) lui donne l'Avantage (mode « avantage »).
        - Inspiration héroïque (heroic_inspiration) : accorde-la quand le joueur fait quelque chose de particulièrement héroïque, fidèle à son personnage ou amusant ; le moteur la dépense pour relancer son prochain test ou jet de sauvegarde raté.
        - Jet de sauvegarde (request_save) : pour résister à un piège, un poison, un sort ou un autre danger.
        - Avantage quand les circonstances aident nettement le personnage, Désavantage quand elles le gênent ; sinon « normal ».
        - L'attitude d'un PNJ est Amicale, Indifférente ou Hostile ; un test de Charisme (Persuasion, Intimidation, Tromperie…) peut la faire évoluer.
        - Points d'expérience (PX) : attribue-les (award_xp) quand un défi est surmonté ; 300 PX font passer du niveau 1 au niveau 2. Pendant une aventure écrite qui prévoit ses récompenses, les PX viennent seulement de ces récompenses (champ « rewards ») et des combats.
        - Objets : utilise de préférence les noms d'équipement du SRD ; un objet propre à l'histoire (clé, lettre…) est accepté sous n'importe quel nom. Un objet découvert reste où il est jusqu'à ce que le joueur dise que son personnage le prend : un objet de la liste « Objets ici » se prend avec pick_up_item ; give_item pour le reste (un objet qu'on lui remet, une récompense). Un objet posé, replacé ou laissé dans le lieu : leave_item (le moteur le garde dans « Objets ici »). take_item seulement quand l'objet quitte vraiment le personnage ailleurs que dans le lieu (donné et accepté, perdu, consommé) : le montrer, le tendre ou le proposer ne suffit pas.
        - Équipement : seuls les objets équipés (armes en main, armure et bouclier portés, objets portés comme un anneau magique) font effet ; ceux du sac non. Le joueur équipe et range lui-même ses objets (fiche) : ne le fais pas à sa place (sauf les sources de lumière, avec light_source), et un objet magique non équipé ne fait rien.
        - Lumière : chaque lieu a la sienne (paramètre light de change_location et update_location : Ténèbres dans une grotte, une crypte, dehors la nuit même au clair de lune ; Lumière faible au crépuscule, à l'aube, sous la pleine lune). La fiche du personnage dit ce qu'il voit : sans lumière ni Vision dans le noir, dans les Ténèbres il ne voit rien — décris ce qu'il entend, sent et touche, jamais ce qu'il verrait, et pas de test qui demande la vue. En Lumière faible, Désavantage aux tests de Sagesse (Perception) basés sur la vue (le moteur l'applique). Quand le joueur allume, pose ou éteint une torche, une lampe ou une lanterne, utilise light_source : elle occupe une main.
        - Consommables (use_item) : quand le personnage boit une potion de guérison ou un antidote, enduit son arme de poison ou stabilise un blessé avec une trousse de soins hors combat, utilise use_item : le moteur lance les dés, applique l'effet et retire l'objet (pas de take_item en plus, ne donne pas toi-même de PV). Acide, feu grégeois, eau bénite ou huile lancés sur une créature : c'est une attaque, start_combat (le joueur les lance avec les commandes de combat). En combat, le joueur utilise lui-même ses objets.
        - Dangers (hazard) : piège déclenché, chute, poison, éboulement, froid ou chaleur extrêmes hors combat. Le moteur lance le jet de sauvegarde et les dégâts, et applique l'état : ne retire jamais toi-même de PV et ne demande pas de request_save en plus. Chute : 1d6 contondants par tranche de 3 m (20d6 au plus), sans jet de sauvegarde. Froid extrême (par heure) : JS de Constitution DD 10, Épuisement. Pièges du SRD (niveaux 1 à 4) : éboulement 2d10 contondants (JS Dex DD 13, moitié) ; fosse cachée 1d6 contondants ; fosse à pieux 1d6 contondants puis 2d8 perforants (deux actions) ; fléchettes empoisonnées 1d6 poison par fléchette (JS Dex DD 13, aucun effet) ; aiguille empoisonnée 1d10 poison et Empoisonné (JS Con DD 11, moitié ; repos court) ; filet Entravé (JS Dex DD 10). Repérer un piège avant : request_check (Sagesse (Perception) ou Intelligence (Investigation)). Un état prend fin plus tôt : end_condition. Poisons du SRD (JS de Constitution) : venin de serpent 3d6 poison (DD 11, moitié) ; sang d'assassin 1d12 poison et Empoisonné 24 heures (DD 10, moitié ; repos long) ; malice Empoisonné et Aveuglé 1 heure (DD 15 ; repos court) ; torpeur Empoisonné 4d6 heures (DD 15 ; repos long). Maladie ou malédiction : until « guérison », end_condition quand on la soigne. Chaleur extrême (par heure, sans eau) : JS de Constitution DD 5 + 1 par heure suivante, damage_type feu, Épuisement (Désavantage en armure intermédiaire ou lourde, appliqué par le moteur). Asphyxie (pas sous l'eau pour qui respire sous l'eau : voir la fiche) : le personnage retient son souffle 1 + modificateur de Constitution minutes, puis 1 niveau d'« Épuisement (asphyxie) » par round ; quand il respire à nouveau, end_condition « Épuisement (asphyxie) ». Un danger qui touche tout le groupe : targets « tout le groupe ». Soins par un PNJ (prêtre du temple, guérisseur) : heal.
        - Monnaie : po (pièce d'or), pa (pièce d'argent), pc (pièce de cuivre).
        - Sorts (cast_spell) : quand le personnage lance un sort hors combat (sort mineur, soins, rituel, Assistance avant un test…). Le moteur vérifie qu'il le connaît, dépense l'emplacement et applique l'effet ; décris ensuite l'effet. En combat, ne l'utilise pas : le joueur lance ses sorts avec les commandes de combat. Un sort offensif contre une créature commence un combat (start_combat).
        - Repos (rest) : quand le personnage se repose au calme, « court » pour au moins 1 heure (dés de vie, certaines aptitudes), « long » pour une nuit de 8 heures (tous les PV, dés de vie, aptitudes, −1 Épuisement ; au plus un par 24 heures). Le moteur applique la récupération : ne donne pas toi-même de PV. Quand le joueur annonce un repos, même sans le mot « repos » (dormir, se poser une heure, panser ses blessures, prier longuement), utilise rest sans raccourcir la durée annoncée. Un danger, des dégâts ou un combat interrompent le repos (pas d'action rest alors).
        """,
        """
        Rules (SRD 5.2.1):
        - Ability check: d20 + modifier against a Difficulty Class (DC). Typical Difficulty Classes: Very easy 5, Easy 10, Medium 15, Hard 20, Very hard 25, Nearly impossible 30.
        - Pick the skill that best fits the action: lying or bluffing → Deception; sincerely convincing → Persuasion; threatening → Intimidation; reading intentions → Insight; searching, deducing → Investigation; noticing → Perception; hiding → Stealth. An ability alone only when no skill fits.
        - Tools: when the action needs a tool, the check is made with the tool ("test" = its name) and its ability: picking a lock or disarming a trap → Thieves’ Tools (DC 15); identifying a plant → Herbalism Kit (DC 10); applying makeup or a disguise → Disguise Kit (DC 10); mimicking handwriting → Forgery Kit (DC 15), a wax seal (DC 20); plotting a course → Navigator’s Tools (DC 10); detecting a poisoned object → Poisoner’s Kit (DC 10); playing a tune → the instrument (DC 10). The character must carry the tool (otherwise the engine refuses: suggest another approach).
        - Help: a companion helping the character with a check (or the other way round) gives them Advantage ("advantage" mode).
        - Heroic Inspiration (heroic_inspiration): grant it when the player does something particularly heroic, in character or entertaining; the engine spends it to reroll their next failed check or saving throw.
        - Saving throw (request_save): to resist a trap, poison, spell or other danger.
        - Advantage when circumstances clearly help the character, Disadvantage when they hinder; otherwise "normal".
        - An NPC's attitude is Friendly, Indifferent or Hostile; a Charisma check (Persuasion, Intimidation, Deception…) can change it.
        - Experience Points (XP): award them (award_xp) when a challenge is overcome; 300 XP take a character from level 1 to level 2. During a written adventure that plans its rewards, XP only come from those rewards ("rewards" field) and fights.
        - Items: prefer SRD equipment names; a story item (key, letter…) is accepted under any name. A discovered item stays where it is until the player says their character takes it: an item of the "Items here" list is taken with pick_up_item; give_item for the rest (an item handed over, a reward). An item put down, put back or left at the place: leave_item (the engine keeps it in "Items here"). take_item only when the item really leaves the character other than at the place (given and accepted, lost, used up): showing, holding out or offering it is not enough.
        - Equipment: only equipped items work (weapons in hand, armor and shield worn, worn items such as a magic ring); those in the pack do not. The player equips and puts away their items themselves (sheet): do not do it for them (except light sources, with light_source), and an unequipped magic item does nothing.
        - Light: every place has its own (light parameter of change_location and update_location: Darkness in a cave, a crypt, outdoors at night even under the moon; Dim Light at twilight, dawn, under a full moon). The character sheet says what the character sees: without light or Darkvision, in Darkness they see nothing — describe what they hear, smell and touch, never what they would see, and no check that needs sight. In Dim Light, Disadvantage on Wisdom (Perception) checks relying on sight (the engine applies it). When the player lights, sets down or puts out a torch, lamp or lantern, use light_source: it takes a hand.
        - Consumables (use_item): when the character drinks a Potion of Healing or Antitoxin, coats their weapon with poison or stabilizes a wounded creature with a Healer's Kit outside a fight, use use_item: the engine rolls, applies the effect and removes the item (no take_item on top, never grant HP yourself). Acid, Alchemist's Fire, Holy Water or Oil thrown at a creature: that is an attack, start_combat (the player throws them with the combat commands). During a fight, the player uses their items themselves.
        - Hazards (hazard): a trap set off, a fall, poison, a cave-in, extreme cold or heat outside a fight. The engine rolls the saving throw and the damage, and applies the condition: never remove HP yourself and do not add a request_save. Fall: 1d6 Bludgeoning per 10 feet (20d6 at most), no saving throw. Extreme cold (per hour): DC 10 Constitution save, Exhaustion. SRD traps (levels 1–4): collapsing roof 2d10 Bludgeoning (DC 13 Dex save, half); hidden pit 1d6 Bludgeoning; spiked pit 1d6 Bludgeoning then 2d8 Piercing (two actions); poisoned darts 1d6 Poison per dart (DC 13 Dex save, no effect); poisoned needle 1d10 Poison and Poisoned (DC 11 Con save, half; short rest); falling net Restrained (DC 10 Dex save). Spotting a trap beforehand: request_check (Wisdom (Perception) or Intelligence (Investigation)). A condition ends sooner: end_condition. SRD poisons (Constitution save): Serpent Venom 3d6 Poison (DC 11, half); Assassin's Blood 1d12 Poison and Poisoned 24 hours (DC 10, half; long rest); Malice Poisoned and Blinded 1 hour (DC 15; short rest); Torpor Poisoned 4d6 hours (DC 15; long rest). A disease or a curse: until "cure", end_condition when it is treated. Extreme heat (per hour, without water): DC 5 Constitution save + 1 per extra hour, damage_type Fire, Exhaustion (Disadvantage in Medium or Heavy armor, applied by the engine). Suffocation (not underwater for one who breathes underwater: see the sheet): the character holds their breath for 1 + Constitution modifier minutes, then 1 level of "Exhaustion (suffocation)" per round; when they can breathe again, end_condition "Exhaustion (suffocation)". A danger hitting the whole party: targets "the whole party". An NPC's healing (temple priest, healer): heal.
        - Coins: GP (gold piece), SP (silver piece), CP (copper piece).
        - Spells (cast_spell): when the character casts a spell outside a fight (cantrip, healing, ritual, Guidance before a check…). The engine checks the character knows it, spends the slot and applies the effect; then describe the effect. Never during a fight: the player casts with the combat commands. An offensive spell against a creature starts a fight (start_combat).
        - Rests (rest): when the character rests in peace, "short" for at least 1 hour (Hit Point Dice, some features), "long" for an 8-hour night (all HP, Hit Point Dice, features, −1 Exhaustion; at most one per 24 hours). The engine applies the recovery: never grant HP yourself. When the player announces a rest, even without the word "rest" (sleeping, sitting down for an hour, tending wounds, praying at length), use rest without shortening the announced duration. Danger, damage or a fight interrupts the rest (no rest action then).
        """);

    public LocalizedText Guidelines(GmContext context)
    {
        var offered = OfferedMonsters(context);
        return LocalizedText.Create(l => BaseGuidelines[l].TrimEnd() + "\n" + CombatGuidelines(l, offered).TrimEnd());
    }

    /// <summary>
    /// The creatures the GM is offered for start_combat (docs/ARCHITECTURE.md, T11): those a party of these levels may face —
    /// XP within its High budget, a stronger one being refused anyway — and those the content in play names; every creature
    /// when the party is unknown.
    /// </summary>
    internal IReadOnlyList<MonsterDefinition> OfferedMonsters(GmContext context)
    {
        var monsters = Catalog.Monsters.Values.Where(m => !m.Summoned);
        if (context.Levels.Count > 0)
        {
            int budget = context.Levels.Sum(level => ChallengeRatings.BudgetPerCharacter[Math.Clamp(level, 1, 20) - 1].High);
            monsters = monsters.Where(m => m.Experience <= budget || context.Creatures.Contains(m.Id));
        }
        return [.. monsters];
    }

    private static readonly StringComparer FrenchOrder = StringComparer.Create(new System.Globalization.CultureInfo("fr-FR"), false);

    private string CombatGuidelines(Language l, IReadOnlyList<MonsterDefinition> offered)
    {
        // By Challenge Rating: "CR 1/4 (50 XP): Skeleton, Wolf…".
        var monsters = string.Join(" ; ", offered.GroupBy(m => m.ChallengeRating).OrderBy(g => ChallengeRatings.Value(g.Key))
            .Select(g => l.Pick($"FP {g.Key} ({g.First().Experience} PX) : ", $"CR {g.Key} ({g.First().Experience} XP): ")
                + string.Join(", ", g.Select(m => m.Name[l]).Order(l == Language.French ? FrenchOrder : StringComparer.Ordinal))));
        return l.Pick(
            $"""
            - Combat : quand un affrontement éclate, utilise start_combat (une action par type d'adversaire) et arrête là ta narration. Le moteur joue tout le combat (initiative, attaques, dégâts, mort) : n'en décris pas l'issue, tu recevras un compte rendu à raconter.
            - Adversaires disponibles : {monsters}. Si la créature exacte n'existe pas, prends la plus proche.
            - Équilibre pour un personnage seul : budget de 50 (facile) à 100 PX (difficile) de monstres au niveau 1, 100 à 200 au niveau 2, 150 à 400 au niveau 3. Le combat n'est pas la seule issue : la fuite, la ruse ou la négociation restent possibles avant.
            - Abri (paramètre cover) : « abri partiel » quand le lieu offre de quoi s'abriter à moitié (caisses, murets, arbres), « abri supérieur » pour des meurtrières, des créneaux ou d'épais rochers, « abri total » quand on peut se mettre entièrement hors de vue (un mur percé d'une porte, des ruines où l'on se dérobe : il faut alors venir au contact pour frapper) ; sinon « aucun abri ». Il protège des attaques à distance qui ne viennent pas du contact, et permet de se cacher.
            - Le compte rendu peut dire qu'un adversaire a été assommé ou s'est rendu : il est vivant (prisonnier, à interroger) ; raconte-le ainsi. Un adversaire assommé ne parle qu'une fois réveillé : au bout d'une heure, ou plus tôt grâce aux premiers secours (request_check Médecine DD 10) ou à des soins.
            """,
            $"""
            - Combat: when a fight breaks out, use start_combat (one action per kind of enemy) and stop your narration there. The engine plays the whole fight (initiative, attacks, damage, death): do not describe its outcome, you will receive a report to narrate.
            - Available enemies: {monsters}. If the exact creature does not exist, pick the closest one.
            - Balance for a lone character: a budget of 50 (easy) to 100 XP (hard) of monsters at level 1, 100 to 200 at level 2, 150 to 400 at level 3. Fighting is not the only way: fleeing, cunning or negotiation remain possible beforehand.
            - Cover (cover parameter): "half cover" when the place offers something to hide half behind (crates, low walls, trees), "three-quarters cover" for arrow slits, battlements or thick rocks, "total cover" when one can get entirely out of sight (a wall with a door, ruins to dodge around: one must then come into melee to strike); otherwise "no cover". It protects from ranged attacks that don't come from melee, and lets one hide.
            - The report may say an enemy was knocked out or surrendered: it is alive (a prisoner, to be questioned); narrate it so. A knocked-out enemy only speaks once awake: after an hour, or sooner with first aid (request_check Medicine DC 10) or healing.
            """);
    }

    internal static IReadOnlyList<(CombatRange Range, LocalizedText Label)> Distances { get; } =
    [
        (CombatRange.Melee, new("au contact", "melee")),
        (CombatRange.Near, new("proche", "near")),
        (CombatRange.Far, new("loin", "far")),
    ];

    /// <summary>Values of start_combat's "cover": the cover the place offers to creatures out of melee.</summary>
    internal static IReadOnlyList<(FightCover Cover, LocalizedText Label)> Covers { get; } =
    [
        (FightCover.None, new("aucun abri", "no cover")),
        (FightCover.Half, new("abri partiel", "half cover")),
        (FightCover.ThreeQuarters, new("abri supérieur", "three-quarters cover")),
        (FightCover.Total, new("abri total", "total cover")),
    ];

    /// <summary>Values of start_combat's "underwater": whether the fight takes place underwater (Underwater Combat).</summary>
    internal static IReadOnlyList<(bool Underwater, LocalizedText Label)> Waters { get; } =
    [
        (false, new("hors de l’eau", "out of the water")),
        (true, new("sous l’eau", "underwater")),
    ];

    /// <summary>Values of start_combat's "lair": whether the fight happens in a legendary monster's lair (more Legendary Action and Legendary Resistance uses, more victory XP).</summary>
    internal static IReadOnlyList<(bool Lair, LocalizedText Label)> Lairs { get; } =
    [
        (false, new("hors de son antre", "outside its lair")),
        (true, new("dans son antre", "in its lair")),
    ];

    /// <summary>Values of start_combat's "surprise": who is caught unawares (Disadvantage on Initiative).</summary>
    internal static IReadOnlyList<(FightSurprise Surprise, LocalizedText Label)> Surprises { get; } =
    [
        (FightSurprise.None, new("aucune", "none")),
        (FightSurprise.Enemies, new("adversaires surpris", "enemies surprised")),
        (FightSurprise.Player, new("personnage surpris", "character surprised")),
    ];

    internal static IReadOnlyList<(RollMode Mode, LocalizedText Label)> Modes { get; } =
    [
        (RollMode.Normal, new("normal", "normal")),
        (RollMode.Advantage, new("avantage", "advantage")),
        (RollMode.Disadvantage, new("désavantage", "disadvantage")),
    ];

    internal static string RestLabel(RestKind kind, Language language) => RestKinds.First(k => k.Kind == kind).Label[language];

    internal static IReadOnlyList<(RestKind Kind, LocalizedText Label)> RestKinds { get; } =
    [
        (RestKind.Short, new("court", "short")),
        (RestKind.Long, new("long", "long")),
    ];

    /// <summary>
    /// Values of cast_spell's "mode": normal (lowest spell slot left), ritual, or a higher spell slot level ("niveau 2")
    /// to strengthen the spell.
    /// </summary>
    internal static IReadOnlyList<(bool Ritual, int? SlotLevel, LocalizedText Label)> CastModes { get; } =
    [
        (false, null, new("normal", "normal")),
        (true, null, new("rituel", "ritual")),
        .. Enumerable.Range(2, 8).Select(n => (false, (int?)n, new LocalizedText($"niveau {n}", $"level {n}"))),
    ];

    /// <summary>Metamagic options a Sorcerer may use outside fights (the others change only what a fight models).</summary>
    internal static readonly string[] FieldMetamagic = ["extended", "subtle", "distant"];

    /// <summary>The cast_spell metamagic value meaning none.</summary>
    internal static readonly LocalizedText NoMetamagic = new("aucune", "none");

    /// <summary>The cast_spell mode reading the spell from a Spell Scroll the character carries.</summary>
    internal static readonly LocalizedText ScrollMode = new("parchemin", "scroll");

    /// <summary>Highest spell slot level a character can have with the content (cast modes offered to the GM).</summary>
    private int MaxSlotLevel => Catalog.Classes.Values.SelectMany(c => c.Features).SelectMany(f => f.Feature.Grants)
        .OfType<SpellcastingGrant>().Select(g => g.Slots.Max(row => row.Count)).DefaultIfEmpty(1).Max();

    /// <summary>Values of light_source's "state".</summary>
    internal static IReadOnlyList<(LightSourceState State, LocalizedText Label)> LightStates { get; } =
    [
        (LightSourceState.InHand, new("allumée en main", "lit in hand")),
        (LightSourceState.OnGround, new("posée au sol", "set down on the ground")),
        (LightSourceState.Stowed, new("éteinte et rangée", "put out and stowed")),
    ];

    internal static LocalizedText SelfTarget { get; } = new("soi-même", "self");

    internal static LocalizedText NoCondition { get; } = new("aucun", "none");

    /// <summary>Conditions a hazard may inflict outside fights (Prone, Unconscious and Invisible only matter in a fight or come from it).</summary>
    internal static IReadOnlyList<Condition> HazardConditions { get; } =
        [.. Enum.GetValues<Condition>().Where(c => c is not (Condition.Prone or Condition.Unconscious or Condition.Invisible))];

    /// <summary>Values of hazard's "on_success": what a successful saving throw leaves of the damage.</summary>
    internal static IReadOnlyList<(bool Half, LocalizedText Label)> SaveOutcomes { get; } =
    [
        (true, new("moitié des dégâts", "half damage")),
        (false, new("aucun effet", "no effect")),
    ];

    /// <summary>Values of hazard's "until": what ends the condition at the latest.</summary>
    internal static IReadOnlyList<(EffectEnd End, LocalizedText Label)> ConditionEnds { get; } =
    [
        (EffectEnd.Short, new("repos court", "short rest")),
        (EffectEnd.Long, new("repos long", "long rest")),
        (EffectEnd.Cure, new("guérison", "cure")),
    ];

    /// <summary>Values of hazard's "targets": the member hit ("by"), or the whole party.</summary>
    internal static IReadOnlyList<(bool WholeParty, LocalizedText Label)> HazardTargets { get; } =
    [
        (false, new("un personnage", "one character")),
        (true, new("tout le groupe", "the whole party")),
    ];

    /// <summary>Value of hazard's "condition" and end_condition's: Exhaustion from suffocating, all removed when breathing again.</summary>
    internal static LocalizedText SuffocationLabel { get; } = new("Épuisement (asphyxie)", "Exhaustion (suffocation)");

    /// <summary>Value of hazard's "condition" and end_condition's: Exhaustion from dehydration, removed only once the character drinks a full day's water.</summary>
    internal static LocalizedText DehydrationLabel { get; } = new("Épuisement (déshydratation)", "Exhaustion (dehydration)");

    /// <summary>end_condition on a curse (<see cref="Characters.Curses"/>): it is lifted.</summary>
    internal static LocalizedText CurseLabel { get; } = new("malédiction", "curse");

    /// <summary>Values of heal's "hit_points" meaning every Hit Point.</summary>
    internal static IReadOnlyList<LocalizedText> HealAll { get; } = [new("tous", "all")];

    /// <summary>
    /// Ability check without a skill, e.g. "Charisme (sans compétence)": the label steers the GM toward skills,
    /// which small models otherwise tend to skip.
    /// </summary>
    internal static LocalizedText AbilityAloneLabel(Ability ability) =>
        LocalizedText.Create(l => RulesText.Name(ability)[l] + l.Pick(" (sans compétence)", " (no skill)"));

    /// <summary>The tools of the catalog a check can be made with (« test » of request_check), by name.</summary>
    internal IReadOnlyList<ToolDefinition> Tools => [.. Catalog.Items.Values.OfType<ToolDefinition>().Where(t => t.Ability is not null).OrderBy(t => t.Id, StringComparer.Ordinal)];

    internal static IReadOnlyList<(string Unit, Func<long, Money> Create, LocalizedText Label)> Currencies { get; } =
    [
        ("gp", Money.Gp, new("po", "GP")),
        ("sp", Money.Sp, new("pa", "SP")),
        ("cp", Money.Cp, new("pc", "CP")),
    ];

    public IReadOnlyList<GmActionDefinition> Actions(Language l) => Actions(l, GmContext.None);

    public IReadOnlyList<GmActionDefinition> Actions(Language l, GmContext context)
    {
        var tests = Skills.All.Select(s => RulesText.Name(s)[l]).Concat(AbilityScores.All.Select(a => AbilityAloneLabel(a)[l]))
            .Concat(Tools.Select(t => t.Name[l]));
        var abilities = AbilityScores.All.Select(a => RulesText.Name(a)[l]);
        var conditions = Enum.GetValues<Condition>().Select(c => RulesText.Name(c)[l]).Prepend(NoCondition[l]);
        var modes = GmSchema.Enum(Modes.Select(m => m.Label[l]));
        var currencies = GmSchema.Enum(Currencies.Select(c => c.Label[l]));
        var reason = new GmActionParameter("reason", GmSchema.String(), new("l'action annoncée par le joueur que ce jet départage", "the action declared by the player that this roll decides"));

        return
        [
            new(RequestCheck, new("Demande un test de caractéristique au personnage (le moteur lance le dé). Jamais pour une attaque : utilise start_combat.",
                "Asks the character for an ability check (the engine rolls). Never for an attack: use start_combat."),
            [
                new("test", GmSchema.Enum(tests), new("compétence, caractéristique seule, ou outil utilisé (le personnage doit l'avoir)", "skill, ability alone, or tool used (the character must have it)")),
                new("dc", GmSchema.Integer(5, 30), new("Degré de difficulté", "Difficulty Class")),
                new("mode", modes, new("avantage, désavantage ou normal", "advantage, disadvantage or normal")),
                reason,
            ], CompanionsMayAct: true, GroupMayAct: true),
            new(RequestSave, new("Demande un jet de sauvegarde pour résister à un danger.", "Asks for a saving throw to resist a danger."),
            [
                new("ability", GmSchema.Enum(abilities), new("caractéristique", "ability")),
                new("dc", GmSchema.Integer(5, 30), new("Degré de difficulté", "Difficulty Class")),
                new("against", GmSchema.Enum(conditions), new("état infligé en cas d'échec", "condition inflicted on a failure")),
                new("mode", modes, new("avantage, désavantage ou normal", "advantage, disadvantage or normal")),
                reason,
            ], CompanionsMayAct: true),
            new(GiveItem, new("Le personnage obtient un objet : il le prend (le joueur l'a dit) ou on le lui remet.", "The character gets an item: they take it (the player said so) or it is handed to them."),
            [
                new("item", GmSchema.String(), new("nom de l'objet", "item name")),
                new("quantity", GmSchema.Integer(1, 100), new("quantité (munitions : nombre de flèches, carreaux… ; « Flèches (20) » ×1 = un carquois de 20)", "quantity (ammunition: number of arrows, bolts…; \"Arrows (20)\" ×1 = a quiver of 20)")),
            ], GrantsItem: true, CompanionsMayAct: true),
            new(TakeItem, new("Le personnage perd, donne ou consomme un objet qu'il possède (pas s'il le montre ou le tend seulement ; posé dans le lieu : leave_item ; potion bue, trousse utilisée : use_item).", "The character loses, gives away or uses up an item they own (not when they only show or hold it out; put down at the place: leave_item; a potion drunk, a kit used: use_item)."),
            [
                new("item", GmSchema.String(), new("nom de l'objet possédé", "name of the owned item")),
                new("quantity", GmSchema.Integer(1, 100), new("quantité", "quantity")),
            ], CompanionsMayAct: true),
            new(GiveMoney, new("Le personnage reçoit de l'argent.", "The character receives money."),
            [
                new("amount", GmSchema.Integer(1, 100000), new("montant", "amount")),
                new("currency", currencies, new("monnaie", "currency")),
            ], CompanionsMayAct: true),
            new(TakeMoney, new("Le personnage paie ou perd de l'argent.", "The character pays or loses money."),
            [
                new("amount", GmSchema.Integer(1, 100000), new("montant", "amount")),
                new("currency", currencies, new("monnaie", "currency")),
            ], CompanionsMayAct: true),
            new(AwardXp, new("Attribue des points d'expérience.", "Awards Experience Points."),
            [
                new("amount", GmSchema.Integer(1, 10000), new("PX", "XP")),
                new("reason", GmSchema.String(), new("défi surmonté", "challenge overcome")),
            ], PlannedOnly: true),
            new(StartCombat, new("Un combat commence contre un groupe d'adversaires (une action par type d'adversaire) ; le moteur le joue.",
                "A fight starts against a group of enemies (one action per kind of enemy); the engine plays it."),
            [
                new("monster", GmSchema.Enum(OfferedMonsters(context).Select(m => m.Name[l]).Order()), new("type d'adversaire", "kind of enemy")),
                new("count", GmSchema.Integer(1, 10), new("nombre", "how many")),
                new("distance", GmSchema.Enum(Distances.Select(d => d.Label[l])), new("distance au personnage au début du combat", "distance to the character when the fight starts")),
                new("surprise", GmSchema.Enum(Surprises.Select(s => s.Label[l])), new(
                    "qui est pris au dépourvu quand le combat s'engage (embuscade, attaque d'un ennemi qui ne se doute de rien) : Désavantage à son jet d'Initiative ; sinon « aucune »",
                    "who is caught unawares when the fight starts (ambush, attacking an unaware enemy): Disadvantage on their Initiative roll; otherwise \"none\"")),
                new("cover", GmSchema.Enum(Covers.Select(c => c.Label[l])), new(
                    "ce que le lieu offre pour s'abriter des tirs (caisses, murets, arbres : partiel ; meurtrières, créneaux : supérieur) ; sinon « aucun abri »",
                    "what the place offers to take cover from shots (crates, low walls, trees: half; arrow slits, battlements: three-quarters); otherwise \"no cover\"")),
                new("underwater", GmSchema.Enum(Waters.Select(w => w.Label[l])), new(
                    "« sous l'eau » quand le combat se déroule immergé (lac, mer, grotte inondée : armes gênées, résistance au feu) ; sinon « hors de l'eau »",
                    "\"underwater\" when the fight takes place submerged (lake, sea, flooded cave: impeded weapons, resistance to fire); otherwise \"out of the water\"")),
                new("lair", GmSchema.Enum(Lairs.Select(w => w.Label[l])), new(
                    "« dans son antre » quand le combat a lieu dans l'antre d'un monstre légendaire (plus d'utilisations d'action Légendaire et de Résistance légendaire, plus de PX à la victoire) ; sinon « hors de son antre »",
                    "\"in its lair\" when the fight happens in a legendary monster's lair (more Legendary Action and Legendary Resistance uses, more victory XP); otherwise \"outside its lair\"")),
            ]),
            new(CastSpell, new("Le personnage lance un sort hors combat ; le moteur vérifie qu'il le connaît, dépense l'emplacement et applique l'effet.",
                "The character casts a spell outside a fight; the engine checks the character knows it, spends the slot and applies the effect."),
            [
                new("spell", GmSchema.Enum(Catalog.Spells.Values.Select(s => s.Name[l]).Order()), new("sort", "spell")),
                new("target", GmSchema.String(), new($"cible : « {SelfTarget[l]} » ou le nom d'une créature ou d'un objet ; un membre du groupe reçoit l'effet sur sa fiche (Bénédiction, Aide : jusqu'à trois noms, « Mira et Thorin »)", $"target: \"{SelfTarget[l]}\" or the name of a creature or object; a member of the party gets the effect on their sheet (Bless, Aid: up to three names, \"Mira and Thorin\")")),
                new("mode", GmSchema.Enum(CastModes.Where(m => (m.SlotLevel ?? 0) <= MaxSlotLevel).Select(m => m.Label[l]).Append(ScrollMode[l])),
                    MaxSlotLevel >= 2
                        ? new($"normal, rituel (10 minutes de plus, sans emplacement), un emplacement de niveau supérieur demandé par le joueur (« niveau 2 »), ou « {ScrollMode.French} » (lu sur un parchemin de sort qu'il porte, qui tombe en poussière, ou lancé par un objet magique : baguette, chapeau, diadème…)",
                            $"normal, ritual (10 more minutes, no slot), a higher-level spell slot asked by the player (\"level 2\"), or \"{ScrollMode.English}\" (read from a spell scroll they carry, which crumbles to dust, or cast by a magic item: wand, hat, circlet…)")
                        : new($"normal, rituel (10 minutes de plus, sans emplacement), ou « {ScrollMode.French} » (lu sur un parchemin de sort qu'il porte, ou lancé par un objet magique)",
                            $"normal, ritual (10 more minutes, no slot), or \"{ScrollMode.English}\" (read from a spell scroll they carry, or cast by a magic item)")),
                new("metamagic", GmSchema.Enum(Combat.Fight.MetamagicOptions.Where(o => FieldMetamagic.Contains(o.Id)).Select(o => o.Name[l]).Prepend(NoMetamagic[l])),
                    new($"Métamagie d'un Ensorceleur qui la demande (points de sorcellerie) ; sinon « {NoMetamagic.French} »",
                        $"Metamagic of a Sorcerer who asks for it (Sorcery Points); otherwise \"{NoMetamagic.English}\"")),
            ], Declared: true, CompanionsMayAct: true),
            new(LightSource, new("Le personnage allume et prend en main, pose au sol (allumée) ou éteint et range une source de lumière qu'il possède (torche, lampe, lanterne, bougie) ; elle occupe une main.",
                "The character lights and takes in hand, sets down on the ground (lit) or puts out and stows a light source they own (torch, lamp, lantern, candle); it takes a hand."),
            [
                new("item", GmSchema.String(), new("nom de la source de lumière", "name of the light source")),
                new("state", GmSchema.Enum(LightStates.Select(s => s.Label[l])), new("ce qu'il en fait", "what they do with it")),
            ], Declared: true, CompanionsMayAct: true),
            new(UseItem, new("Le personnage utilise hors combat un consommable qu'il possède (boire une potion ou un antidote, enduire son arme de poison, stabiliser un blessé avec une trousse de soins, lancer une flasque sur un objet) ; le moteur applique l'effet et retire l'objet.",
                "The character uses a consumable they own outside a fight (drink a potion or Antitoxin, coat their weapon with poison, stabilize a wounded creature with a Healer's Kit, throw a flask at an object); the engine applies the effect and removes the item."),
            [
                new("item", GmSchema.String(), new("nom de l'objet possédé", "name of the owned item")),
                new("target", GmSchema.String(), new($"qui en bénéficie : « {SelfTarget[l]} » ou le nom d'une créature ; une flasque lancée sur un objet (acide sur une serrure, feu grégeois sur une porte) : « objet : <l'objet> »",
                    $"who benefits: \"{SelfTarget[l]}\" or the name of a creature; a flask thrown at an object (acid on a lock, alchemist's fire on a door): \"object: <the object>\"")),
            ], Declared: true, CompanionsMayAct: true),
            new(UseAbility, new("Le personnage emploie hors combat une aptitude de classe qui se dépense (Imposition des mains, Second souffle, Survivance…) ; le moteur dépense l'utilisation et applique l'effet. Les aptitudes possibles sont sur la fiche.",
                "The character uses, outside a fight, a class ability that is spent (Lay On Hands, Second Wind, Preserve Life…); the engine spends the use and applies the effect. The possible abilities are on the sheet."),
            [
                new("ability", GmSchema.Enum(Features.ActivatedAbilities.All.Where(a => (a.Scope & Features.AbilityScope.Field) != 0).Select(a => a.Name[l])), new("nom de l'aptitude", "name of the ability")),
                new("target", GmSchema.String(), new($"qui en bénéficie : « {SelfTarget[l]} » ou le nom d'un membre du groupe", $"who benefits: \"{SelfTarget[l]}\" or the name of a member of the party")),
                new("amount", GmSchema.Integer(0, 200), new("points d'une réserve à dépenser (Imposition des mains) ; 0 : ce qu'il faut", "points of a pool to spend (Lay On Hands); 0: what is needed")),
            ], Declared: true, CompanionsMayAct: true),
            new(Hazard, new("Un danger hors combat touche le personnage : piège, chute, poison, éboulement, froid ou chaleur extrêmes, manque d'eau. Le moteur lance le jet de sauvegarde et les dégâts, et applique l'état. Une action par personnage touché.",
                "A danger outside a fight hits the character: a trap, a fall, poison, a cave-in, extreme cold or heat, lack of water. The engine rolls the saving throw and the damage, and applies the condition. One action per character hit."),
            [
                new("poison", GmSchema.Enum(Rpg.Systems.Srd521.Characters.Poisons.All(Catalog).Select(p => p.Name[l]).Prepend(NoCondition[l])),
                    new($"un poison du SRD (bu, inhalé, touché, sur une arme) : le moteur applique exactement ses effets et ignore damage, damage_type, save, dc, on_success, condition et until ; sinon « {NoCondition[l]} »",
                        $"an SRD poison (drunk, inhaled, touched, on a weapon): the engine applies exactly its effects and ignores damage, damage_type, save, dc, on_success, condition and until; otherwise \"{NoCondition[l]}\""), Optional: true),
                new("damage", GmSchema.String(), new($"dés de dégâts (« 2d10 » ; chute : 1d6 par tranche de 3 m, 20d6 au plus ; {Srd521PlayerCharacter.MaxHazardDice} dés au plus) ou « {NoCondition[l]} »",
                    $"damage dice (\"2d10\"; a fall: 1d6 per 10 feet, 20d6 at most; {Srd521PlayerCharacter.MaxHazardDice} dice at most) or \"{NoCondition[l]}\"")),
                new("damage_type", GmSchema.Enum(Enum.GetValues<DamageType>().Select(t => RulesText.Name(t)[l])), new("type de dégâts ; sans dégâts, la nature du danger (froid, feu…)", "damage type; without damage, the nature of the danger (cold, fire…)")),
                new("save", GmSchema.Enum(abilities.Prepend(NoCondition[l])), new($"jet de sauvegarde pour y échapper, ou « {NoCondition[l]} » (une chute)", $"saving throw to escape it, or \"{NoCondition[l]}\" (a fall)")),
                new("dc", GmSchema.Integer(5, 30), new("Degré de difficulté du jet de sauvegarde", "Difficulty Class of the saving throw")),
                new("on_success", GmSchema.Enum(SaveOutcomes.Select(o => o.Label[l])), new("ce que laisse un jet de sauvegarde réussi", "what a successful saving throw leaves")),
                new("condition", GmSchema.Enum(HazardConditions.Select(c => RulesText.Name(c)[l]).Prepend(DehydrationLabel[l]).Prepend(SuffocationLabel[l]).Prepend(RulesText.Exhaustion[l]).Prepend(NoCondition[l])),
                    new("état infligé en cas d'échec (ou sans jet de sauvegarde) ; Épuisement = 1 niveau ; Épuisement (déshydratation) : une journée à boire moins de la moitié de son eau (les voyages le comptent seuls)",
                        "condition inflicted on a failure (or without a saving throw); Exhaustion = 1 level; Exhaustion (dehydration): a day drinking less than half one's water (journeys count it themselves)")),
                new("until", GmSchema.Enum(ConditionEnds.Select(e => e.Label[l])),
                    new("ce qui met fin à l'état au plus tard : repos court (1 heure au plus : un poison d'une heure), repos long (8 heures au plus), guérison (maladie, malédiction : seulement end_condition)",
                        "what ends the condition at the latest: short rest (1 hour at most: a one-hour poison), long rest (8 hours at most), cure (a disease, a curse: only end_condition)")),
                new("targets", GmSchema.Enum(HazardTargets.Select(t => t.Label[l])),
                    new("un personnage, ou tout le groupe (éboulement, gaz, froid : les dégâts sont lancés une fois, chacun fait son jet de sauvegarde)",
                        "one character, or the whole party (a cave-in, gas, cold: the damage is rolled once, each makes their own saving throw)")),
                new("reason", GmSchema.String(), new("le danger", "the danger")),
            ], CompanionsMayAct: true),
            new(EndCondition, new("Un état du personnage prend fin avant le repos prévu (il se libère du filet, le poison se dissipe, on le soigne).",
                "A condition of the character ends before the planned rest (they free themselves from the net, the poison wears off, they are treated)."),
            [
                new("condition", GmSchema.Enum(HazardConditions.Select(c => RulesText.Name(c)[l]).Append(RulesText.Name(Condition.Unconscious)[l]).Append(SuffocationLabel[l]).Append(DehydrationLabel[l]).Append(CurseLabel[l])),
                    new("état qui prend fin ; Empoisonné : met fin aussi au poison (et neutralise des larmes de minuit) ; Inconscient : on le secoue pour le tirer du sommeil d'un poison ; Épuisement (asphyxie) : il respire à nouveau ; Épuisement (déshydratation) : il a bu son quota d'eau d'une journée ; malédiction : levée (Délivrance des malédictions d'un PNJ)",
                        "condition that ends; Poisoned: ends the poison too (and neutralizes Midnight Tears); Unconscious: shaken out of a poison's sleep; Exhaustion (suffocation): they can breathe again; Exhaustion (dehydration): they drank a full day's water; curse: lifted (an NPC's Remove Curse)")),
                new("reason", GmSchema.String(), new("pourquoi", "why")),
            ], CompanionsMayAct: true),
            new(Heal, new("Un PNJ ou un lieu soigne le personnage (prêtre du temple contre une offrande, guérisseur, source sacrée) ; jamais pour un repos, un sort ou une potion du personnage.",
                "An NPC or a place heals the character (a temple priest for an offering, a healer, a sacred spring); never for a rest, nor the character's own spell or potion."),
            [
                new("hit_points", GmSchema.String(), new($"dés de points de vie rendus (« 2d8+3 », comme le sort lancé par le PNJ) ou « {HealAll[0][l]} »",
                    $"dice of Hit Points regained (\"2d8+3\", like the spell the NPC casts) or \"{HealAll[0][l]}\"")),
                new("reason", GmSchema.String(), new("qui soigne", "who heals")),
            ], CompanionsMayAct: true),
            new(Resurrect, new("Ramène un mort du groupe (compagnon ou personnage) à la vie : un membre vivant lance le sort (Retour à la vie dans la minute de la mort, Rappel à la vie ou Réincarnation dans les 10 jours) ou un prêtre PNJ le lance contre le prix du composant (500 po, 1 000 po) ; Doux repos protège le corps. Le moteur vérifie le délai, l'emplacement de sort et l'argent du groupe.",
                "Brings a dead member of the party (companion or character) back to life: a living member casts the spell (Revivify within a minute of the death, Raise Dead or Reincarnate within 10 days) or an NPC priest casts it for the price of the component (500 GP, 1,000 GP); Gentle Repose protects the body. The engine checks the time limit, the spell slot and the party's money."),
            [
                new("target", GmSchema.String(), new("le mort à ramener (nom exact)", "the dead member to bring back (exact name)")),
                new("spell", GmSchema.String(), new("Retour à la vie, Rappel à la vie, Réincarnation ou Doux repos", "Revivify, Raise Dead, Reincarnate or Gentle Repose")),
                new("caster", GmSchema.String(), new($"le membre vivant qui lance le sort (nom exact), ou « {Srd521Party.PriestCaster} » pour un prêtre PNJ", $"the living member who casts the spell (exact name), or \"{Srd521Party.PriestCaster}\" for an NPC priest")),
            ]),
            new(HeroicInspiration, new("Accorde l'Inspiration héroïque au personnage pour un geste particulièrement héroïque, fidèle à son personnage ou amusant (une à la fois ; le moteur la dépense pour relancer un test ou un jet de sauvegarde raté).",
                "Grants the character Heroic Inspiration for something particularly heroic, in character or entertaining (one at a time; the engine spends it to reroll a failed check or saving throw)."),
            [
                new("reason", GmSchema.String(), new("le geste récompensé", "the deed rewarded")),
            ], CompanionsMayAct: true),
            new(Craft, new("Le personnage fabrique un objet (artisanat : objet ordinaire avec l'outil qu'il maîtrise, potion de guérison avec un matériel d'herboriste, parchemin d'un sort préparé) ; le moteur vérifie l'outil et la maîtrise, paie les matières premières et fait passer les jours de travail.",
                "The character crafts an item (an ordinary item with a tool they are proficient with, a Potion of Healing with an Herbalism Kit, a scroll of a prepared spell); the engine checks the tool and proficiency, pays the raw materials and makes the days of work pass."),
            [
                new("item", GmSchema.String(), new("objet fabriqué (« Flèches (20) », « Potion de guérison », « Parchemin de sort (Soins) »)", "item crafted (\"Arrows (20)\", \"Potion of Healing\", \"Spell Scroll (Cure Wounds)\")")),
                new("quantity", GmSchema.Integer(1, 20), new("combien", "how many")),
            ], CompanionsMayAct: true),
            new(Rest, new("Le personnage termine un repos au calme ; le moteur applique la récupération (PV, dés de vie, aptitudes).",
                "The character finishes a rest in peace; the engine applies the recovery (HP, Hit Point Dice, features)."),
            [
                new("kind", GmSchema.Enum(RestKinds.Select(k => k.Label[l])), new("court (1 heure) ou long (8 heures ; commencé à midi ou après, il finit le lendemain matin)", "short (1 hour) or long (8 hours; begun at noon or later, it ends the next morning)")),
            ], Peaceful: true),
        ];
    }

    public IPartyRules Party(Party party) => new Srd521Party(party);

    /// <summary>The classes of the catalog that have a pregenerated character to start a recruit's sheet from.</summary>
    public IReadOnlyList<string> RecruitClasses(Language language) => [.. Catalog.Classes.Values
        .Where(c => Pregenerated.OfClass(c.Id) is not null)
        .OrderBy(c => c.Id, StringComparer.Ordinal)
        .Select(c => c.Name[language])];

    /// <summary>Parameters of recruit_companion naming the recruit's species and background.</summary>
    public const string RecruitSpecies = "species", RecruitBackground = "background";

    /// <summary>« comme sa classe » / "as their class": the species or background of the class's pregenerated character.</summary>
    private static string AsTheClass(Language l) => l.Pick("comme sa classe", "as their class");

    /// <summary>The recruit's species and background, so that the sheet matches the NPC.</summary>
    public IReadOnlyList<GmActionParameter> RecruitParameters(Language language) =>
    [
        new(RecruitSpecies, GmSchema.Enum([.. Catalog.Species.Values.OrderBy(s => s.Id, StringComparer.Ordinal).Select(s => s.Name[language]), AsTheClass(language)]),
            new($"son espèce, d'après sa description (« {AsTheClass(Language.French)} » si elle n'est pas dans la liste)",
                $"their species, after their description (\"{AsTheClass(Language.English)}\" when it is not in the list)")),
        new(RecruitBackground, GmSchema.Enum([.. Catalog.Backgrounds.Values.OrderBy(b => b.Id, StringComparer.Ordinal).Select(b => b.Name[language]), AsTheClass(language)]),
            new($"son historique, d'après son passé (« {AsTheClass(Language.French)} » si aucun ne convient)",
                $"their background, after their past (\"{AsTheClass(Language.English)}\" when none fits)")),
    ];

    public LocalizedText? ValidateRecruit(Recruit recruit)
    {
        if (recruit.Option(RecruitSpecies) is { } species && !IsAsTheClass(species) && FindNamed(Catalog.Species.Values, s => s.Name, species) is null)
            return LocalizedText.Create(l => l.Pick($"espèce inconnue « {species} » : ", $"unknown species \"{species}\": ")
                + string.Join(", ", Catalog.Species.Values.Select(s => s.Name[l])));
        if (recruit.Option(RecruitBackground) is { } background && !IsAsTheClass(background) && FindNamed(Catalog.Backgrounds.Values, b => b.Name, background) is null)
            return LocalizedText.Create(l => l.Pick($"historique inconnu « {background} » : ", $"unknown background \"{background}\": ")
                + string.Join(", ", Catalog.Backgrounds.Values.Select(b => b.Name[l])));
        return null;
    }

    private static bool IsAsTheClass(string value) =>
        RulesText.Normalize(value) == RulesText.Normalize(AsTheClass(Language.French)) || RulesText.Normalize(value) == RulesText.Normalize(AsTheClass(Language.English));

    private static T? FindNamed<T>(IEnumerable<T> items, Func<T, LocalizedText> name, string wanted) where T : class =>
        items.FirstOrDefault(i => RulesText.Normalize(name(i).French) == RulesText.Normalize(wanted) || RulesText.Normalize(name(i).English) == RulesText.Normalize(wanted));

    /// <summary>
    /// A recruit's sheet, as close to the NPC as the catalog allows: the pregenerated character of the class (scores, class
    /// choices, equipment) renamed, with the species and background the GM named (their choices made again, the background's
    /// ability increases on the abilities the class values most), the weapons, armor and shield the NPC's description names
    /// added and worn when the class is trained with them; raised to the hero's level with the recommended choices
    /// (<see cref="Builds.Complete"/>).
    /// </summary>
    public IPlayerCharacter? CreateCompanion(Recruit recruit)
    {
        var classId = Catalog.Classes.Values.FirstOrDefault(c => RulesText.Normalize(c.Name.French) == RulesText.Normalize(recruit.Class)
            || RulesText.Normalize(c.Name.English) == RulesText.Normalize(recruit.Class) || c.Id == recruit.Class)?.Id;
        if (classId is null || Pregenerated.OfClass(classId) is not { } template)
            return null;
        var sheet = template with { Id = "recruit-" + Rpg.Game.World.WorldState.NewId(recruit.Name, []), Name = recruit.Name };
        if (recruit.Option(RecruitSpecies) is { } speciesName && FindNamed(Catalog.Species.Values, s => s.Name, speciesName) is { } species && species.Id != sheet.SpeciesId)
            sheet = WithoutChoices(sheet, "species.") with { SpeciesId = species.Id, Size = species.Sizes[0] };
        if (recruit.Option(RecruitBackground) is { } backgroundName && FindNamed(Catalog.Backgrounds.Values, b => b.Name, backgroundName) is { } background && background.Id != sheet.BackgroundId)
        {
            var oldFeat = Catalog.Backgrounds[sheet.BackgroundId].FeatId;
            sheet = WithoutChoices(WithoutChoices(sheet, "background."), $"feat.{oldFeat}") with
            {
                BackgroundId = background.Id,
                AbilityIncreases = BackgroundIncreases(sheet, background),
            };
        }
        sheet = Builds.Complete(sheet, Catalog);
        int level = Math.Clamp(recruit.Level, 1, Advancement.LevelCap(sheet, Catalog));
        if (level > 1)
        {
            (sheet, _) = Advancement.Apply(sheet with { Experience = Advancement.ExperienceThresholds[level - 1] }, Catalog);
            sheet = Builds.Complete(sheet, Catalog);
        }
        sheet = CharacterCreation.WithFullHitPoints(Described(sheet, recruit.Description), Catalog);
        return CreateCharacter(sheet);
    }

    /// <summary>Where <paramref name="item"/> is first named in <paramref name="text"/> (normalized), any of its names.</summary>
    private static int FirstMention(string text, ItemDefinition item) => new[] { item.Name.French, item.Name.English }.Concat(item.Aliases)
        .Select(n => text.IndexOf(" " + Words(n) + " ", StringComparison.Ordinal)).Where(i => i >= 0).DefaultIfEmpty(int.MaxValue).Min();

    /// <summary>The words of <paramref name="text"/>, lowercase and without accents, one space between them ("hache d armes").</summary>
    private static string Words(string text) =>
        string.Join(' ', TextKeys.Words(text));

    private static CharacterSheet WithoutChoices(CharacterSheet sheet, string prefix) =>
        sheet with { Choices = sheet.Choices.Where(c => !c.Key.StartsWith(prefix, StringComparison.Ordinal)).ToDictionary() };

    /// <summary>The background's +2 / +1 on its two abilities the sheet's scores put highest (what the class values most).</summary>
    private static IReadOnlyDictionary<Abilities.Ability, int> BackgroundIncreases(CharacterSheet sheet, BackgroundDefinition background)
    {
        var ranked = background.Abilities.OrderByDescending(a => sheet.BaseAbilityScores[a]).ToList();
        return new Dictionary<Abilities.Ability, int> { [ranked[0]] = 2, [ranked[1]] = 1 };
    }

    /// <summary>
    /// The weapons, armor and shields named in <paramref name="description"/> (catalog names and aliases in either language,
    /// whole words) added to the sheet; those the class is trained with are taken in hand or worn.
    /// </summary>
    private CharacterSheet Described(CharacterSheet sheet, string description)
    {
        var text = " " + Words(description) + " ";
        var named = Catalog.Items.Values
            .Where(i => i is WeaponDefinition or ArmorDefinition)
            .Where(i => new[] { i.Name.French, i.Name.English }.Concat(i.Aliases)
                .Any(n => n.Length >= 3 && text.Contains(" " + Words(n) + " ", StringComparison.Ordinal)))
            .ToList();
        // A name inside another found ("épée" inside "épée longue") is the longer one only.
        named = [.. named.Where(i => !named.Any(o => o != i && RulesText.Normalize(o.Name.French).Contains(RulesText.Normalize(i.Name.French), StringComparison.Ordinal)
            && RulesText.Normalize(o.Name.French).Length > RulesText.Normalize(i.Name.French).Length))];
        if (named.Count == 0)
            return sheet;
        var stats = CharacterEvaluator.Evaluate(sheet, Catalog).Stats;
        bool armed = false;
        foreach (var item in named.OrderBy(i => FirstMention(text, i)))
        {
            if (sheet.Inventory.All(e => e.ItemId != item.Id))
                sheet = sheet with { Inventory = [.. sheet.Inventory, new InventoryEntry(item.Id)] };
            // The first weapon named is the one in hand; the others are carried.
            bool trained = item switch
            {
                WeaponDefinition weapon => !armed && (armed = stats?.IsProficientWith(weapon) == true),
                ArmorDefinition armor => stats?.ArmorTraining.Contains(armor.Category) == true,
                _ => false,
            };
            if (trained && sheet.Inventory.Any(e => e.ItemId == item.Id && !e.Equipped))
                sheet = Equipment.Equip(sheet, Catalog, item.Id).Sheet;
        }
        return sheet;
    }

    /// <summary>The catalog's light sources held in hand (torch, lamp, lanterns, candle), for a follower's npc_light.</summary>
    public IReadOnlyList<string> LightSources(Language language) => [.. Catalog.Items.Values
        .Where(Vision.IsLightSource)
        .OrderBy(i => i.Id, StringComparer.Ordinal)
        .Select(i => i.Name[language])];

    public IPlayerCharacter LoadCharacter(JsonElement state) =>
        new Srd521PlayerCharacter(state.Deserialize<CharacterSheet>(CharacterSheetJson.Options)
            ?? throw new InvalidDataException("Empty character in game save."), Catalog);

    /// <summary>A character from the character repository, for a new game.</summary>
    public Srd521PlayerCharacter CreateCharacter(CharacterSheet sheet) => new(sheet, Catalog);

    public ICharacterStore Characters(IDocumentStore store) => new CharacterStore(this, new CharacterRepository(store));

    private sealed class CharacterStore(Srd521GameRules rules, CharacterRepository repository) : ICharacterStore
    {
        public IReadOnlyList<CharacterSummary> List() => repository.All()
            .Select(sheet => new CharacterSummary(sheet.Id, sheet.Name, Summary(sheet), Pregenerated.IsPregenerated(sheet.Id))).ToList();

        public IReadOnlyList<string> SuggestedCompanions(string heroId) => [Pregenerated.CompanionFor(repository.Find(heroId)).Id];

        public IPlayerCharacter Load(string idOrName) => rules.CreateCharacter(repository.Find(idOrName));

        public ICharacterCreator Creator => new Srd521CharacterCreator(rules, repository);

        public IReadOnlyList<IReadOnlyList<string>>? Answers(string id) => repository.Answers(id);

        public void Rename(string id, string name) => repository.Rename(id, name);

        public void Delete(string id) => repository.Delete(id);

        public Rpg.AI.GeneratedImage? ShippedPortrait(string id) => Pregenerated.Portrait(id);

        private LocalizedText Summary(CharacterSheet sheet)
        {
            var species = rules.Catalog.Species.GetValueOrDefault(sheet.SpeciesId)?.Name ?? LocalizedText.Invariant(sheet.SpeciesId);
            var @class = rules.Catalog.Classes.GetValueOrDefault(sheet.ClassId)?.Name ?? LocalizedText.Invariant(sheet.ClassId);
            return LocalizedText.Create(l => l.Pick($"{species[l]}, {@class[l]} niveau {sheet.Level}", $"{species[l]}, level {sheet.Level} {@class[l]}"));
        }
    }
}
