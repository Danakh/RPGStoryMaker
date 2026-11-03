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

    public static IReadOnlySet<string> Types { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        ChangeLocation, CreateNpc, UpdateNpc, UpdateQuest, RecordFact, EndScene, EndChapter,
    };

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
            new(UpdateQuest, new("Crée une quête ou met à jour une quête existante.", "Creates a quest or updates an existing one."),
            [
                new("title", GmSchema.String(), new("titre de la quête", "quest title")),
                new("status", GmSchema.Enum(Statuses.Select(s => s.Label[l])), new("état de la quête", "quest status")),
                new("note", GmSchema.String(), new("objectif ou progrès, ou \"\"", "objective or progress, or \"\"")),
            ]),
            new(RecordFact, new("Retient un fait important établi par l'histoire (indice, secret, promesse…).", "Records an important fact established by the story (clue, secret, promise…)."),
            [
                new("fact", GmSchema.String(), new("le fait, en une phrase", "the fact, in one sentence")),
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
                return null;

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

            case EndScene or EndChapter:
                return null;

            default:
                throw new ArgumentException($"Not a world action: {action.Type}.", nameof(action));
        }
    }

    /// <summary>Applies a world action accepted by <see cref="Validate"/>. Scene and chapter ends are handled by the engine.</summary>
    public static GmActionResult Apply(GmAction action, WorldState world)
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
                }
                world.CurrentLocationId = location.Id;
                return new GmActionApplied(new($"Lieu : {location.Name}", $"Location: {location.Name}"));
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
                if (!world.Facts.Contains(fact))
                    world.Facts.Add(fact);
                return new GmActionApplied(new($"Fait retenu : {fact}", $"Fact recorded: {fact}"));
            }

            default:
                throw new ArgumentException($"Not an applicable world action: {action.Type}.", nameof(action));
        }
    }

    private static NpcAttitude? ParseAttitude(string? text) => Parse(Attitudes, text);

    private static QuestStatus? ParseStatus(string? text) => Parse(Statuses, text);

    private static NpcStatus? ParseNpcStatus(string? text) => Parse(NpcStatuses, text);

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
