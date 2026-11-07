using System.Text.Json.Nodes;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.GameMaster;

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

    public static IReadOnlySet<string> Types { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        ChangeLocation, CreateNpc, UpdateNpc, UpdateQuest, RecordFact, EndScene, EndChapter, UpdateLocation, NpcTold, NpcLearns, NpcRelation, CreateLocation, LinkLocations, Travel,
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

    public static LocalizedText Label(NpcAttitude attitude) => Attitudes.First(a => a.Value == attitude).Label;

    public static LocalizedText Label(QuestStatus status) => Statuses.First(s => s.Value == status).Label;

    public static IReadOnlyList<GmActionDefinition> Definitions(Language l)
    {
        var attitudes = Attitudes.Select(a => a.Label[l]).ToList();
        return
        [
            new(ChangeLocation, new("Le personnage arrive dans un lieu (nouveau ou déjà connu).", "The character arrives at a place (new or already known)."),
            [
                new("location", GmSchema.String(), new("nom du lieu", "name of the place")),
                new("description", GmSchema.String(), new("description courte si le lieu est nouveau, sinon \"\"", "short description if the place is new, otherwise \"\"")),
                new("light", LightSchema(l), new("lumière qui y règne maintenant (ténèbres : grotte, crypte, nuit sans lune ; inchangée pour un lieu connu)", "the light there now (darkness: cave, crypt, moonless night; unchanged for a known place)")),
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
            new(NpcLearns, new("Un PNJ apprend quelque chose (ce que le personnage lui confie, ce qu'il voit) : il pourra en parler ou agir en conséquence.", "An NPC learns something (what the character confides, what they witness): they may talk about it or act on it."),
            [
                new("name", GmSchema.String(), new("nom exact du PNJ", "exact NPC name")),
                new("info", GmSchema.String(), new("ce qu'il sait désormais, en une phrase", "what they now know, in one sentence")),
            ]),
            new(NpcRelation, new("Établit ou change le lien entre deux PNJ connus (parenté, amitié, rivalité, dette…).", "Sets or changes the link between two known NPCs (kinship, friendship, rivalry, debt…)."),
            [
                new("name", GmSchema.String(), new("nom exact du PNJ", "exact NPC name")),
                new("other", GmSchema.String(), new("nom exact de l'autre PNJ", "exact name of the other NPC")),
                new("relation", GmSchema.String(), new("ce que l'autre est pour lui (« son frère », « lui doit de l'argent »)", "what the other is to them (\"her brother\", \"owes him money\")")),
            ]),
            new(UpdateLocation, new("Un lieu connu change (incendie, effondrement, travaux, nouvel occupant, lumière…).", "A known place changes (fire, collapse, works, new occupant, light…)."),
            [
                new("name", GmSchema.String(), new("nom exact du lieu", "exact name of the place")),
                new("description", GmSchema.String(), new("nouvelle description, ou \"\" pour la garder", "new description, or \"\" to keep it")),
                new("state", GmSchema.Enum([.. LocationStates.Select(s => s.Label[l]), UnchangedStatus[l]]), new("intact ou détruit", "intact or destroyed")),
                new("light", LightSchema(l), new("lumière qui y règne désormais (torches allumées, nuit tombée…)", "the light there from now on (torches lit, nightfall…)")),
            ]),
            new(UpdateQuest, new("Crée une quête ou met à jour une quête existante.", "Creates a quest or updates an existing one."),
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
            new(Travel, new("Le personnage se rend dans un lieu connu éloigné : le moteur trouve l'itinéraire par les chemins connus et te donne les étapes à raconter.", "The character goes to a distant known place: the engine finds the way through the known paths and gives you the stages to narrate."),
            [
                new("to", GmSchema.String(), new("nom exact du lieu de destination", "exact name of the destination")),
            ]),
            new(CreateLocation, new("Ajoute un lieu dont on apprend l'existence, sans que le personnage s'y rende (pour y aller : change_location).", "Adds a place the character learns about, without going there (to go there: change_location)."),
            [
                new("name", GmSchema.String(), new("nom du nouveau lieu", "name of the new place")),
                new("description", GmSchema.String(), new("description courte", "short description")),
                new("inside", GmSchema.String(), new("nom exact du lieu connu qui le contient, ou \"\"", "exact name of the known place containing it, or \"\"")),
                new("near", GmSchema.String(), new("nom exact d'un lieu connu d'où l'on y va, ou \"\"", "exact name of a known place it is reached from, or \"\"")),
                new("travel", GmSchema.String(), new("trajet depuis ce lieu (« une heure à pied »), ou \"\"", "travel from that place (\"an hour on foot\"), or \"\"")),
            ]),
            new(LinkLocations, new("Indique qu'on peut aller d'un lieu connu à un autre (chemin, route, passage) et en combien de temps.", "States that one can go from a known place to another (path, road, passage) and how long it takes."),
            [
                new("from", GmSchema.String(), new("nom exact du premier lieu", "exact name of the first place")),
                new("to", GmSchema.String(), new("nom exact du second lieu", "exact name of the second place")),
                new("travel", GmSchema.String(), new("trajet (« deux jours à cheval »), ou \"\"", "travel (\"two days on horseback\"), or \"\"")),
            ]),
            new(EndScene, new("Termine la scène en cours quand le lieu ou le moment change nettement.", "Ends the current scene when the place or time clearly changes."),
            [
                new("title", GmSchema.String(), new("titre de la scène qui se termine", "title of the scene that ends")),
            ]),
            new(EndChapter, new("Termine le chapitre en cours (et la scène) après une étape majeure de l'histoire.", "Ends the current chapter (and scene) after a major milestone of the story."),
            [
                new("title", GmSchema.String(), new("titre du chapitre qui se termine", "title of the chapter that ends")),
            ]),
        ];
    }

    public static LocalizedText? Validate(GmAction action, WorldState world)
    {
        switch (action.Type)
        {
            case ChangeLocation:
                if (action.GetText("location") is not { } location)
                    return Missing("location");
                if (world.FindLocation(location) is null && action.GetText("description") is null)
                    return new($"« {location} » est un lieu nouveau : donne sa description.", $"\"{location}\" is a new place: give its description.");
                return ValidateLight(action);

            case CreateNpc:
                if (action.GetText("name") is not { } name)
                    return Missing("name");
                if (world.FindNpc(name) is { } existing)
                {
                    if (existing.Status == NpcStatus.Dead)
                        return new($"{existing.Name} est mort.", $"{existing.Name} is dead.");
                    if (existing.Met)
                        return new($"Le PNJ « {name} » existe déjà : utilise update_npc.", $"NPC \"{name}\" already exists: use update_npc.");
                    // An NPC of the world, met for the first time: create_npc introduces them.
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
                return null;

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
                return start == end ? new("Un lien relie deux lieux différents.", "A link joins two different places.") : null;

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

            case EndScene or EndChapter:
                return null;

            default:
                throw new ArgumentException($"Not a world action: {action.Type}.", nameof(action));
        }
    }

    /// <summary>Applies a world action accepted by <see cref="Validate"/>. Scene and chapter ends are handled by the engine.</summary>
    /// <param name="chapter">Number of the current chapter, kept with what an NPC tells (0: unknown).</param>
    /// <param name="scene">Number of the current scene, counted across chapters (0: unknown).</param>
    public static GmActionResult Apply(GmAction action, WorldState world, int chapter = 0, int scene = 0)
    {
        if (Validate(action, world) is { } error)
            return new GmActionRejected(error);

        switch (action.Type)
        {
            case ChangeLocation:
            {
                var name = action.GetText("location")!;
                var location = world.FindLocation(name);
                if (location is not null)
                    location.Visited = true;
                if (location is null)
                {
                    location = new Location
                    {
                        Id = WorldState.NewId(name, world.Locations.Select(l => l.Id)),
                        Name = name,
                        Description = action.GetText("description")!,
                    };
                    world.Locations.Add(location);
                    // A new place is reached from where the character was: the two are linked (travel unknown).
                    if (world.CurrentLocation is { } previous && !previous.Links.Any(k => k.To == location.Id))
                        previous.Links.Add(new LocationLink(location.Id, ""));
                }
                world.CurrentLocationId = location.Id;
                if (ParseLight(action) is { } light)
                    location.Light = light;
                var lit = location.Light == LightLevel.Bright ? LocalizedText.Empty : LocalizedText.Create(l => $" ({location.Light.Label()[l]})");
                return new GmActionApplied(LocalizedText.Create(l => l.Pick($"Lieu : {location.Name}", $"Location: {location.Name}") + lit[l]));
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
                };
                world.Locations.Add(location);
                if (action.GetText("near") is { } near)
                    world.FindLocation(near)!.Links.Add(new LocationLink(location.Id, action.GetText("travel") ?? ""));
                return new GmActionApplied(new($"Lieu connu : {name}", $"Place known: {name}"));
            }

            case LinkLocations:
            {
                var from = world.FindLocation(action.GetText("from")!)!;
                var to = world.FindLocation(action.GetText("to")!)!;
                var travel = action.GetText("travel") ?? "";
                // One link per pair, whichever way it was written.
                var existing = from.Links.FirstOrDefault(k => k.To == to.Id) is { } forward ? (from, forward)
                    : to.Links.FirstOrDefault(k => k.To == from.Id) is { } backward ? (to, backward)
                    : default;
                if (existing.Item2 is { } link)
                {
                    if (travel.Length == 0 || link.Travel == travel)
                        return new GmActionApplied(LocalizedText.Empty);
                    existing.Item1.Links.Remove(link);
                    existing.Item1.Links.Add(link with { Travel = travel });
                }
                else
                    from.Links.Add(new LocationLink(to.Id, travel));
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
                return new GmActionApplied(new($"{npc.Name} sait désormais : {info}", $"{npc.Name} now knows: {info}"));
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

            default:
                throw new ArgumentException($"Not an applicable world action: {action.Type}.", nameof(action));
        }
    }

    private static NpcAttitude? ParseAttitude(string? text) => Parse(Attitudes, text);

    private static QuestStatus? ParseStatus(string? text) => Parse(Statuses, text);

    /// <summary>Whether <paramref name="action"/> is an <c>update_quest</c> closing (accomplished or failed) the quest titled <paramref name="title"/>.</summary>
    public static bool ClosesQuest(GmAction action, string title) =>
        action.Type == UpdateQuest && WorldState.SameName(action.GetText("title") ?? "", title)
        && ParseStatus(action.GetString("status")) is QuestStatus.Completed or QuestStatus.Failed;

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
