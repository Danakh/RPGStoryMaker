using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Adventures;

/// <summary>
/// A written adventure the GM follows: a hook, a secret background, an optional quest, NPCs and a graph of scenes
/// (goal, notes for the GM, place, clues, possible encounters, exits toward other scenes). Every text exists in both languages.
/// Adventures are content of a rule system (<see cref="IGameRules.Adventures"/>): their encounters name the system's creatures.
/// The first scene is where the game starts; a scene without exits ends the adventure.
/// </summary>
public sealed record Adventure
{
    public required string Id { get; init; }
    /// <summary>Language of an adventure written by a player (texts are plain strings); null for bilingual content shipped with a system.</summary>
    [JsonConverter(typeof(LanguageCodeJsonConverter))]
    public Language? Language { get; init; }
    public required LocalizedText Title { get; init; }
    /// <summary>Pitch shown to the player when choosing an adventure (no spoilers).</summary>
    public required LocalizedText Summary { get; init; }
    /// <summary>Character level the adventure is written for.</summary>
    public int Level { get; init; } = 1;
    /// <summary>For the GM: how the adventure starts and why the character gets involved.</summary>
    public required LocalizedText Hook { get; init; }
    /// <summary>For the GM only: the truth behind the adventure, revealed through play.</summary>
    public required LocalizedText Background { get; init; }
    /// <summary>Main quest, added to the world when the game is created.</summary>
    public AdventureQuest? Quest { get; init; }
    public IReadOnlyList<AdventureNpc> Npcs { get; init; } = [];
    public required IReadOnlyList<AdventureScene> Scenes { get; init; }

    public AdventureScene? FindScene(string id) => Scenes.FirstOrDefault(s => s.Id == id);

    public AdventureNpc? FindNpc(string id) => Npcs.FirstOrDefault(n => n.Id == id);

    /// <summary>The adventure can be played in <paramref name="language"/> (bilingual, or written in it).</summary>
    public bool Supports(Language language) => Language is null || Language == language;

    /// <summary>JSON conventions of content files (adventures, worlds, campaigns): camelCase, enums camelCase, comments and trailing commas allowed; bilingual texts.</summary>
    public static JsonSerializerOptions JsonOptions { get; } = ContentJsonOptions(monolingual: false);

    /// <summary>Same as <see cref="JsonOptions"/> for content written by players in one language: texts may be plain strings.</summary>
    public static JsonSerializerOptions PlayerJsonOptions { get; } = ContentJsonOptions(monolingual: true);

