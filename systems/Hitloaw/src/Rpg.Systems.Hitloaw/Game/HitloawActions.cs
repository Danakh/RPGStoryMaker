using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Combat;
using Rpg.Systems.Hitloaw.Definitions;

namespace Rpg.Systems.Hitloaw.Game;

/// <summary>The GM's actions: their catalog, and how each is read (values accepted in either language).</summary>
public sealed partial class HitloawGameRules
{
    public const string RequestCheck = GmActionNames.RequestCheck, GiveItem = GmActionNames.GiveItem, TakeItem = GmActionNames.TakeItem,
        GiveMoney = GmActionNames.GiveMoney, TakeMoney = GmActionNames.TakeMoney, AwardXp = GmActionNames.AwardXp,
        StartCombat = GmActionNames.StartCombat, Rest = GmActionNames.Rest, UseItem = "use_item", Heal = "heal", Hazard = "hazard",
        RecordDeed = "record_deed", ChangeJob = "change_job", SellManaStone = "sell_mana_stone", MakeRemedy = "make_remedy",
        Explore = "explore_labyrinth", Hunt = "hunt", IdentifyCard = "identify_card", FuseCard = "fuse_card", ForgeItem = "forge_item";

    /// <summary>Jobs whose guild has an altar in the cities of the first floors.</summary>
    public static readonly IReadOnlyList<string> Altars = ["explorer", "warrior", "swordsman", "merchant", "herbalist", "alchemist", "farmer", "monk",
        "blacksmith", "beast-warrior", "fisher", "dragon-knight", "forest-ranger", "innkeeper", "epicurean", "mage", "bounty-hunter"];

    private static readonly LocalizedText None = new("aucun", "none"), Ordinary = new("ordinaire", "ordinary"), Boss = new("boss", "boss"), HeartGuardian = new("gardien du cœur", "heart guardian"),
        FoesSurprised = new("adversaires surpris", "opponents surprised"), PartySurprised = new("groupe surpris", "party surprised"), Poisoned = new("Empoisonné", "Poisoned");

    private static readonly LocalizedText Yes = new("oui", "yes"), No = new("non", "no"),
        HiredSmith = new("un Forgeron du lieu, payé", "a Blacksmith of the place, paid"), MemberSmith = new("un membre du groupe", "a party member");

    public static bool? ParseYesNo(string? text) => text is null || Terms.Same(text, No) ? false : Terms.Same(text, Yes) ? true : null;

    /// <summary>Whether the fusion is made by a Blacksmith who is not of the party; null: unreadable.</summary>
    public static bool? ParseHiredSmith(string? text) => Terms.Same(text, HiredSmith) ? true : Terms.Same(text, MemberSmith) ? false : null;

    private static readonly IReadOnlyList<(int Copper, LocalizedText Name)> Currencies =
        [(1, new("cuivre", "copper")), (Terms.CopperPerSilver, new("argent", "silver")), (Terms.CopperPerGold, new("or", "gold"))];

    /// <summary>Names of the coins, which are not items (<see cref="NotAnItem"/>).</summary>
    internal static readonly IReadOnlySet<string> CoinNames = Currencies.SelectMany(c => NotAnItem.Coin(c.Name)).ToHashSet();

