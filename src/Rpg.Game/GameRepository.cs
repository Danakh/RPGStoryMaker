using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Rpg.Game.Storage;
using Rpg.Localization;

namespace Rpg.Game;

/// <summary>Stores games, one JSON document per game, in the "games" collection of a <see cref="IDocumentStore"/>.</summary>
public sealed class GameRepository(IDocumentStore store)
{
    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>Where the games are kept, to tell the user.</summary>
    public string Location => store.Describe(Collections.Games);

    public IReadOnlyList<GameSession> List() => store.List(Collections.Games).Select(d => Load(d.Id)).ToList();

    /// <summary>The games with when each was last saved (UTC), by id.</summary>
    public IReadOnlyList<(GameSession Game, DateTime Updated)> ListWithDates() =>
        store.List(Collections.Games).Select(d => (Load(d.Id), d.Updated)).ToList();

    /// <summary>Finds a game by id or title (case and accents ignored).</summary>
    public GameSession Find(string idOrTitle)
    {
        if (store.Exists(Collections.Games, idOrTitle))
            return Load(idOrTitle);
        var key = TextKeys.Normalize(idOrTitle);
        return List().FirstOrDefault(g => TextKeys.Normalize(g.Title) == key)
            ?? throw new LocalizedException(
                $"Partie introuvable : « {idOrTitle} ». Voir « rpg play list ».",
                $"Game not found: \"{idOrTitle}\". See \"rpg play list\".");
    }

    public void Save(GameSession session) => store.Write(Collections.Games, session.Id, Serialize(session));

    /// <summary>
    /// Saves the game after a turn, keeping the save from before it (<paramref name="before"/>, <see cref="Serialize"/>) so
    /// that the turn can be undone (<see cref="Undo"/>), up to <see cref="MaxUndo"/> turns back. A turn that logged nothing
    /// (an invalid encounter command, help) keeps no undo point.
    /// </summary>
    public void Save(GameSession session, string before, int eventsBefore)
    {
        if (session.Log.Count != eventsBefore)
        {
            var points = UndoPoints(session.Id);
            int sequence = points.Count == 0 ? 1 : points[^1].Sequence + 1;
            store.Write(Collections.Undo, $"{session.Id}.{sequence:D6}.{session.Log.Count}", before);
            foreach (var old in points.Take(Math.Max(0, points.Count + 1 - MaxUndo)))
                store.Delete(Collections.Undo, old.DocumentId);
        }
        Save(session);
    }

    /// <summary>Turns that can be undone at most.</summary>
    public const int MaxUndo = 10;

    /// <summary>
    /// Whether the game's last turn can be undone: an undo point was kept after it (a game played elsewhere since, by the CLI,
    /// leaves none).
    /// </summary>
    public bool CanUndo(GameSession session) => UndoPoints(session.Id) is { Count: > 0 } points && points[^1].EventsAfter == session.Log.Count;

    /// <summary>
    /// Puts the game back as it was before its last turn (state, dice, memory) and saves it; null when there is nothing to undo.
    /// <c>Input</c> = what the player had typed for that turn (null for a roll, a fight command…), to give it back.
    /// </summary>
    public (GameSession Game, string? Input)? Undo(string id)
    {
        var current = Load(id);
        var points = UndoPoints(id);
        if (points.Count == 0)
            return null;
        if (points[^1].EventsAfter != current.Log.Count)
        {
            // The game went on without undo points (played by the CLI): they no longer lead back to the turn before.
            foreach (var stale in points)
                store.Delete(Collections.Undo, stale.DocumentId);
            return null;
        }
        var json = store.Read(Collections.Undo, points[^1].DocumentId) ?? throw new InvalidDataException($"Undo point lost: {points[^1].DocumentId}.");
        var restored = Deserialize(json);
        store.Write(Collections.Games, id, json);
        store.Delete(Collections.Undo, points[^1].DocumentId);
        var input = current.Log.Skip(restored.Log.Count).OfType<PlayerActed>().FirstOrDefault()?.Text;
        return (restored, input);
    }

    /// <summary>Undo points of a game, oldest first: documents "&lt;game id&gt;.&lt;sequence&gt;.&lt;events in the save after that turn&gt;".</summary>
    private List<(string DocumentId, int Sequence, int EventsAfter)> UndoPoints(string id) =>
        store.List(Collections.Undo)
            .Select(d => d.Id.Split('.'))
            .Where(p => p.Length == 3 && p[0] == id && int.TryParse(p[1], out _) && int.TryParse(p[2], out _))
            .Select(p => (string.Join('.', p), int.Parse(p[1]), int.Parse(p[2])))
            .OrderBy(p => p.Item2)
            .ToList();

    public void Delete(GameSession session)
    {
        store.Delete(Collections.Games, session.Id);
        foreach (var point in UndoPoints(session.Id))
            store.Delete(Collections.Undo, point.DocumentId);
    }

    /// <summary>Slug of the title, suffixed if already taken.</summary>
    public string NewId(string title)
    {
        var slug = TextKeys.Normalize(title);
        if (slug.Length == 0)
            slug = "partie";
        var id = slug;
        for (int i = 2; store.Exists(Collections.Games, id); i++)
            id = $"{slug}-{i}";
        return id;
    }

    public static string Serialize(GameSession session) => JsonSerializer.Serialize(session, JsonOptions);

    /// <summary>Reads a save of any format: older ones are upgraded first (<see cref="SaveMigrations"/>).</summary>
    public static GameSession Deserialize(string json)
    {
        var save = JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("Empty game file.");
        SaveMigrations.Upgrade(save);
        return save.Deserialize<GameSession>(JsonOptions) ?? throw new InvalidDataException("Empty game file.");
    }

    private GameSession Load(string id) =>
        Deserialize(store.Read(Collections.Games, id) ?? throw new InvalidDataException($"Game not found: {id}."));
}