    private static JsonSerializerOptions ContentJsonOptions(bool monolingual)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            RespectRequiredConstructorParameters = true,
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
        };
        if (monolingual)
            options.Converters.Add(new LocalizedTextJsonConverter(monolingual: true));
        return options;
    }

    public static Adventure Parse(string json) =>
        JsonSerializer.Deserialize<Adventure>(json, JsonOptions) ?? throw new InvalidDataException("Empty adventure.");

    public static Adventure Parse(Stream json) =>
        JsonSerializer.Deserialize<Adventure>(json, JsonOptions) ?? throw new InvalidDataException("Empty adventure.");

    /// <summary>Structural errors (developer-facing, in English); the rule system checks the encounters' creatures.</summary>
    public IReadOnlyList<string> Validate(IGameRules? rules = null)
    {
        var errors = new List<string>();
        if (!Regex.IsMatch(Id, "^[a-z0-9]+(-[a-z0-9]+)*$"))
            errors.Add($"Adventure id \"{Id}\" must be a lowercase slug (letters, digits, hyphens).");
        if (Level is < 1 or > 20)
            errors.Add($"{Id}: level {Level} must be between 1 and 20.");
        if (Scenes.Count == 0)
        {
            errors.Add($"{Id}: no scene.");
            return errors;
        }

        Duplicates(Scenes.Select(s => s.Id), "scene", errors);
        Duplicates(Npcs.Select(n => n.Id), "NPC", errors);
        foreach (var scene in Scenes)
        {
            var where = $"{Id}/{scene.Id}";
            foreach (var npc in scene.Npcs.Where(n => FindNpc(n) is null))
                errors.Add($"{where}: unknown NPC \"{npc}\".");
            foreach (var exit in scene.Exits)
            {
                if (exit.Scene == scene.Id)
                    errors.Add($"{where}: exit toward itself.");
                else if (FindScene(exit.Scene) is null)
                    errors.Add($"{where}: exit toward unknown scene \"{exit.Scene}\".");
            }
            foreach (var foe in scene.Encounters.SelectMany(e => e.Foes))
            {
                if (foe.Count is < 1 or > 10)
                    errors.Add($"{where}: {foe.Count} × {foe.Creature} (count must be 1 to 10).");
                if (rules?.ValidateFoe(foe) is { } error)
                    errors.Add($"{where}: {error.English}");
            }
            foreach (var check in scene.Checks.Where(c => c.Roll is not null))
            {
                if (check.Roll!.Value.ValueKind != JsonValueKind.Object || !check.Roll.Value.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String)
                {
                    errors.Add($"{where}: the roll of \"{check.Action.English}\" must be an object with a \"type\".");
                    continue;
                }
                if (rules is null)
                    continue;
                var definition = rules.Actions(Rpg.Localization.Language.English).FirstOrDefault(a => a.Type == type.GetString());
                if (definition is null)
                    errors.Add($"{where}: unknown roll action \"{type.GetString()}\" for \"{check.Action.English}\".");
                else
                {
                    var missing = definition.Parameters.Select(p => p.Name).Where(p => p != "reason" && !check.Roll.Value.TryGetProperty(p, out _)).ToList();
                    foreach (var parameter in missing)
                        errors.Add($"{where}: the roll of \"{check.Action.English}\" lacks \"{parameter}\".");
                    if (missing.Count == 0 && rules.ValidateRoll(new GmAction(type.GetString()!, check.Roll.Value)) is { } error)
                        errors.Add($"{where}: the roll of \"{check.Action.English}\": {error.English}");
                }
            }
            foreach (var check in scene.Checks.Where(c => c.Distance is not null))
            {
                if (scene.Encounters.Count == 0)
                    errors.Add($"{where}: \"{check.Action.English}\" sets a fight distance but the scene has no fight.");
                foreach (var foe in scene.Encounters.SelectMany(e => e.Foes))
                    if (rules?.ValidateFoe(foe with { Distance = check.Distance }) is { } error)
                        errors.Add($"{where}: \"{check.Action.English}\": {error.English}");
            }
            if (scene.Encounters.Any(e => e.Foes.Count == 0))
                errors.Add($"{where}: an encounter has no foe.");
        }

        if (!Scenes.Any(s => s.IsFinal))
            errors.Add($"{Id}: no final scene (a scene without exits).");
        var reachable = new HashSet<string> { Scenes[0].Id };
        var queue = new Queue<AdventureScene>([Scenes[0]]);
        while (queue.TryDequeue(out var scene))
        {
            foreach (var next in scene.Exits.Select(e => FindScene(e.Scene)).OfType<AdventureScene>())
            {
                if (reachable.Add(next.Id))
                    queue.Enqueue(next);
            }
        }
        foreach (var scene in Scenes.Where(s => !reachable.Contains(s.Id)))
            errors.Add($"{Id}/{scene.Id}: unreachable from the first scene.");
        return errors;
    }

    private void Duplicates(IEnumerable<string> ids, string kind, List<string> errors)
    {
        foreach (var id in ids.GroupBy(i => i).Where(g => g.Count() > 1).Select(g => g.Key))
            errors.Add($"{Id}: duplicate {kind} id \"{id}\".");
    }
}

public sealed record AdventureQuest(LocalizedText Title, LocalizedText Goal);

public sealed record AdventureNpc
{
    public required string Id { get; init; }
    /// <summary>Exact name the GM must use (create_npc), per language.</summary>
    public required LocalizedText Name { get; init; }
    public required LocalizedText Description { get; init; }
    public NpcAttitude Attitude { get; init; } = NpcAttitude.Indifferent;
    /// <summary>What the NPC knows or hides, for the GM.</summary>
    public LocalizedText? Secret { get; init; }
}

public sealed record AdventureLocation(LocalizedText Name, LocalizedText Description);