    /// <summary>
    /// The foes of one fight within the limit of its floor (<see cref="MonsterStats.MaximumInFight"/>), whatever asked for them:
    /// several actions, the difficulty, survivors of a lost fight. Survivors come back first, then bosses and NPCs.
    /// </summary>
    internal static IReadOnlyList<FoeGroup> WithinLimit(IReadOnlyList<FoeGroup> groups, IReadOnlyList<Fighter>? survivors)
    {
        bool Returns(FoeGroup group) => survivors?.Any(s => s.Creature == group.Foe.Id) == true;
        // People have a limit of their own, whatever the floor: that of a party.
        var monsters = groups.Where(g => g.Person is null).ToList();
        if (monsters.Count < groups.Count)
        {
            int people = PersonFoe.MaximumInFight - (groups.Any(g => g.Person is not null && Returns(g)) ? survivors!.Count(s => !s.IsMonster) : 0);
            var fighting = new List<FoeGroup>();
            foreach (var group in groups.Where(g => g.Person is not null).OrderByDescending(Returns).ThenByDescending(g => g.Npc is not null))
            {
                int count = Returns(group) ? group.Count : Math.Min(group.Count, people);
                if (count <= 0)
                    continue;
                fighting.Add(group with { Count = count });
                if (!Returns(group))
                    people -= count;
            }
            return monsters.Count == 0 ? fighting : [.. WithinLimit(monsters, survivors), .. fighting];
        }
        int room = MonsterStats.MaximumInFight(groups.Max(g => g.Foe.Level)) - (groups.Any(Returns) ? survivors!.Count(s => s.IsMonster) : 0);
        var kept = new List<FoeGroup>();
        foreach (var group in groups.OrderByDescending(Returns).ThenByDescending(g => g.Foe.Boss).ThenByDescending(g => g.Npc is not null))
        {
            // The survivors replace the groups of their kind: already counted.
            int count = Returns(group) ? group.Count : Math.Min(group.Count, room);
            if (count <= 0)
                continue;
            kept.Add(group with { Count = count });
            if (!Returns(group))
                room -= count;
        }
        return kept;
    }

    private static LocalizedText TooMany(int floor)
    {
        int most = MonsterStats.MaximumInFight(floor);
        return new($"{most} monstre(s) au plus dans un combat de l'étage {floor}, toutes espèces confondues.", $"{most} monster(s) at most in a fight of floor {floor}, all species together.");
    }

    public static LocalizedText RestName(RestKind kind) => kind switch
    {
        RestKind.Pause => new("pause d'une heure", "one-hour pause"),
        RestKind.Night => new("nuit à l'abri avec un repas", "night in shelter with a meal"),
        _ => new("nuit à la dure", "rough night"),
    };

    private static LocalizedText KindName(MonsterStats monster) => monster.Guardian ? HeartGuardian : monster.Boss ? Boss : Ordinary;

    /// <summary>Whether a "kind" is a boss or a heart guardian.</summary>
    private static bool IsBossKind(string? kind) => Terms.Same(kind, Boss) || Terms.Same(kind, HeartGuardian);

    public IReadOnlyList<GmActionDefinition> Actions(Language l) => Actions(l, GmContext.None);

    /// <summary>How many levels above the party the monsters and materials offered to the GM go.</summary>
    private const int Reach = 10;

