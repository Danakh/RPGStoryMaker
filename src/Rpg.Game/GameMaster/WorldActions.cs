using System.Text.Json.Nodes;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.GameMaster;

/// <summary>The player character and the game's language, for the world actions that move items between it and a place.</summary>
public sealed record ItemHolder(IPlayerCharacter Character, Language Language);

/// <summary>Generic GM actions, available in every rule system: world state (places, NPCs, quests, facts) and story structure.</summary>
public static class WorldActions
{
    public const string ChangeLocation = "change_location";
    public const string CreateNpc = "create_npc";
    public const string UpdateNpc = "update_npc";
    public const string UpdateQuest = "update_quest";
    public const string RecordFact = "record_fact";
    public const string EndScene = "end_scene";
    public const string EndChapter = "end_chapter";
    public const string UpdateLocation = "update_location";
    public const string NpcTold = "npc_told";
    public const string NpcLearns = "npc_learns";
    public const string NpcRelation = "npc_relation";
    public const string CreateLocation = "create_location";
    public const string LinkLocations = "link_locations";
    public const string Travel = "travel";
    public const string NpcFollow = "npc_follow";
    public const string LeaveItem = "leave_item";
    public const string PickUpItem = "pick_up_item";

    public static IReadOnlySet<string> Types { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        ChangeLocation, CreateNpc, UpdateNpc, UpdateQuest, RecordFact, EndScene, EndChapter, UpdateLocation, NpcTold, NpcLearns, NpcRelation, CreateLocation, LinkLocations, Travel,
        NpcFollow, LeaveItem, PickUpItem,
    };

    /// <summary>Most entries of what an NPC told the character shown to the GM (the latest ones).</summary>
    public const int MaxToldShown = 8;

    private static readonly (bool Destroyed, LocalizedText Label)[] LocationStates =
    [
        (false, new("intact", "intact")),
        (true, new("détruit", "destroyed")),
    ];

    public static LocalizedText DestroyedLabel => LocationStates[1].Label;

    private static readonly (NpcAttitude Value, LocalizedText Label)[] Attitudes =
    [
        (NpcAttitude.Friendly, new("amical", "friendly")),
        (NpcAttitude.Indifferent, new("indifférent", "indifferent")),
        (NpcAttitude.Hostile, new("hostile", "hostile")),
    ];

    private static readonly LocalizedText Unchanged = new("inchangée", "unchanged");

    private static readonly LocalizedText UnchangedStatus = new("inchangé", "unchanged");

    private static readonly (NpcStatus Value, LocalizedText Label)[] NpcStatuses =
    [
        (NpcStatus.Alive, new("vivant", "alive")),
        (NpcStatus.Dead, new("mort", "dead")),
        (NpcStatus.Missing, new("disparu", "missing")),
    ];

    public static LocalizedText Label(NpcStatus status) => NpcStatuses.First(s => s.Value == status).Label;

    private static readonly (QuestStatus Value, LocalizedText Label)[] Statuses =
    [
        (QuestStatus.Active, new("en cours", "active")),
        (QuestStatus.Completed, new("accomplie", "completed")),
        (QuestStatus.Failed, new("échouée", "failed")),
    ];

    private static readonly (bool Following, LocalizedText Label)[] PartyMoves =
    [
        (true, new("rejoint le personnage", "joins the character")),
        (false, new("quitte le personnage", "leaves the character")),
    ];

    public static LocalizedText Label(NpcAttitude attitude) => Attitudes.First(a => a.Value == attitude).Label;

    public static LocalizedText Label(QuestStatus status) => Statuses.First(s => s.Value == status).Label;

    /// <summary>The pace a travel action names (<see cref="PaceParameter"/>): the first of <paramref name="paces"/> when it names none, null when unknown.</summary>
    public static TravelPace? PaceOf(GmAction action, IReadOnlyList<TravelPace> paces) =>
        action.GetText(PaceParameter) is not { } pace ? paces[0]
            : paces.FirstOrDefault(p => WorldState.SameName(p.Name.French, pace) || WorldState.SameName(p.Name.English, pace) || WorldState.SameName(p.Id, pace));

    /// <summary>The same travel action toward another place (a journey stopped on the way).</summary>
    public static GmAction TravelTo(GmAction action, string place)
    {
        var arguments = System.Text.Json.Nodes.JsonNode.Parse(action.Arguments.GetRawText())!.AsObject();
        arguments["to"] = place;
        return new GmAction(action.Type, System.Text.Json.JsonSerializer.SerializeToElement(arguments));
    }

    /// <summary>The duration an end_scene or end_chapter gives, in minutes (<see cref="GameTime.Parse"/>); null when it gives none.</summary>
    public static int? DurationOf(GmAction? action) => action is null ? null : GameTime.Parse(action.GetText(DurationParameter));

    /// <summary>Parameter of travel naming the pace (<see cref="IGameRules.TravelPaces"/>), offered when the system has several.</summary>
    public const string PaceParameter = "pace";

    /// <summary>Parameter of end_scene and end_chapter: how long the scene lasted, in words ("2 heures"), or "".</summary>
    public const string DurationParameter = "duration";

    /// <summary>Parameter of change_location and create_location naming the land of a new place (<see cref="IGameRules.Terrains"/>), offered when the system has terrains.</summary>
    public const string TerrainParameter = "terrain";

    /// <summary>The value of <see cref="TerrainParameter"/> for no terrain (indoors, a place whose land does not matter).</summary>
    private static readonly LocalizedText NoTerrain = new("aucun", "none");

    /// <summary>
    /// Parameter of change_location and create_location in free play: the name of the settlement the place is, or is in. The engine
    /// never guesses it from a name or a description; quests are offered in settlements (<see cref="Engine.QuestDirector"/>).
    /// </summary>
    public const string SettlementParameter = "settlement";

    /// <summary>The value of <see cref="SettlementParameter"/> for a place in the wilds: said in words, an empty text also being what a model answers for a town it has not named.</summary>
    private static readonly LocalizedText NoSettlement = new("hors localité", "outside");

    /// <summary>
    /// Makes <paramref name="place"/> the settlement the action names, or puts it inside: a known one, else a new one. The content's
    /// places, and those already inside something, stay as they are.
    /// </summary>
    private static void Settle(GmAction action, Location place, WorldState world)
    {
        if (action.GetText(SettlementParameter) is not { } name || WorldState.SameName(name, NoSettlement.French) || WorldState.SameName(name, NoSettlement.English)
            || place.SourceId is not null || place.Kind == Settings.LocationKind.Settlement)
            return;
        if (WorldState.SameName(name, place.Name))
        {
            place.Kind = Settings.LocationKind.Settlement;
            return;
        }
        if (place.ParentId is not null)
            return;
        var home = world.FindLocationLoosely(name);
        if (home is null)
        {
            // Its description comes when the character goes to it.
            home = new Location { Id = WorldState.NewId(name, world.Locations.Select(l => l.Id)), Name = name, Description = "", Visited = place.Visited, Known = true };
            world.Locations.Add(home);
        }
        if (home == place || world.Ancestors(home).Contains(place))
            return;
        if (home is { SourceId: null, Kind: Settings.LocationKind.Other, ParentId: null })
            home.Kind = Settings.LocationKind.Settlement;
        place.ParentId = home.Id;
    }