public sealed record AdventureScene
{
    public required string Id { get; init; }
    public required LocalizedText Title { get; init; }
    /// <summary>What the character has to achieve or find out in this scene.</summary>
    public required LocalizedText Goal { get; init; }
    /// <summary>For the GM: situation, what happens, how NPCs behave, ways to succeed.</summary>
    public required LocalizedText Notes { get; init; }
    public AdventureLocation? Location { get; init; }
    /// <summary>Ids of the NPCs met in this scene.</summary>
    public IReadOnlyList<string> Npcs { get; init; } = [];
    /// <summary>Checks planned for actions the character may attempt here.</summary>
    public IReadOnlyList<AdventureCheck> Checks { get; init; } = [];
    /// <summary>Clues and secrets the character can discover here.</summary>
    public IReadOnlyList<LocalizedText> Clues { get; init; } = [];
    public IReadOnlyList<AdventureEncounter> Encounters { get; init; } = [];
    /// <summary>Rewards (XP, items, money) the GM grants when the scene's challenges are overcome.</summary>
    public LocalizedText? Rewards { get; init; }
    public IReadOnlyList<AdventureExit> Exits { get; init; } = [];

    /// <summary>A scene without exits concludes the adventure.</summary>
    [JsonIgnore]
    public bool IsFinal => Exits.Count == 0;
}

/// <summary>A check the GM requests when the character attempts <paramref name="Action"/>.</summary>
/// <param name="Check">The roll in the rule system's terms, e.g. "Intimidation, DC 12".</param>
/// <param name="Roll">
/// The system's GM action requesting it (e.g. <c>{ "type": "request_check", "test": "Intimidation", "dc": 12, "mode": "normal" }</c>;
/// a missing "reason" parameter is filled with <paramref name="Action"/>). When set, the GM only names the check
/// (the "check" field of its answer) and the engine requests the roll itself.
/// </param>
/// <param name="Distance">
/// Where the attempt leaves the character relative to the scene's foes, in the rule system's terms (e.g. "melee" for a
/// pickpocketing): a planned fight of the scene breaking out right after the check (before the player's next input)
/// starts at this distance.
/// </param>
public sealed record AdventureCheck(LocalizedText Action, LocalizedText Check, LocalizedText? Success = null, LocalizedText? Failure = null,
    JsonElement? Roll = null, string? Distance = null);

/// <summary>A fight that may break out, if the situation turns violent.</summary>
/// <param name="Name">Short neutral name ("Fight against the wolf"), the value the GM gives in the "fight" field; defaults to the description.</param>
public sealed record AdventureEncounter(LocalizedText Description, IReadOnlyList<AdventureFoe> Foes, LocalizedText? Name = null)
{
    [JsonIgnore]
    public LocalizedText Label => Name ?? Description;
}

/// <param name="Creature">Id of a creature of the rule system.</param>
/// <param name="Distance">Starting distance in the rule system's terms (null: the system's default).</param>
public sealed record AdventureFoe(string Creature, int Count = 1, string? Distance = null);

/// <param name="When">For the GM: when the story moves on to <paramref name="Scene"/>.</param>
public sealed record AdventureExit(string Scene, LocalizedText When);

/// <summary>Where a game stands in its adventure (persisted in <see cref="GameSession.Adventure"/>).</summary>
public sealed class AdventureProgress
{
    public required string AdventureId { get; init; }
    /// <summary>Current scene.</summary>
    public required string SceneId { get; set; }
    /// <summary>Scenes reached so far, in order (the current one included).</summary>
    public List<string> Visited { get; init; } = [];
    /// <summary>Planned checks and fights already used ("check:&lt;scene&gt;:&lt;index&gt;", "fight:&lt;scene&gt;:&lt;index&gt;"): each happens once.</summary>
    public List<string> Used { get; init; } = [];
    /// <summary>Scene the GM moved to in an answer that also requested rolls: entered once their result is narrated.</summary>
    public string? PendingScene { get; set; }
    /// <summary>
    /// Starting distance of a planned fight breaking out right after a planned check (<see cref="AdventureCheck.Distance"/>);
    /// cleared by the player's next input and by a scene change.
    /// </summary>
    public string? FightDistance { get; set; }
    public bool Completed { get; set; }

    /// <summary>Progress at the start of an adventure: its first scene.</summary>
    public static AdventureProgress Start(Adventure adventure) => new()
    {
        AdventureId = adventure.Id,
        SceneId = adventure.Scenes[0].Id,
        Visited = [adventure.Scenes[0].Id],
    };

    public static string CheckKey(string sceneId, int index) => $"check:{sceneId}:{index}";

    public static string FightKey(string sceneId, int index) => $"fight:{sceneId}:{index}";
}