    /// <summary>The species of the bands the party may reach and those the content names; the pieces a Blacksmith of the party might forge.</summary>
    public IReadOnlyList<GmActionDefinition> Actions(Language l, GmContext context)
    {
        var catalog = Catalog.Instance;
        int deepest = context.Levels.Count == 0 ? MonsterStats.DeepestFloor : context.Levels.Max() + Reach;
        var monsters = catalog.Monsters.Where(m => m.FirstFloor <= deepest || context.Creatures.Any(c => catalog.FindCreature(c) is MonsterStats named && named.Species == m)).ToList();
        var pieces = catalog.Items.Where(i => i.Recipe is not null && i.Tier <= Ranks.UsualTier(Ranks.Of(deepest))).ToList();
        GmActionParameter Text(string name, LocalizedText description, bool optional = false) => new(name, GmSchema.String(), description, optional);
        GmActionParameter Number(string name, int from, int to, LocalizedText description, bool optional = false) => new(name, GmSchema.Integer(from, to), description, optional);
        GmActionParameter Choice(string name, IEnumerable<LocalizedText> values, LocalizedText description, bool optional = false) => new(name, GmSchema.Enum(values.Select(v => v[l])), description, optional);
        var stats = Enum.GetValues<Stat>().Select(Terms.Name).ToList();
        var difficulties = Terms.Difficulties.Select(d => d.Name).ToList();
        var reason = Text("reason", new("Pourquoi, en quelques mots", "Why, in a few words"), optional: true);
        return
        [
            new(RequestCheck, new("Demande un test : 2d10 + attribut + aptitude contre une difficulté (le moteur lance les dés). Jamais pour attaquer un monstre : start_combat.",
                    "Asks for a check: 2d10 + attribute + aptitude against a difficulty (the engine rolls). Never to attack a monster: start_combat."),
                [
                    Choice("attribute", stats, new("L'attribut qui compte", "The attribute that matters")),
                    Choice("field", [None, .. catalog.Fields.Select(f => f.Name)], new("Le domaine de la tâche : la classe active y ajoute son aptitude si elle le couvre (le moteur le sait)", "The field of the task: the active job adds its aptitude if it covers it (the engine knows)")),
                    Choice("difficulty", difficulties, new("La difficulté", "The difficulty")),
                    Choice("mode", [Terms.Normal, Terms.Favorable, Terms.Unfavorable], new("Favorable : circonstances ou aide nettement utiles ; défavorable : nettement gênantes", "Favorable: clearly helpful circumstances or help; unfavorable: clearly hindering"), optional: true),
                    reason,
                ], CompanionsMayAct: true, GroupMayAct: true),
            new(StartCombat, new("Commence un combat contre des monstres (une action par espèce). Le moteur joue tout le combat.", "Starts a fight against monsters (one action per species). The engine plays the whole fight."),
                [
                    Choice("monster", monsters.Select(m => m.Name), LocalizedText.Create(l => l.Pick("L'espèce, selon l'étage (chacune descend aussi 3 étages plus bas). ", "The species, by floor (each also goes 3 floors deeper). ")
                        + string.Join(" ; ", monsters.GroupBy(m => m.Band).Select(b => l.Pick($"Étages {b.First().FirstFloor} à {b.First().LastFloor - 3} : ", $"Floors {b.First().FirstFloor} to {b.First().LastFloor - 3}: ") + string.Join(", ", b.Select(m => m.Name[l]))))
                        + (deepest >= MonsterStats.ElderFloor ? l.Pick(". À partir de l'étage 34, les mêmes reviennent dans le même ordre", ". From floor 34 on, the same come back in the same order") : ""))),
                    Number("level", MonsterStats.MinimumLevel, MonsterStats.DeepestFloor, new("L'étage où l'on est ; hors d'un labyrinthe, toujours 1", "The floor the party is on; outside a labyrinth, always 1")),
                    Number("count", 1, MonsterStats.MaximumInFight(MonsterStats.DeepestFloor), new(
                        "Combien, au plus et toutes espèces confondues : étage 1 : 1 ; étages 2 et 3 : 2 ; étages 4 à 7 : 3 ; étages 8 à 15 : 4 ; étages 16 à 31 : 5 ; étages 32 à 63 : 6 ; au-delà : 7",
                        "How many, at most and all species together: floor 1: 1; floors 2 and 3: 2; floors 4 to 7: 3; floors 8 to 15: 4; floors 16 to 31: 5; floors 32 to 63: 6; beyond: 7")),
                    Choice("kind", [Ordinary, Boss, HeartGuardian], new("Boss : seulement dans la salle du boss, seul aux étages 1 à 11, avec 1 monstre ordinaire de l'étage aux étages 12 à 22, 2 aux étages 23 à 33 (une seconde action) ; à partir de l'étage 34, 2 boss. Gardien du cœur : au tout dernier étage d'un labyrinthe, qui meurt avec lui", "Boss: only in the boss room, alone on floors 1 to 11, with 1 ordinary monster of the floor on floors 12 to 22, 2 on floors 23 to 33 (a second action); from floor 34 on, 2 bosses. Heart guardian: on the very last floor of a labyrinth, which dies with it"), optional: true),
                    Choice("surprise", [None, FoesSurprised, PartySurprised], new("Qui est pris au dépourvu et perd son premier tour", "Who is caught unawares and loses their first turn"), optional: true),
                ]),
            .. LawActions(l),
            AuctionAction(l),
            .. LifeActions(l),
            .. BondActions(l),
            .. SecretActions(l),
            .. LabyrinthActions(l),
            .. WoundedActions(l),
            .. IsekaiActions(l, context),
            new(Explore, new("Un tronçon d'exploration d'un étage de labyrinthe, une demi-heure : le moteur fait le test, tient la jauge de l'étage et dit ce qui arrive (rencontre, coffre, piège, salle calme, salle du boss, plus rarement des gens). Seulement là où la scène ne prévoit ni test ni combat ; jamais un request_check en plus.",
                    "One stretch of exploring a labyrinth's floor, half an hour: the engine rolls the check, keeps the floor's track and says what happens (encounter, chest, trap, calm room, boss room, more rarely people). Only where the scene plans neither check nor fight; never a request_check besides."),
                [Number("floor", MonsterStats.MinimumLevel, MonsterStats.DeepestFloor, new("L'étage où l'on est", "The floor the party is on"))], CompanionsMayAct: true),
            new(Hunt, new("Une demi-journée de chasse sur un étage déjà exploré en entier, loin sous le niveau du groupe, sans jouer chaque combat (deux par jour au plus). Le moteur donne PX et butin.",
                    "Half a day of hunting on a floor already explored in full, far below the party's level, without playing each fight (two a day at most). The engine gives XP and loot."),
                [
                    Number("floor", MonsterStats.MinimumLevel, MonsterStats.DeepestFloor, new("L'étage où l'on est", "The floor the party is on")),
                    Choice("monster", monsters.Select(m => m.Name), new("L'espèce de cet étage", "The species of that floor")),
                ], CompanionsMayAct: true),
            new(GiveItem, new("Le personnage obtient un objet (remis, trouvé et pris). Nom du catalogue de préférence ; un objet de l'histoire est accepté sous son nom.", "The character gets an item (handed over, found and taken). A catalog name when there is one; a story item is accepted under its name."),
                [Text("item", new("L'objet", "The item")), Number("quantity", 1, 99, new("Combien", "How many"), optional: true)], GrantsItem: true, CompanionsMayAct: true),
            new(TakeItem, new("Un objet quitte vraiment le personnage (donné, perdu, consommé).", "An item really leaves the character (given, lost, used up)."),
                [Text("item", new("L'objet", "The item")), Number("quantity", 1, 99, new("Combien", "How many"), optional: true)], CompanionsMayAct: true),
            new(GiveMoney, new("Le personnage reçoit de l'argent.", "The character receives money."), [Number("amount", 1, 1_000_000, new("Combien", "How much")), Choice("currency", Currencies.Select(c => c.Name), new("La monnaie", "The coin"))]),
            new(TakeMoney, new("Le personnage paie ou perd de l'argent.", "The character pays or loses money."), [Number("amount", 1, 1_000_000, new("Combien", "How much")), Choice("currency", Currencies.Select(c => c.Name), new("La monnaie", "The coin"))]),
            new(AwardXp, new("PX d'un exploit ou d'une quête, à partager par le groupe : 50 × le niveau de la tâche. Pas pour un combat (le moteur les donne).", "XP of a feat or a quest, shared by the party: 50 × the level of the task. Not for a fight (the engine gives them)."),
                [Number("amount", 1, 100_000, new("PX au total", "XP in all")), reason], PlannedOnly: true),
            new(Rest, new("Tout le groupe se repose au calme. Pause : une heure, deux par jour au plus ; nuit à l'abri avec un repas : tout revient ; nuit à la dure : la moitié. Une nuit commencée à midi ou après finit le lendemain matin ; commencée le matin, elle dure 8 heures et finit dans la journée.", "The whole party rests in peace. Pause: one hour, two a day at most; night in shelter with a meal: everything comes back; rough night: half. A night begun at noon or later ends the next morning; begun in the morning, it lasts 8 hours and ends that same day."),
                [Choice("kind", Enum.GetValues<RestKind>().Select(RestName), new("Le repos", "The rest"))], Peaceful: true),
            new(UseItem, new("Un médicament est utilisé hors combat (le moteur le retire et applique l'effet).", "A medicine is used outside a fight (the engine removes it and applies its effect)."),
                [Choice("item", catalog.Items.Where(i => i.Kind == ItemKind.Medicine).Select(i => i.Name), new("Le médicament", "The medicine")), Text("target", new("Qui le reçoit (nom d'un membre du groupe)", "Who receives it (name of a party member)"), optional: true)], Declared: true, CompanionsMayAct: true),
            new(MakeRemedy, new("Un Herboriste change des plantes qu'il a sur lui en médicaments (2 PM par dose, le moteur fait l'échange).", "An Herbalist turns plants they carry into medicines (2 MP per dose, the engine makes the exchange)."),
                [Choice("plant", catalog.Items.Where(i => i.Remedy is not null).Select(i => i.Name), new("La plante", "The plant")), Number("quantity", 1, 20, new("Combien de doses", "How many doses"), optional: true)], Declared: true, CompanionsMayAct: true),
            new(IdentifyCard, new("À l'autel d'une guilde : l'autel nomme une carte de monstre vierge que le personnage possède (le moteur prélève 10 de cuivre).", "At a guild's altar: the altar names a blank monster card the character has (the engine takes 10 copper)."),
                [], CompanionsMayAct: true),
            new(FuseCard, new("Fusion de carte : un Forgeron fond une carte de monstre dans une pièce d'équipement du personnage. Le moteur décide : l'objet gagne un pouvoir, ou retombe en matériaux et la carte est perdue. Seulement si le joueur l'a clairement demandé.",
                    "Card Fusion: a Blacksmith melts a monster card into a piece of equipment of the character. The engine decides: the item gains a power, or falls back into raw materials and the card is lost. Only when the player clearly asked for it."),
                [
                    Text("item", new("La pièce d'équipement", "The piece of equipment")), Text("card", new("La carte, de son nom complet", "The card, by its full name")),
                    Choice("kobold", [No, Yes], new("Oui : une carte de Kobold fondue avec elle, pour un effet plus fort", "Yes: a Kobold card fused with it, for a stronger effect"), optional: true),
                    Choice("smith", [HiredSmith, MemberSmith], new("Qui fait la fusion : un Forgeron présent dans la scène (le moteur prélève 10 d'argent, jamais rendus) ou un Forgeron du groupe (6 PM)", "Who makes the fusion: a Blacksmith present in the scene (the engine takes 10 silver, never given back) or a Blacksmith of the party (6 MP)")),
                ], CompanionsMayAct: true),
            new(ForgeItem, new("Un Forgeron du groupe change des matériaux qu'il a sur lui en une pièce d'équipement (4 PM, le moteur fait l'échange).", "A Blacksmith of the party turns materials they carry into a piece of equipment (4 MP, the engine makes the exchange)."),
                [Choice("item", pieces.Select(i => i.Name), new("La pièce", "The piece"))], Declared: true, CompanionsMayAct: true),
            new(Heal, new("Un PNJ soigne un membre du groupe (temple, herboriste) ; met fin au poison.", "An NPC tends a party member (temple, herbalist); ends the poison."),
                [Number("hp", 0, 500, new("PV rendus", "HP given back")), Text("target", new("Qui est soigné", "Who is tended"), optional: true)]),
            new(Hazard, new("Un danger hors combat : piège, chute, poison. Le moteur lance le test et les dégâts ; ne demande pas de request_check en plus.", "A danger outside a fight: trap, fall, poison. The engine rolls the check and the damage; do not add a request_check."),
                [
                    Text("damage", new("Dés de dégâts : « 1d6 » léger, « 2d6 » sérieux, « 4d6 » mortel pour un débutant ; « 0 » : aucun", "Damage dice: \"1d6\" light, \"2d6\" serious, \"4d6\" deadly for a beginner; \"0\": none")),
                    Choice("resist", [None, .. stats], new("L'attribut du test qui divise les dégâts par deux et évite l'état", "The attribute of the check that halves the damage and avoids the condition")),
                    Choice("difficulty", difficulties, new("Sa difficulté", "Its difficulty"), optional: true),
                    Choice("condition", [None, Poisoned], new("L'état subi", "The condition suffered"), optional: true),
                    reason,
                ], CompanionsMayAct: true),
            new(RecordDeed, new("Note en silence ce que le personnage vient de faire pour la première fois (les plaisirs de la vie : chaque fois). N'en parle pas au joueur.", "Silently notes what the character just did for the first time (the pleasures of life: every time). Do not mention it to the player."),
                [Choice("deed", Deeds.ByGm.Select(d => d.Name), new("Ce qu'il a fait", "What they did"))], CompanionsMayAct: true),
            new(ChangeJob, new("À l'autel d'une guilde : le personnage touche l'autel pour prendre la classe de cette guilde, et d'elle seule. Le moteur prélève l'offrande (50 d'argent) et dit si l'autel répond.", "At a guild's altar: the character touches the altar to take the job of that guild, and no other. The engine takes the fee (50 silver) and says whether the altar answers."),
                [
                    Choice("job", Altars.Select(id => catalog.Job(id).Name), new("La classe de la guilde", "The guild's job")),
                    Choice("warned", [Yes, No], new("« oui » seulement si le joueur a déjà entendu dans l'histoire qu'une classe nouvelle fait repartir débutant, et le veut quand même", "\"yes\" only if the player already heard in the story that a new job means starting over as a beginner, and still wants it")),
                ], CompanionsMayAct: true),
            new(SellManaStone, new("À la guilde des Explorateurs : la pierre de mana est vendue selon sa couleur et remplacée par une noire. Un personnage qui n'en a pas en achète une noire (10 de cuivre).", "At the Explorers' guild: the mana stone is sold by its color and replaced with a black one. A character without one buys a black one (10 copper)."), []),
        ];
    }

