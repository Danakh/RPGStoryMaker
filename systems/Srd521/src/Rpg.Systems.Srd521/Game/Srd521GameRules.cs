using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Game;

/// <summary>SRD 5.2.1 side of the game master loop: rules guidance, GM actions and the player character.</summary>
public sealed class Srd521GameRules(RulesCatalog catalog) : IGameRules
{
    public const string RequestCheck = "request_check";
    public const string RequestSave = "request_save";
    public const string GiveItem = "give_item";
    public const string TakeItem = "take_item";
    public const string GiveMoney = "give_money";
    public const string TakeMoney = "take_money";
    public const string AwardXp = "award_xp";
    public const string StartCombat = "start_combat";

    public static Srd521GameRules Instance { get; } = new(Srd521System.Instance.Catalog);

    public RulesCatalog Catalog { get; } = catalog;

    public string SystemId => Srd521System.SystemId;

    public LocalizedText Name { get; } = new("SRD 5.2.1 (cinquième édition, version 2024)", "SRD 5.2.1 (fifth edition, 2024 version)");

    /// <summary>Experience Points needed for levels 1 to 20 (Character Advancement table).</summary>
    public static IReadOnlyList<int> ExperienceThresholds { get; } =
        [0, 300, 900, 2700, 6500, 14000, 23000, 34000, 48000, 64000, 85000, 100000, 120000, 140000, 165000, 195000, 225000, 265000, 305000, 355000];

    public LocalizedText GmGuidelines { get; } = new(
        """
        Règles (SRD 5.2.1) :
        - Test de caractéristique : d20 + modificateur contre un Degré de difficulté (DD). Degrés de difficulté courants : Très facile 5, Facile 10, Modérée 15, Difficile 20, Très difficile 25, Presque impossible 30.
        - Choisis la compétence qui correspond le mieux à l'action : mentir ou bluffer → Tromperie ; convaincre sincèrement → Persuasion ; menacer → Intimidation ; deviner une intention → Intuition ; fouiller, déduire → Investigation ; repérer → Perception ; se cacher → Discrétion. Une caractéristique seule seulement si aucune compétence ne convient.
        - Jet de sauvegarde (request_save) : pour résister à un piège, un poison, un sort ou un autre danger.
        - Avantage quand les circonstances aident nettement le personnage, Désavantage quand elles le gênent ; sinon « normal ».
        - L'attitude d'un PNJ est Amicale, Indifférente ou Hostile ; un test de Charisme (Persuasion, Intimidation, Tromperie…) peut la faire évoluer.
        - Points d'expérience (PX) : attribue-les (award_xp) quand un défi est surmonté ; 300 PX font passer du niveau 1 au niveau 2.
        - Objets : utilise de préférence les noms d'équipement du SRD ; un objet propre à l'histoire (clé, lettre…) est accepté sous n'importe quel nom.
        - Monnaie : po (pièce d'or), pa (pièce d'argent), pc (pièce de cuivre).
        """,
        """
        Rules (SRD 5.2.1):
        - Ability check: d20 + modifier against a Difficulty Class (DC). Typical Difficulty Classes: Very easy 5, Easy 10, Medium 15, Hard 20, Very hard 25, Nearly impossible 30.
        - Pick the skill that best fits the action: lying or bluffing → Deception; sincerely convincing → Persuasion; threatening → Intimidation; reading intentions → Insight; searching, deducing → Investigation; noticing → Perception; hiding → Stealth. An ability alone only when no skill fits.
        - Saving throw (request_save): to resist a trap, poison, spell or other danger.
        - Advantage when circumstances clearly help the character, Disadvantage when they hinder; otherwise "normal".
        - An NPC's attitude is Friendly, Indifferent or Hostile; a Charisma check (Persuasion, Intimidation, Deception…) can change it.
        - Experience Points (XP): award them (award_xp) when a challenge is overcome; 300 XP take a character from level 1 to level 2.
        - Items: prefer SRD equipment names; a story item (key, letter…) is accepted under any name.
        - Coins: GP (gold piece), SP (silver piece), CP (copper piece).
        """);

    internal static IReadOnlyList<(RollMode Mode, LocalizedText Label)> Modes { get; } =
    [
        (RollMode.Normal, new("normal", "normal")),
        (RollMode.Advantage, new("avantage", "advantage")),
        (RollMode.Disadvantage, new("désavantage", "disadvantage")),
    ];

    internal static LocalizedText NoCondition { get; } = new("aucun", "none");

