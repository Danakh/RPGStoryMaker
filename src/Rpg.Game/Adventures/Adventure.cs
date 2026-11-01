using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;
using Rpg.Game.Rules;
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

    /// <summary>JSON conventions of adventure files: camelCase, enums camelCase, comments and trailing commas allowed.</summary>
    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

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
    /// <summary>Clues and secrets the character can discover here.</summary>
    public IReadOnlyList<LocalizedText> Clues { get; init; } = [];
    public IReadOnlyList<AdventureEncounter> Encounters { get; init; } = [];
    /// <summary>Rewards (XP, items, money) the GM grants when the scene's challenges are overcome.</summary>
    public LocalizedText? Rewards { get; init; }
    public IReadOnlyList<AdventureExit> Exits { get; init; } = [];

    /// <summary>A scene without exits concludes the adventure.</summary>
    public bool IsFinal => Exits.Count == 0;
}

/// <summary>A fight that may break out, if the situation turns violent.</summary>
public sealed record AdventureEncounter(LocalizedText Description, IReadOnlyList<AdventureFoe> Foes);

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
    public bool Completed { get; set; }
}