    public IReadOnlyList<GmDecision> Decisions(Language l) =>
    [
        new("rest", l.Pick(
                "Champ « rest » (après les actions) : le repos que le groupe prend au calme dans ta narration, même annoncé en passant ; sinon « aucun ». Jamais un test pour un repos.",
                "\"rest\" field (after the actions): the rest the party takes in peace in your narration, even mentioned in passing; otherwise \"none\". Never a check for a rest."),
            [
                new(None[l], null),
                .. Enum.GetValues<RestKind>().Select(k => new GmDecisionChoice(RestName(k)[l], GmAction.Create(Rest, new { kind = RestName(k)[l] }))),
            ]),
    ];

    // ───── Reading actions ─────

    /// <summary>A check asked by the GM or planned by an adventure.</summary>
    public sealed record CheckRequest(Stat Stat, FieldDefinition? Field, int Difficulty, RollBias Bias)
    {
        /// <summary>Reads the action; returns what is wrong, or null.</summary>
        public static LocalizedText? Parse(GmAction action, out CheckRequest? request)
        {
            request = null;
            if (Terms.ParseStat(action.GetText("attribute")) is not { } stat)
                return new($"Attribut inconnu : « {action.GetText("attribute")} ».", $"Unknown attribute: \"{action.GetText("attribute")}\".");
            var fieldText = action.GetText("field");
            var field = Catalog.Instance.FindField(fieldText);
            if (field is null && fieldText is not null && !Terms.Same(fieldText, None))
                return new($"Domaine inconnu : « {fieldText} ».", $"Unknown field: \"{fieldText}\".");
            if (ParseDifficulty(action) is not { } difficulty)
                return new($"Difficulté inconnue : « {action.GetText("difficulty")} ».", $"Unknown difficulty: \"{action.GetText("difficulty")}\".");
            var mode = action.GetText("mode");
            var bias = Terms.Same(mode, Terms.Favorable) ? RollBias.Favorable : Terms.Same(mode, Terms.Unfavorable) ? RollBias.Unfavorable : RollBias.Normal;
            if (bias == RollBias.Normal && mode is not null && !Terms.Same(mode, Terms.Normal))
                return new($"Mode inconnu : « {mode} ».", $"Unknown mode: \"{mode}\".");
            request = new CheckRequest(stat, field, difficulty, bias);
            return null;
        }