    /// <summary>
    /// Ability check without a skill, e.g. "Charisme (sans compétence)": the label steers the GM toward skills,
    /// which small models otherwise tend to skip.
    /// </summary>
    internal static LocalizedText AbilityAloneLabel(Ability ability) =>
        LocalizedText.Create(l => RulesText.Name(ability)[l] + l.Pick(" (sans compétence)", " (no skill)"));

    internal static IReadOnlyList<(string Unit, Func<long, Money> Create, LocalizedText Label)> Currencies { get; } =
    [
        ("gp", Money.Gp, new("po", "GP")),
        ("sp", Money.Sp, new("pa", "SP")),
        ("cp", Money.Cp, new("pc", "CP")),
    ];

    public IReadOnlyList<GmActionDefinition> Actions(Language l)
    {
        var tests = Skills.All.Select(s => RulesText.Name(s)[l]).Concat(AbilityScores.All.Select(a => AbilityAloneLabel(a)[l]));
        var abilities = AbilityScores.All.Select(a => RulesText.Name(a)[l]);
        var conditions = Enum.GetValues<Condition>().Select(c => RulesText.Name(c)[l]).Prepend(NoCondition[l]);
        var modes = GmSchema.Enum(Modes.Select(m => m.Label[l]));
        var currencies = GmSchema.Enum(Currencies.Select(c => c.Label[l]));
        var reason = new GmActionParameter("reason", GmSchema.String(), new("l'action annoncée par le joueur que ce jet départage", "the action declared by the player that this roll decides"));

        return
        [
            new(RequestCheck, new("Demande un test de caractéristique au personnage (le moteur lance le dé).", "Asks the character for an ability check (the engine rolls)."),
            [
                new("test", GmSchema.Enum(tests), new("compétence, ou caractéristique seule", "skill, or ability alone")),
                new("dc", GmSchema.Integer(5, 30), new("Degré de difficulté", "Difficulty Class")),
                new("mode", modes, new("avantage, désavantage ou normal", "advantage, disadvantage or normal")),
                reason,
            ]),
            new(RequestSave, new("Demande un jet de sauvegarde pour résister à un danger.", "Asks for a saving throw to resist a danger."),
            [
                new("ability", GmSchema.Enum(abilities), new("caractéristique", "ability")),
                new("dc", GmSchema.Integer(5, 30), new("Degré de difficulté", "Difficulty Class")),
                new("against", GmSchema.Enum(conditions), new("état infligé en cas d'échec", "condition inflicted on a failure")),
                new("mode", modes, new("avantage, désavantage ou normal", "advantage, disadvantage or normal")),
                reason,
            ]),
            new(GiveItem, new("Le personnage obtient un objet.", "The character gets an item."),
            [
                new("item", GmSchema.String(), new("nom de l'objet", "item name")),
                new("quantity", GmSchema.Integer(1, 100), new("quantité", "quantity")),
            ]),
            new(TakeItem, new("Le personnage perd, donne ou consomme un objet qu'il possède.", "The character loses, gives away or uses up an item they own."),
            [
                new("item", GmSchema.String(), new("nom de l'objet possédé", "name of the owned item")),
                new("quantity", GmSchema.Integer(1, 100), new("quantité", "quantity")),
            ]),
            new(GiveMoney, new("Le personnage reçoit de l'argent.", "The character receives money."),
            [
                new("amount", GmSchema.Integer(1, 100000), new("montant", "amount")),
                new("currency", currencies, new("monnaie", "currency")),
            ]),
            new(TakeMoney, new("Le personnage paie ou perd de l'argent.", "The character pays or loses money."),
            [
                new("amount", GmSchema.Integer(1, 100000), new("montant", "amount")),
                new("currency", currencies, new("monnaie", "currency")),
            ]),
            new(AwardXp, new("Attribue des points d'expérience.", "Awards Experience Points."),
            [
                new("amount", GmSchema.Integer(1, 10000), new("PX", "XP")),
                new("reason", GmSchema.String(), new("défi surmonté", "challenge overcome")),
            ]),
            new(StartCombat, new("Un combat commence.", "A fight starts."),
            [
                new("enemies", GmSchema.String(), new("adversaires", "enemies")),
            ]),
        ];
    }

    public IPlayerCharacter LoadCharacter(JsonElement state) =>
        new Srd521PlayerCharacter(state.Deserialize<CharacterSheet>(CharacterSheetJson.Options)
            ?? throw new InvalidDataException("Empty character in game save."), Catalog);

    /// <summary>A character from the character repository, for a new game.</summary>
    public IPlayerCharacter CreateCharacter(CharacterSheet sheet) => new Srd521PlayerCharacter(sheet, Catalog);
}