    /// <summary>
    /// Parameter of change_location, create_location and link_locations: the duration of the way, in words ("deux jours de
    /// marche"), or "". On change_location it counts only when no known way leads there (<see cref="LeapTravel"/>).
    /// </summary>
    public const string TravelParameter = "travel";

    /// <summary>
    /// The way a change_location makes when no known way leads to the place (a new place, or a known one with no
    /// <see cref="WorldState.Route"/>): its duration in words, which the engine counts as a journey; null when the move is
    /// along a known way, gives no duration, or there is no current place.
    /// </summary>
    public static string? LeapTravel(GmAction action, WorldState world)
    {
        if (action.Type != ChangeLocation || action.GetText(TravelParameter) is not { } travel || world.CurrentLocation is not { } here
            || action.GetText("location") is not { } name)
            return null;
        return Destination(action, world) is { } target && (target == here || world.Route(here, target) is not null) ? null : travel;
    }

    /// <summary>
    /// The known place a change_location leads to, null for a new place. Without a description, a known place's name dressed
    /// up counts (<see cref="WorldState.FindLocationLoosely"/>): Qwen4 35B A3B was asked about 20 times in its 12-class pass to
    /// describe as a new place "Harvest Temple" (for "The Harvest Temple") or "Crypt of Melissa — The sealed crypt…".
    /// </summary>
    public static Location? Destination(GmAction action, WorldState world) => action.GetText("location") is not { } name ? null
        : action.GetText("description") is null ? world.FindLocationLoosely(name) : world.FindLocation(name);

    /// <summary>
    /// The terrain a change_location or create_location names (<see cref="TerrainParameter"/>): its id; null when missing,
    /// "none" or the system has no terrains. <paramref name="known"/> is false when the value names no terrain.
    /// </summary>
    public static string? TerrainOf(GmAction action, IReadOnlyList<Terrain>? terrains, out bool known)
    {
        known = true;
        if (terrains is not { Count: > 0 } || action.GetText(TerrainParameter) is not { } text || WorldState.SameName(text, NoTerrain.French)
            || WorldState.SameName(text, NoTerrain.English))
            return null;
        var terrain = terrains.FirstOrDefault(t => WorldState.SameName(t.Name.French, text) || WorldState.SameName(t.Name.English, text) || WorldState.SameName(t.Id, text));
        known = terrain is not null;
        return terrain?.Id;
    }

    private static LocalizedText? ValidateTerrain(GmAction action, IReadOnlyList<Terrain>? terrains)
    {
        TerrainOf(action, terrains, out var known);
        return known ? null : LocalizedText.Create(l => l.Pick($"milieu inconnu « {action.GetString(TerrainParameter)} » : ", $"unknown terrain \"{action.GetString(TerrainParameter)}\": ")
            + string.Join(", ", terrains!.Select(t => t.Name[l]).Append(NoTerrain[l])));
    }