        public LocalizedText Describe() => LocalizedText.Create(l => Terms.Name(Stat)[l] + (Field is null ? "" : $" ({Field.Name[l]})")
            + $", {Terms.Difficulties.First(d => d.Value == Difficulty).Name[l]} {Difficulty}" + (Bias == RollBias.Normal ? "" : $", {(Bias == RollBias.Favorable ? Terms.Favorable : Terms.Unfavorable)[l]}"));
    }

    private static int? ParseDifficulty(GmAction action) => Terms.Difficulties.Where(d => Terms.Same(action.GetText("difficulty"), d.Name)).Select(d => (int?)d.Value).FirstOrDefault();

    /// <summary>A danger outside a fight.</summary>
    /// <param name="Damage">Dice; null: none.</param>
    /// <param name="Stat">The check that halves it; null: none.</param>
    public sealed record HazardRequest(string? Damage, Stat? Stat, int Difficulty, bool Poison)
    {
        public static LocalizedText? Parse(GmAction action, out HazardRequest? request)
        {
            request = null;
            var damage = action.GetText("damage");
            if (damage is "0")
                damage = null;
            else if (!DiceExtensions.TryParseDice(damage, out _, out _, out _))
                return new($"Dés de dégâts invalides : « {damage} ».", $"Invalid damage dice: \"{damage}\".");
            var resist = action.GetText("resist");
            var stat = Terms.ParseStat(resist);
            if (stat is null && resist is not null && !Terms.Same(resist, None))
                return new($"Attribut inconnu : « {resist} ».", $"Unknown attribute: \"{resist}\".");
            if (action.GetText("difficulty") is not null && ParseDifficulty(action) is null)
                return new($"Difficulté inconnue : « {action.GetText("difficulty")} ».", $"Unknown difficulty: \"{action.GetText("difficulty")}\".");
            var condition = action.GetText("condition");
            bool poison = Terms.Same(condition, Poisoned);
            if (!poison && condition is not null && !Terms.Same(condition, None))
                return new($"État inconnu : « {condition} ».", $"Unknown condition: \"{condition}\".");
            if (damage is null && !poison)
                return new("Un danger fait des dégâts ou donne un état.", "A danger deals damage or gives a condition.");
            request = new HazardRequest(damage, stat, ParseDifficulty(action) ?? 13, poison);
            return null;
        }

        public LocalizedText Describe() => LocalizedText.Create(l => l.Pick("Danger", "Danger") + (Damage is null ? "" : $" {Damage}") + (Poison ? $" ({Poisoned[l]})" : "")
            + (Stat is { } s ? $", {Terms.Name(s)[l]} {Terms.Difficulties.First(d => d.Value == Difficulty).Name[l]} {Difficulty}" : ""));
    }

    public static long? ParseMoney(GmAction action)
    {
        var currency = Currencies.FirstOrDefault(c => Terms.Same(action.GetText("currency"), c.Name));
        return currency.Name is null || action.GetInt("amount") is not (>= 1 and <= 1_000_000) ? null : (long)action.GetInt("amount")!.Value * currency.Copper;
    }

    public static string? ParseDeed(GmAction action) => Deeds.ByGm.FirstOrDefault(d => d.Id == action.GetText("deed") || Terms.Same(action.GetText("deed"), d.Name)).Id;

    public static RestKind? ParseRest(string? kind) => Enum.GetValues<RestKind>().Where(k => Terms.Same(kind, RestName(k))).Select(k => (RestKind?)k).FirstOrDefault();

    public static Surprised? ParseSurprise(string? text) => Terms.Same(text, FoesSurprised) || Terms.Same(text, FormerFoesSurprised) ? Surprised.Foes
        : Terms.Same(text, PartySurprised) || Terms.Same(text, FormerPartySurprised) ? Surprised.Character : null;