    /// <param name="paces">The system's travel paces (<see cref="IGameRules.TravelPaces"/>): with several, travel takes a pace.</param>
    /// <param name="terrains">The system's terrains (<see cref="IGameRules.Terrains"/>): with some, a new place takes one.</param>
    /// <param name="settlements">The GM says which settlement a place is, or is in (<see cref="SettlementParameter"/>).</param>
    public static IReadOnlyList<GmActionDefinition> Definitions(Language l, IReadOnlyList<TravelPace>? paces = null, IReadOnlyList<Terrain>? terrains = null, bool settlements = false, bool writtenQuests = false)
    {
        GmActionParameter[] settlement = !settlements ? [] :
        [
            new(SettlementParameter, GmSchema.String(), new(
                $"nom propre de la localité (ville, village, hameau) où se trouve le lieu, ou son propre nom s'il en est une ; elle n'a pas encore de nom : invente-le ; « {NoSettlement.French} » : en pleine nature, loin de tout",
                $"proper name of the settlement (city, village, hamlet) the place is in, or its own name if it is one; it has no name yet: invent one; \"{NoSettlement.English}\": in the wilds, far from any")),
        ];
        GmActionParameter[] terrain = terrains is { Count: > 0 }
            ?
            [
                new(TerrainParameter, GmSchema.Enum([.. terrains.Select(t => t.Name[l]), NoTerrain[l]]), new(
                    "milieu du lieu s'il est nouveau (le moteur en tire les rencontres en route et la lumière du jour) ; aucun : intérieur, ou lieu déjà connu",
                    "the land of the place if it is new (the engine draws encounters on the way and daylight from it); none: indoors, or a place already known")),
            ]
            : [];
        GmActionParameter[] linkTerrain = terrains is { Count: > 0 }
            ?
            [
                new(TerrainParameter, GmSchema.Enum([.. terrains.Select(t => t.Name[l]), NoTerrain[l]]), new(
                    "milieu que traverse le chemin (le moteur en tire les rencontres en route) ; aucun : celui du lieu atteint",
                    "the land the way crosses (the engine draws encounters on the way from it); none: that of the place reached")),
            ]
            : [];
        var attitudes = Attitudes.Select(a => a.Label[l]).ToList();
        paces ??= [TravelPace.Normal];
        IReadOnlyList<GmActionParameter> travelParameters = paces.Count > 1
            ?
            [
                new("to", GmSchema.String(), new("nom exact du lieu de destination", "exact name of the destination")),
                new(PaceParameter, GmSchema.Enum(paces.Select(p => p.Name[l])), LocalizedText.Create(k => k.Pick("allure de voyage : ", "travel pace: ")
                    + string.Join(k.Pick(" ; ", "; "), paces.Select(p => p.Effect[k].Length > 0 ? $"{p.Name[k]} ({p.Effect[k].TrimEnd('.')})" : p.Name[k])))),
            ]
            : [new("to", GmSchema.String(), new("nom exact du lieu de destination", "exact name of the destination"))];
        var duration = new GmActionParameter(DurationParameter, GmSchema.String(), new(
            "temps qu'a duré la scène (« 20 minutes », « 2 heures », « une journée ») — le moteur fait avancer l'heure ; \"\" : une heure",
            "how long the scene lasted (\"20 minutes\", \"2 hours\", \"a day\") — the engine moves the clock; \"\": an hour"));
        return
        [
            new(ChangeLocation, new("Le personnage arrive dans un lieu (nouveau ou déjà connu).", "The character arrives at a place (new or already known)."),
            [
                new("location", GmSchema.String(), new("nom du lieu", "name of the place")),
                new("description", GmSchema.String(), new("description courte si le lieu est nouveau, sinon \"\"", "short description if the place is new, otherwise \"\"")),
                new("light", LightSchema(l), new("lumière qui y règne maintenant (ténèbres : grotte, crypte, nuit sans lune ; inchangée pour un lieu connu)", "the light there now (darkness: cave, crypt, moonless night; unchanged for a known place)")),
                .. terrain,
                .. settlement,
                new(TravelParameter, GmSchema.String(), new(
                    "durée du trajet depuis le lieu quitté quand aucun chemin connu n'y mène (« trois jours de marche ») — le moteur compte le voyage ; \"\" : tout près, ou chemin connu",
                    "how long the way from the place left takes when no known way leads there (\"three days on foot\") — the engine counts the journey; \"\": close by, or a known way")),
            ]),
            new(CreateNpc, new("Un nouveau personnage non-joueur (PNJ) apparaît.", "A new nonplayer character (NPC) appears."),
            [
                new("name", GmSchema.String(), new("nom du PNJ", "NPC name")),
                new("description", GmSchema.String(), new("apparence, rôle, ce qui le motive", "appearance, role, motivation")),
                new("attitude", GmSchema.Enum(attitudes), new("attitude envers le personnage", "attitude toward the character")),
            ]),
            new(UpdateNpc, new("Un PNJ connu change d'attitude, meurt, disparaît, ou on apprend quelque chose sur lui.", "A known NPC changes attitude, dies, goes missing, or something is learned about them."),
            [
                new("name", GmSchema.String(), new("nom exact du PNJ", "exact NPC name")),
                new("attitude", GmSchema.Enum([.. attitudes, Unchanged[l]]), new("nouvelle attitude", "new attitude")),
                new("status", GmSchema.Enum([.. NpcStatuses.Select(s => s.Label[l]), UnchangedStatus[l]]), new("vivant, mort ou disparu", "alive, dead or missing")),
                new("note", GmSchema.String(), new("information nouvelle, ou \"\"", "new information, or \"\"")),
            ]),
            new(NpcTold, new("Un PNJ révèle au personnage une information qui compte pour la suite (indice, promesse, mensonge, rumeur) : il s'en souviendra.", "An NPC tells the character something that matters later (clue, promise, lie, rumor): they will remember it."),
            [
                new("name", GmSchema.String(), new("nom exact du PNJ", "exact NPC name")),
                new("info", GmSchema.String(), new("ce qu'il a dit, en une phrase", "what they said, in one sentence")),
            ]),
            new(NpcLearns, new("Un PNJ apprend quelque chose (ce que le personnage lui confie, ce qu'il voit) : il pourra en parler ou agir en conséquence. Ce qui lui arrive à lui (blessé, malade…) va dans la note d'update_npc.", "An NPC learns something (what the character confides, what they witness): they may talk about it or act on it. What happens to them (hurt, ill…) goes in the note of update_npc."),
            [
                new("name", GmSchema.String(), new("nom exact du PNJ", "exact NPC name")),
                new("info", GmSchema.String(), new("ce qu'il a appris, en une phrase qui se comprend seule : nomme les personnes, pas « il » ni « elle »", "what they learned, in one sentence that stands on its own: name the people, not \"he\" or \"she\"")),
            ]),
            new(NpcRelation, new("Établit ou change le lien entre deux PNJ connus (parenté, amitié, rivalité, dette…).", "Sets or changes the link between two known NPCs (kinship, friendship, rivalry, debt…)."),
            [
                new("name", GmSchema.String(), new("nom exact du PNJ", "exact NPC name")),
                new("other", GmSchema.String(), new("nom exact de l'autre PNJ", "exact name of the other NPC")),
                new("relation", GmSchema.String(), new("ce que l'autre est pour lui (« son frère », « lui doit de l'argent »)", "what the other is to them (\"her brother\", \"owes him money\")")),
            ]),
            new(NpcFollow, new("Un PNJ se met à accompagner le personnage (il le suivra partout), ou le quitte (il reste dans le lieu actuel : renvoyé, laissé là, parti de son côté).",
                "An NPC starts going along with the character (they will follow everywhere), or leaves them (they stay at the current place: sent away, left behind, gone their own way)."),
            [
                new("name", GmSchema.String(), new("nom exact du PNJ", "exact NPC name")),
                new("party", GmSchema.Enum(PartyMoves.Select(m => m.Label[l])), new("il rejoint ou quitte le personnage", "they join or leave the character")),
            ]),
            new(LeaveItem, new("Le personnage pose, dépose, replace ou laisse dans le lieu actuel un objet qu'il possède (au sol, sur l'autel, dans un coffre) : le moteur le retire au personnage et le garde dans le lieu.",
                "The character puts down, sets, puts back or leaves at the current place an item they own (on the ground, on the altar, in a chest): the engine takes it from the character and keeps it at the place."),
            [
                new("item", GmSchema.String(), new("nom de l'objet", "item name")),
                new("quantity", GmSchema.Integer(1, 1000), new("nombre", "how many")),
                new("where", GmSchema.String(), new("où exactement (« sur l'autel »), ou \"\"", "where exactly (\"on the altar\"), or \"\"")),
            ], CompanionsMayAct: true),
            new(PickUpItem, new("Le personnage prend un objet de la liste « Objets ici » du lieu actuel.", "The character takes an item of the current place's \"Items here\" list."),
            [
                new("item", GmSchema.String(), new("nom exact de l'objet dans « Objets ici »", "exact name of the item in \"Items here\"")),
                new("quantity", GmSchema.Integer(1, 1000), new("nombre", "how many")),
            ], CompanionsMayAct: true),
            new(UpdateLocation, new("Un lieu connu change (incendie, effondrement, travaux, nouvel occupant, lumière…).", "A known place changes (fire, collapse, works, new occupant, light…)."),
            [
                new("name", GmSchema.String(), new("nom exact du lieu", "exact name of the place")),
                new("description", GmSchema.String(), new("nouvelle description, ou \"\" pour la garder", "new description, or \"\" to keep it")),
                new("state", GmSchema.Enum([.. LocationStates.Select(s => s.Label[l]), UnchangedStatus[l]]), new("intact ou détruit", "intact or destroyed")),
                new("light", LightSchema(l), new("lumière qui y règne désormais (torches allumées, nuit tombée…)", "the light there from now on (torches lit, nightfall…)")),
            ]),
            new(UpdateQuest, writtenQuests
                ? new("Met à jour une quête déjà au journal ; n'en ouvre aucune : le moteur inscrit lui-même celles que le joueur accepte.", "Updates a quest already in the journal; opens none: the engine writes down those the player accepts.")
                : new("Crée une quête ou met à jour une quête existante.", "Creates a quest or updates an existing one."),
            [
                new("title", GmSchema.String(), new("titre de la quête", "quest title")),
                new("status", GmSchema.Enum(Statuses.Select(s => s.Label[l])), new("état de la quête", "quest status")),
                new("note", GmSchema.String(), new("objectif ou progrès, ou \"\"", "objective or progress, or \"\"")),
            ]),
            new(RecordFact, new("Retient un fait important établi par l'histoire (indice, secret, promesse…).", "Records an important fact established by the story (clue, secret, promise…)."),
            [
                new("fact", GmSchema.String(), new("le fait, en une phrase", "the fact, in one sentence")),
                new("about", GmSchema.String(), new("noms exacts des PNJ, lieux ou quêtes connus qu'il concerne, séparés par des virgules, ou \"\"", "exact names of the known NPCs, places or quests it is about, separated by commas, or \"\"")),
            ]),
            new(Travel, new("Le personnage se rend dans un lieu connu éloigné : le moteur trouve l'itinéraire par les chemins connus, compte la durée du voyage (et les nuits en chemin) et te donne les étapes à raconter.",
                "The character goes to a distant known place: the engine finds the way through the known paths, counts how long the journey takes (and the nights on the way) and gives you the stages to narrate."),
                travelParameters),
            new(CreateLocation, new("Ajoute un lieu dont on apprend l'existence, sans que le personnage s'y rende (pour y aller : change_location).", "Adds a place the character learns about, without going there (to go there: change_location)."),
            [
                new("name", GmSchema.String(), new("nom du nouveau lieu", "name of the new place")),
                new("description", GmSchema.String(), new("description courte", "short description")),
                new("inside", GmSchema.String(), new("nom exact du lieu connu qui le contient, ou \"\"", "exact name of the known place containing it, or \"\"")),
                new("near", GmSchema.String(), new("nom exact d'un lieu connu d'où l'on y va, ou \"\"", "exact name of a known place it is reached from, or \"\"")),
                new("travel", GmSchema.String(), new("trajet depuis ce lieu (« une heure à pied »), ou \"\"", "travel from that place (\"an hour on foot\"), or \"\"")),
                .. terrain,
                .. settlement,
            ]),
            new(LinkLocations, new("Indique qu'on peut aller d'un lieu connu à un autre (chemin, route, passage) et en combien de temps.", "States that one can go from a known place to another (path, road, passage) and how long it takes."),
            [
                new("from", GmSchema.String(), new("nom exact du premier lieu", "exact name of the first place")),
                new("to", GmSchema.String(), new("nom exact du second lieu", "exact name of the second place")),
                new("travel", GmSchema.String(), new("trajet (« deux jours à cheval »), ou \"\"", "travel (\"two days on horseback\"), or \"\"")),
                .. linkTerrain,
            ]),
            new(EndScene, new("Termine la scène en cours quand le lieu ou le moment change nettement.", "Ends the current scene when the place or time clearly changes."),
            [
                new("title", GmSchema.String(), new("titre de la scène qui se termine", "title of the scene that ends")),
                duration,
            ]),
            new(EndChapter, new("Termine le chapitre en cours (et la scène) après une étape majeure de l'histoire.", "Ends the current chapter (and scene) after a major milestone of the story."),
            [
                new("title", GmSchema.String(), new("titre du chapitre qui se termine", "title of the chapter that ends")),
                duration,
            ]),
        ];
    }