    /// <summary>
    /// The values of "surprise" in the answers of older games. "the party" was read as whoever springs the surprise: Claude Haiku had a party
    /// that attacked first lose its first turn.
    /// </summary>
    private static readonly LocalizedText FormerFoesSurprised = new("les monstres", "the monsters"), FormerPartySurprised = new("le groupe", "the party");

    private static LocalizedText? TooManyBosses(int floor, int count, bool boss, bool guardian) => !boss || count <= (guardian ? 1 : MonsterStats.MaximumBosses(floor)) ? null
        : guardian ? new("Un labyrinthe n'a qu'un gardien du cœur.", "A labyrinth has one heart guardian only.")
        : MonsterStats.MaximumBosses(floor) == 1 ? new("Un seul boss par salle.", "One boss per room.") : new("Deux boss au plus par salle.", "Two bosses per room at most.");

    public static LocalizedText? ValidateFight(GmAction action)
    {
        if (action.Type == FightPeople)
            return ValidatePeople(action);
        if (Catalog.Instance.FindMonster(action.GetText("monster")) is null)
            return new($"Monstre inconnu : « {action.GetText("monster")} ».", $"Unknown monster: \"{action.GetText("monster")}\".");
        if (action.GetInt("level") is not (>= MonsterStats.MinimumLevel and <= MonsterStats.DeepestFloor))
            return new($"« level » : l'étage, de 1 à {MonsterStats.DeepestFloor}.", $"\"level\": the floor, from 1 to {MonsterStats.DeepestFloor}.");
        if (Catalog.Instance.FindMonster(action.GetText("monster")) is { } species && !Catalog.Walks(species, action.GetInt("level")!.Value, IsBossKind(action.GetText("kind"))))
            return LocalizedText.Create(l => l.Pick($"{species.Name[l]} : étages {species.FirstFloor} à {species.LastFloor}, puis 33 plus bas (niveau 1 hors d'un labyrinthe).", $"{species.Name[l]}: floors {species.FirstFloor} to {species.LastFloor}, then 33 deeper (level 1 outside a labyrinth)."));
        if (action.GetInt("count") is not >= 1)
            return new("« count » : 1 au moins.", "\"count\": at least 1.");
        if (action.GetInt("count") > MonsterStats.MaximumInFight(action.GetInt("level")!.Value))
            return TooMany(action.GetInt("level")!.Value);
        return TooManyBosses(action.GetInt("level")!.Value, action.GetInt("count")!.Value, IsBossKind(action.GetText("kind")), Terms.Same(action.GetText("kind"), HeartGuardian));
    }