    /// <param name="character">The player character, for the items it hands over (leave_item); null: not checked.</param>
    /// <param name="terrains">The system's terrains, for the land of a new place (<see cref="TerrainParameter"/>); null: ignored.</param>
    public static LocalizedText? Validate(GmAction action, WorldState world, IPlayerCharacter? character = null, IReadOnlyList<Terrain>? terrains = null)
    {
        switch (action.Type)
        {
            case ChangeLocation:
                if (action.GetText("location") is not { } location)
                    return Missing("location");
                if (Destination(action, world) is null && action.GetText("description") is null)
                    return new($"« {location} » est un lieu nouveau : donne sa description.", $"\"{location}\" is a new place: give its description.");
                return ValidateLight(action) ?? ValidateTerrain(action, terrains);

            case CreateNpc:
                if (action.GetText("name") is not { } name)
                    return Missing("name");
                if (world.FindNpc(name) is { } existing)
                {
                    if (existing.Status == NpcStatus.Dead)
                        return new($"{existing.Name} est mort.", $"{existing.Name} is dead.");
                    // An NPC of the world met for the first time: create_npc introduces them. Already met: small models
                    // "create" the NPCs of each new scene again; taken as an update (attitude, here) rather than a correction.
                    return ParseAttitude(action.GetString("attitude")) is null ? Invalid("attitude", action.GetString("attitude")) : null;
                }
                if (action.GetText("description") is null)
                    return Missing("description");
                return ParseAttitude(action.GetString("attitude")) is null ? Invalid("attitude", action.GetString("attitude")) : null;

            case UpdateNpc:
                if (action.GetText("name") is not { } npcName)
                    return Missing("name");
                if (world.FindNpc(npcName) is null)
                    return new($"PNJ inconnu : « {npcName} ». Utilise create_npc pour un nouveau PNJ, ou le nom exact d'un PNJ connu.",
                        $"Unknown NPC: \"{npcName}\". Use create_npc for a new NPC, or the exact name of a known NPC.");
                var attitude = action.GetString("attitude");
                if (!IsUnchanged(attitude) && ParseAttitude(attitude) is null)
                    return Invalid("attitude", attitude);
                var status = action.GetString("status");
                if (world.FindNpc(npcName) is { Companion: true, Status: NpcStatus.Alive } companionNpc && ParseNpcStatus(status) is { } companionStatus
                    && companionStatus != NpcStatus.Alive)
                    return CompanionStays(companionNpc);
                return status is null || IsUnchanged(status) || ParseNpcStatus(status) is not null ? null : Invalid("status", status);

            case UpdateQuest:
                if (action.GetText("title") is null)
                    return Missing("title");
                return ParseStatus(action.GetString("status")) is null ? Invalid("status", action.GetString("status")) : null;

            case RecordFact:
                return action.GetText("fact") is null ? Missing("fact") : null;

            case CreateLocation:
                if (action.GetText("name") is not { } newPlace)
                    return Missing("name");
                if (world.FindLocation(newPlace) is not null)
                    return new($"Le lieu « {newPlace} » existe déjà.", $"The place \"{newPlace}\" already exists.");
                if (action.GetText("description") is null)
                    return Missing("description");
                foreach (var parameter in new[] { "inside", "near" })
                {
                    if (action.GetText(parameter) is { } other && world.FindLocation(other) is null)
                        return UnknownPlace(other);
                }
                return ValidateTerrain(action, terrains);

            case Travel:
            {
                if (action.GetText("to") is not { } destination)
                    return Missing("to");
                if (world.FindLocation(destination) is not { } target)
                    return new($"Lieu inconnu : « {destination} ». Pour un lieu nouveau, utilise change_location.",
                        $"Unknown place: \"{destination}\". For a new place, use change_location.");
                if (world.CurrentLocation is not { } here)
                    return new("Le lieu actuel n'est pas défini : utilise change_location.", "The current place is not set: use change_location.");
                if (here == target)
                    return new($"Le personnage est déjà à {target.Name}.", $"The character is already at {target.Name}.");
                return world.Route(here, target) is null
                    ? new($"Aucun chemin connu de {here.Name} à {target.Name} : relie-les d'abord (link_locations) ou utilise change_location.",
                        $"No known way from {here.Name} to {target.Name}: link them first (link_locations) or use change_location.")
                    : null;
            }

            case LinkLocations:
                if (action.GetText("from") is not { } from)
                    return Missing("from");
                if (action.GetText("to") is not { } to)
                    return Missing("to");
                if (world.FindLocation(from) is not { } start)
                    return UnknownPlace(from);
                if (world.FindLocation(to) is not { } end)
                    return UnknownPlace(to);
                return start == end ? new("Un lien relie deux lieux différents.", "A link joins two different places.") : ValidateTerrain(action, terrains);

            case NpcTold or NpcLearns:
                if (action.GetText("name") is not { } speaker)
                    return Missing("name");
                if (world.FindNpc(speaker) is not { } known)
                    return UnknownNpc(speaker);
                if (known.Status == NpcStatus.Dead)
                    return new($"{known.Name} est mort.", $"{known.Name} is dead.");
                return action.GetText("info") is null ? Missing("info") : null;

            case NpcRelation:
                if (action.GetText("name") is not { } first)
                    return Missing("name");
                if (action.GetText("other") is not { } second)
                    return Missing("other");
                if (world.FindNpc(first) is not { } one)
                    return UnknownNpc(first);
                if (world.FindNpc(second) is not { } two)
                    return UnknownNpc(second);
                if (one == two)
                    return new("Une relation lie deux PNJ différents.", "A relation links two different NPCs.");
                return action.GetText("relation") is null ? Missing("relation") : null;

            case UpdateLocation:
                if (action.GetText("name") is not { } place)
                    return Missing("name");
                if (world.FindLocation(place) is null)
                    return new($"Lieu inconnu : « {place} ». Utilise le nom exact d'un lieu connu (change_location crée un lieu nouveau).",
                        $"Unknown place: \"{place}\". Use the exact name of a known place (change_location creates a new place).");
                var state = action.GetString("state");
                return state is null || IsUnchanged(state) || ParseLocationState(state) is not null ? ValidateLight(action) : Invalid("state", state);

            case NpcFollow:
            {
                if (action.GetText("name") is not { } companion)
                    return Missing("name");
                if (world.FindNpc(companion) is not { } npc)
                    return UnknownNpc(companion);
                if (Parse(PartyMoves, action.GetString("party")) is not { } joins)
                    return Invalid("party", action.GetString("party"));
                if (!joins && npc.Companion && npc.Status == NpcStatus.Alive)
                    return CompanionStays(npc);
                return joins && npc.Status != NpcStatus.Alive
                    ? new($"{npc.Name} est {Label(npc.Status).French}.", $"{npc.Name} is {Label(npc.Status).English}.")
                    : null;
            }

            case LeaveItem:
            {
                if (action.GetText("item") is not { } item)
                    return Missing("item");
                if (action.GetInt("quantity") is not (>= 1 and var quantity))
                    return Invalid("quantity", action.GetInt("quantity")?.ToString());
                if (world.CurrentLocation is null)
                    return NoPlace;
                return character?.CanRelease(item, quantity);
            }

            case PickUpItem:
            {
                if (action.GetText("item") is not { } item)
                    return Missing("item");
                if (action.GetInt("quantity") is not (>= 1 and var quantity))
                    return Invalid("quantity", action.GetInt("quantity")?.ToString());
                if (world.CurrentLocation is not { } here)
                    return NoPlace;
                if (here.FindItem(item) is not { } left)
                {
                    var listed = string.Join(", ", here.Items.Where(i => !i.Hidden).Select(i => i.Name));
                    return new($"Aucun objet « {item} » dans « Objets ici » ({(listed.Length > 0 ? listed : "aucun")}). Un objet qui n'y est pas s'obtient avec l'action d'objet des règles.",
                        $"No item \"{item}\" in \"Items here\" ({(listed.Length > 0 ? listed : "none")}). An item not listed there is gained with the rules' item action.");
                }
                return left.Quantity < quantity
                    ? new($"Il n'y a que {left.Quantity} « {left.Name} » ici.", $"There are only {left.Quantity} \"{left.Name}\" here.")
                    : null;
            }

            case EndScene or EndChapter:
                return null;

            default:
                throw new ArgumentException($"Not a world action: {action.Type}.", nameof(action));
        }
    }

    /// <summary>Applies a world action accepted by <see cref="Validate"/>. Scene and chapter ends are handled by the engine.</summary>
    /// <param name="chapter">Number of the current chapter, kept with what an NPC tells (0: unknown).</param>
    /// <param name="scene">Number of the current scene, counted across chapters (0: unknown).</param>
    /// <param name="items">The player character and the game's language, for the items it hands over or takes back; null
    /// (checking an answer on a copy of the world): the character is left as it is.</param>
    /// <param name="terrains">The system's terrains: a new place takes the one named (a known place keeps its own).</param>
    public static GmActionResult Apply(GmAction action, WorldState world, int chapter = 0, int scene = 0, ItemHolder? items = null, IReadOnlyList<Terrain>? terrains = null)
    {
        if (Validate(action, world, items?.Character, terrains) is { } error)
            return new GmActionRejected(error);

        switch (action.Type)
        {
            case ChangeLocation:
            {
                var name = action.GetText("location")!;
                var location = Destination(action, world);
                var leap = LeapTravel(action, world);
                if (location is not null)
                {
                    bool firstVisit = !location.Visited;
                    location.Visited = true;
                    // A settlement known only as where another place is (Settle).
                    if (location.Description.Length == 0 && action.GetText("description") is { } described)
                        location.Description = described;
                    // A known place no known way led to: the way made is now known, with its duration. A place of the
                    // adventure only heard of (Adventure.Known) is linked like a new place, with or without a duration.
                    if (world.CurrentLocation is { } left && left != location
                        && (leap is not null || (firstVisit && location.SourceId is null && world.Route(left, location) is null)))
                        left.Links.Add(new LocationLink(location.Id, leap ?? ""));
                }
                if (location is null)
                {
                    location = new Location
                    {
                        Id = WorldState.NewId(name, world.Locations.Select(l => l.Id)),
                        Name = name,
                        Description = action.GetText("description")!,
                        Terrain = TerrainOf(action, terrains, out _),
                    };
                    world.Locations.Add(location);
                    // A new place is reached from where the character was: the two are linked (with the travel given, if any).
                    if (world.CurrentLocation is { } previous && !previous.Links.Any(k => k.To == location.Id))
                        previous.Links.Add(new LocationLink(location.Id, leap ?? ""));
                }
                Settle(action, location, world);
                world.CurrentLocationId = location.Id;
                MoveParty(world);
                if (ParseLight(action) is { } light)
                    location.Light = light;
                var lit = location.Light == LightLevel.Bright ? LocalizedText.Empty : LocalizedText.Create(l => $" ({location.Light.Label()[l]})");
                return new GmActionApplied(LocalizedText.Create(l => l.Pick($"Lieu : {location.Name}", $"Location: {location.Name}") + lit[l]));
            }

            case CreateNpc when world.FindNpc(action.GetText("name")!) is { Met: true } again:
            {
                // An NPC already met, "created" again: an update — the attitude given, seen here (back, if missing).
                var attitude = again.Companion ? again.Attitude : ParseAttitude(action.GetString("attitude"))!.Value;
                var place = world.CurrentLocationId ?? again.LocationId;
                if (attitude == again.Attitude && place == again.LocationId && again.Status == NpcStatus.Alive)
                    return new GmActionApplied(LocalizedText.Empty);
                again.Attitude = attitude;
                again.LocationId = place;
                again.Status = NpcStatus.Alive;
                return new GmActionApplied(LocalizedText.Create(l => l.Pick(
                    $"PNJ : {again.Name} ({Label(again.Attitude)[l]})",
                    $"NPC: {again.Name} ({Label(again.Attitude)[l]})")));
            }

            case CreateNpc when world.FindNpc(action.GetText("name")!) is { } known:
            {
                known.Met = true;
                known.Attitude = ParseAttitude(action.GetString("attitude"))!.Value;
                known.LocationId = world.CurrentLocationId ?? known.LocationId;
                return new GmActionApplied(LocalizedText.Create(l => l.Pick(
                    $"PNJ rencontré : {known.Name} ({Label(known.Attitude)[l]})",
                    $"NPC met: {known.Name} ({Label(known.Attitude)[l]})")));
            }

            case CreateNpc:
            {
                var npc = new Npc
                {
                    Id = WorldState.NewId(action.GetText("name")!, world.Npcs.Select(n => n.Id)),
                    Name = action.GetText("name")!,
                    Description = action.GetText("description")!,
                    Attitude = ParseAttitude(action.GetString("attitude"))!.Value,
                    LocationId = world.CurrentLocationId,
                };
                world.Npcs.Add(npc);
                return new GmActionApplied(LocalizedText.Create(l => l.Pick(
                    $"Nouveau PNJ : {npc.Name} ({Label(npc.Attitude)[l]})",
                    $"New NPC: {npc.Name} ({Label(npc.Attitude)[l]})")));
            }

            case UpdateNpc:
            {
                var npc = world.FindNpc(action.GetText("name")!)!;
                if (ParseAttitude(action.GetString("attitude")) is { } attitude)
                    npc.Attitude = attitude;
                if (action.GetText("note") is { } note)
                    npc.Notes.Add(note);
                var status = ParseNpcStatus(action.GetString("status"));
                if (status is { } newStatus)
                    npc.Status = newStatus;
                if (npc.Status != NpcStatus.Alive)
                    npc.Following = false;
                // A missing NPC is no longer where they were seen; the others were met where the character is.
                if (npc.Status == NpcStatus.Alive)
                    npc.LocationId = world.CurrentLocationId ?? npc.LocationId;
                npc.Met = true;
                var state = npc.Status == NpcStatus.Alive ? LocalizedText.Empty : LocalizedText.Create(l => ", " + Label(npc.Status)[l]);
                return new GmActionApplied(LocalizedText.Create(l => l.Pick(
                    $"PNJ : {npc.Name} ({Label(npc.Attitude)[l]}{state[l]})",
                    $"NPC: {npc.Name} ({Label(npc.Attitude)[l]}{state[l]})")));
            }

            case UpdateQuest:
            {
                var title = action.GetText("title")!;
                var status = ParseStatus(action.GetString("status"))!.Value;
                var note = action.GetText("note");
                var quest = world.FindQuest(title);
                if (quest is not null && quest.Status == status && (note is null || quest.Notes.Contains(note)))
                    return new GmActionApplied(LocalizedText.Empty);
                if (quest is null)
                {
                    quest = new Quest { Id = WorldState.NewId(title, world.Quests.Select(q => q.Id)), Title = title };
                    world.Quests.Add(quest);
                }
                quest.Status = status;
                if (note is not null)
                    quest.Notes.Add(note);
                return new GmActionApplied(LocalizedText.Create(l => l.Pick(
                    $"Quête « {quest.Title} » : {Label(status)[l]}",
                    $"Quest \"{quest.Title}\": {Label(status)[l]}")));
            }

            case RecordFact:
            {
                var fact = action.GetText("fact")!;
                var subjects = (action.GetText("about") ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(world.SubjectOf).OfType<string>().Distinct().ToList();
                var known = world.Facts.FindIndex(f => WorldState.SameName(f.Text, fact));
                if (known >= 0)
                {
                    // Already known: only its new subjects are added.
                    var old = world.Facts[known];
                    if (subjects.All(old.Subjects.Contains))
                        return new GmActionApplied(LocalizedText.Empty);
                    world.Facts[known] = old with { Subjects = [.. old.Subjects, .. subjects.Except(old.Subjects)] };
                    return new GmActionApplied(LocalizedText.Empty);
                }
                world.Facts.Add(new Fact(fact, subjects, chapter));
                return new GmActionApplied(new($"Fait retenu : {fact}", $"Fact recorded: {fact}"));
            }

            case Travel:
            {
                var here = world.CurrentLocation!;
                var stages = world.Route(here, world.FindLocation(action.GetText("to")!)!)!;
                foreach (var (place, _) in stages)
                    place.Visited = true;
                world.CurrentLocationId = stages[^1].Place.Id;
                MoveParty(world);
                var route = here.Name + string.Concat(stages.Select(s => " → " + s.Place.Name + (s.Travel.Length > 0 ? $" ({s.Travel})" : "")));
                return new GmActionApplied(new($"Trajet : {route}", $"Journey: {route}"));
            }

            case CreateLocation:
            {
                var name = action.GetText("name")!;
                var location = new Location
                {
                    Id = WorldState.NewId(name, world.Locations.Select(l => l.Id)),
                    Name = name,
                    Description = action.GetText("description")!,
                    ParentId = action.GetText("inside") is { } inside ? world.FindLocation(inside)!.Id : null,
                    Visited = false,
                    Known = true,
                    Terrain = TerrainOf(action, terrains, out _),
                };
                world.Locations.Add(location);
                Settle(action, location, world);
                if (action.GetText("near") is { } near)
                    world.FindLocation(near)!.Links.Add(new LocationLink(location.Id, action.GetText("travel") ?? ""));
                return new GmActionApplied(new($"Lieu connu : {name}", $"Place known: {name}"));
            }

            case LinkLocations:
            {
                var from = world.FindLocation(action.GetText("from")!)!;
                var to = world.FindLocation(action.GetText("to")!)!;
                var travel = action.GetText("travel") ?? "";
                var terrain = TerrainOf(action, terrains, out _);
                // One link per pair, whichever way it was written.
                var existing = from.Links.FirstOrDefault(k => k.To == to.Id) is { } forward ? (from, forward)
                    : to.Links.FirstOrDefault(k => k.To == from.Id) is { } backward ? (to, backward)
                    : default;
                if (existing.Item2 is { } link)
                {
                    // What is not said is kept: an empty travel, no terrain.
                    var updated = link with { Travel = travel.Length > 0 ? travel : link.Travel, Terrain = terrain ?? link.Terrain };
                    if (updated == link)
                        return new GmActionApplied(LocalizedText.Empty);
                    existing.Item1.Links.Remove(link);
                    existing.Item1.Links.Add(updated);
                    travel = updated.Travel;
                }
                else
                    from.Links.Add(new LocationLink(to.Id, travel, terrain));
                return new GmActionApplied(new($"Chemin : {from.Name} — {to.Name}" + (travel.Length > 0 ? $" ({travel})" : ""),
                    $"Way: {from.Name} — {to.Name}" + (travel.Length > 0 ? $" ({travel})" : "")));
            }

            case NpcTold:
            {
                var npc = world.FindNpc(action.GetText("name")!)!;
                var info = action.GetText("info")!;
                npc.Met = true;
                if (npc.Told.Any(t => WorldState.SameName(t.Text, info)))
                    return new GmActionApplied(LocalizedText.Empty);
                npc.Told.Add(new World.NpcTold(info, chapter, scene));
                return new GmActionApplied(new($"{npc.Name} vous a dit : {info}", $"{npc.Name} told you: {info}"));
            }

            case NpcLearns:
            {
                var npc = world.FindNpc(action.GetText("name")!)!;
                var info = action.GetText("info")!;
                if (npc.Knows.Any(k => WorldState.SameName(k, info)))
                    return new GmActionApplied(LocalizedText.Empty);
                npc.Knows.Add(info);
                return new GmActionApplied(new($"Ce que sait {npc.Name} : {info}", $"What {npc.Name} knows: {info}"));
            }

            case NpcRelation:
            {
                var npc = world.FindNpc(action.GetText("name")!)!;
                var other = world.FindNpc(action.GetText("other")!)!;
                var relation = action.GetText("relation")!;
                var existing = npc.Relations.FindIndex(r => r.Npc == other.Id);
                if (existing >= 0 && npc.Relations[existing].Relation == relation)
                    return new GmActionApplied(LocalizedText.Empty);
                if (existing >= 0)
                    npc.Relations.RemoveAt(existing);
                npc.Relations.Add(new World.NpcRelation(other.Id, relation));
                return new GmActionApplied(new($"Relation : {npc.Name} — {other.Name} ({relation})", $"Relation: {npc.Name} — {other.Name} ({relation})"));
            }

            case UpdateLocation:
            {
                var location = world.FindLocation(action.GetText("name")!)!;
                var description = action.GetText("description");
                var destroyed = ParseLocationState(action.GetString("state"));
                var light = ParseLight(action);
                if ((description is null || description == location.Description) && (destroyed is null || destroyed == location.Destroyed)
                    && (light is null || light == location.Light))
                    return new GmActionApplied(LocalizedText.Empty);
                // Its ground is no longer the one drawn: a next fight has it drawn again.
                if (description is not null || destroyed is not null)
                    location.Map = null;
                if (description is not null)
                    location.Description = description;
                if (destroyed is { } value)
                    location.Destroyed = value;
                bool relit = light is { } newLight && newLight != location.Light;
                if (light is { } level)
                    location.Light = level;
                return new GmActionApplied(LocalizedText.Create(l => l.Pick("Lieu changé : ", "Place changed: ") + location.Name
                    + (location.Destroyed ? $" ({DestroyedLabel[l]})" : "") + (relit ? $" ({location.Light.Label()[l]})" : "")
                    + (description is null ? "" : $" — {description}")));
            }

            case NpcFollow:
            {
                var npc = world.FindNpc(action.GetText("name")!)!;
                var joins = Parse(PartyMoves, action.GetString("party"))!.Value;
                if (npc.Following == joins && (!joins || npc.LocationId == world.CurrentLocationId))
                    return new GmActionApplied(LocalizedText.Empty);
                npc.Following = joins;
                npc.Met = true;
                // Joining: the NPC is with the character; leaving: they stay where the character is now.
                npc.LocationId = world.CurrentLocationId ?? npc.LocationId;
                var where = world.CurrentLocation?.Name;
                return new GmActionApplied(joins
                    ? new($"{npc.Name} accompagne le personnage", $"{npc.Name} goes along with the character")
                    : new($"{npc.Name} quitte le personnage" + (where is null ? "" : $" (reste à : {where})"),
                        $"{npc.Name} leaves the character" + (where is null ? "" : $" (stays at: {where})")));
            }

            case LeaveItem:
            {
                var here = world.CurrentLocation!;
                var quantity = action.GetInt("quantity")!.Value;
                var name = items is null ? action.GetText("item")! : items.Character.Release(action.GetText("item")!, quantity)[items.Language];
                var spot = action.GetText("where");
                var existing = here.Items.FindIndex(i => WorldState.SameName(i.Name, name) && i.Spot == spot);
                if (existing >= 0)
                    here.Items[existing] = here.Items[existing] with { Quantity = here.Items[existing].Quantity + quantity };
                else
                    here.Items.Add(new PlacedItem(name, quantity, spot));
                var label = Quantity(name, quantity) + (spot is null ? "" : $" ({spot})");
                return new GmActionApplied(new($"Objet laissé à {here.Name} : {label}", $"Item left at {here.Name}: {label}"));
            }

            case PickUpItem:
            {
                var here = world.CurrentLocation!;
                var quantity = action.GetInt("quantity")!.Value;
                var left = here.FindItem(action.GetText("item")!)!;
                TakeFromPlace(here, left, quantity);
                var name = items is null ? left.Name : items.Character.Receive(left.Name, quantity)[items.Language];
                return new GmActionApplied(new($"Objet repris : {Quantity(name, quantity)}", $"Item taken back: {Quantity(name, quantity)}"));
            }

            default:
                throw new ArgumentException($"Not an applicable world action: {action.Type}.", nameof(action));
        }
    }

    /// <summary>A companion of the player character does not leave them, die or go missing through the GM's actions.</summary>
    private static LocalizedText CompanionStays(Npc npc) => new(
        $"{npc.Name} est un compagnon du personnage : il le suit toujours (ni départ, ni mort, ni disparition par tes actions ; seul un combat peut le tuer). Fais-le parler ou agir dans la narration sans rien décider à la place du joueur.",
        $"{npc.Name} is a companion of the character: they always follow them (no leaving, death or disappearance through your actions; only a fight can kill them). Have them speak or act in the narration without deciding anything for the player.");

    /// <summary>Companions go where the character goes.</summary>
    private static void MoveParty(WorldState world)
    {
        foreach (var npc in world.Party)
            npc.LocationId = world.CurrentLocationId;
    }

    /// <summary>
    /// Items the character gained through another action (<see cref="GmActionApplied.ItemsGained"/>) leave the current place
    /// when they were left there: an item is never both with the character and in a place.
    /// </summary>
    public static void ItemsGained(WorldState world, IEnumerable<ItemCount> gained, Language language)
    {
        if (world.CurrentLocation is not { } here)
            return;
        foreach (var item in gained)
        {
            if (item.Told is { } told && here.Items.FirstOrDefault(i => WorldState.SameName(i.Name, told.Name[language])) is { } sameName)
            {
                TakeFromPlace(here, sameName, told.Quantity);
                continue;
            }
            var left = here.Items.FirstOrDefault(i => WorldState.SameName(i.Name, item.Name.French) || WorldState.SameName(i.Name, item.Name.English))
                ?? here.FindItem(item.Name[language]);
            if (left is not null)
                TakeFromPlace(here, left, item.Quantity);
        }
    }

    private static void TakeFromPlace(Location place, PlacedItem item, int quantity)
    {
        var index = place.Items.IndexOf(item);
        if (item.Quantity > quantity)
            place.Items[index] = item with { Quantity = item.Quantity - quantity };
        else
            place.Items.RemoveAt(index);
    }

    private static string Quantity(string name, int quantity) => quantity > 1 ? $"{name} ×{quantity}" : name;

    private static readonly LocalizedText NoPlace = new("Le lieu actuel n'est pas défini : utilise change_location.", "The current place is not set: use change_location.");

    /// <summary>Whether <paramref name="action"/> is an <c>npc_follow</c> by which the NPC joins the character.</summary>
    public static bool Joins(GmAction action) => action.Type == NpcFollow && Parse(PartyMoves, action.GetString("party")) == true;

    private static NpcAttitude? ParseAttitude(string? text) => Parse(Attitudes, text);

    private static QuestStatus? ParseStatus(string? text) => Parse(Statuses, text);

    /// <summary>Whether <paramref name="action"/> is an <c>update_quest</c> closing (accomplished or failed) the quest titled <paramref name="title"/>.</summary>
    public static bool ClosesQuest(GmAction action, string title) =>
        action.Type == UpdateQuest && WorldState.SameName(action.GetText("title") ?? "", title)
        && ParseStatus(action.GetString("status")) is QuestStatus.Completed or QuestStatus.Failed;

    /// <summary>Whether <paramref name="action"/> is an <c>update_quest</c> closing the quest titled <paramref name="title"/> as failed.</summary>
    public static bool FailsQuest(GmAction action, string title) => ClosesQuest(action, title) && ParseStatus(action.GetString("status")) is QuestStatus.Failed;

    /// <summary>Whether <paramref name="action"/> is an <c>update_quest</c> putting the quest titled <paramref name="title"/> in progress.</summary>
    public static bool OpensQuest(GmAction action, string title) =>
        action.Type == UpdateQuest && WorldState.SameName(action.GetText("title") ?? "", title) && ParseStatus(action.GetString("status")) is QuestStatus.Active;

    private static NpcStatus? ParseNpcStatus(string? text) => Parse(NpcStatuses, text);

    private static bool? ParseLocationState(string? text) => Parse(LocationStates, text);

    /// <summary>The light levels, then "unchanged".</summary>
    private static JsonObject LightSchema(Language l) => GmSchema.Enum([.. LightLevels.Names(l), Unchanged[l]]);

    /// <summary>The "light" parameter: null when missing or unchanged.</summary>
    private static LightLevel? ParseLight(GmAction action) =>
        action.GetString("light") is { } text && !IsUnchanged(text) ? LightLevels.Parse(text) : null;

    private static LocalizedText? ValidateLight(GmAction action) =>
        action.GetString("light") is { } text && !IsUnchanged(text) && LightLevels.Parse(text) is null ? Invalid("light", text) : null;

    private static LocalizedText UnknownPlace(string name) =>
        new($"Lieu inconnu : « {name} ». Utilise le nom exact d'un lieu connu.", $"Unknown place: \"{name}\". Use the exact name of a known place.");

    private static LocalizedText UnknownNpc(string name) =>
        new($"PNJ inconnu : « {name} ». Utilise create_npc pour un nouveau PNJ, ou le nom exact d'un PNJ connu.",
            $"Unknown NPC: \"{name}\". Use create_npc for a new NPC, or the exact name of a known NPC.");

    private static bool IsUnchanged(string? text) =>
        text is not null && new[] { Unchanged.French, Unchanged.English, UnchangedStatus.French }.Any(u => TextKeys.Normalize(text) == TextKeys.Normalize(u));

    /// <summary>Accepts the label in either language.</summary>
    private static T? Parse<T>((T Value, LocalizedText Label)[] values, string? text) where T : struct
    {
        if (text is null)
            return null;
        var key = TextKeys.Normalize(text);
        foreach (var (value, label) in values)
        {
            if (key == TextKeys.Normalize(label.French) || key == TextKeys.Normalize(label.English))
                return value;
        }
        return null;
    }

    private static LocalizedText Missing(string parameter) =>
        new($"Paramètre « {parameter} » manquant ou vide.", $"Parameter \"{parameter}\" is missing or empty.");

    private static LocalizedText Invalid(string parameter, string? value) =>
        new($"Valeur invalide pour « {parameter} » : « {value} ».", $"Invalid value for \"{parameter}\": \"{value}\".");
}