    public static FoeGroup ParseFoes(GmAction action) => action.Type == FightPeople
        ? new(new PersonFoe(Catalog.Instance.FindJob(action.GetText("job"))!, action.GetInt("level")!.Value), action.GetInt("count")!.Value, action.GetText("name")) : new(
        new MonsterStats(Catalog.Instance.FindMonster(action.GetText("monster"))!, action.GetInt("level")!.Value, IsBossKind(action.GetText("kind")), Terms.Same(action.GetText("kind"), HeartGuardian)),
        action.GetInt("count")!.Value, action.GetText("name"));

    public static LocalizedText DescribeFight(GmAction action)
    {
        var group = ParseFoes(action);
        return LocalizedText.Create(l => l.Pick("Combat : ", "Fight: ") + $"{group.Count} × {group.Npc ?? group.Foe.Name[l]}");
    }

    public GmAction? FoeAction(AdventureFoe foe, Language l, string? name = null, Surprised? surprise = null)
    {
        if (Catalog.Instance.FindCreature(foe.Creature) is PersonFoe person)
            return PeopleAction(person, Math.Min(foe.Count, PersonFoe.MaximumInFight), name, surprise switch { Surprised.Foes => FoesSurprised, Surprised.Character => PartySurprised, _ => None }, l);
        if (Catalog.Instance.FindCreature(foe.Creature) is not MonsterStats monster)
            return null;
        var (species, kind) = (monster.Species.Name[l], KindName(monster)[l]);
        var who = (surprise switch { Surprised.Foes => FoesSurprised, Surprised.Character => PartySurprised, _ => None })[l];
        return name is null ? GmAction.Create(StartCombat, new { monster = species, level = monster.Level, count = Math.Min(foe.Count, MonsterStats.MaximumInFight(monster.Level)), kind, surprise = who })
            : GmAction.Create(StartCombat, new { monster = species, level = monster.Level, count = 1, kind, surprise = who, name });
    }
}
