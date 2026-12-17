using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Rpg.Game.Storage;
using Rpg.Localization;

namespace Rpg.Game;

/// <summary>What a list of games shows, written with each game (<see cref="DocumentInfo.Header"/>) so a list never loads them.</summary>
/// <param name="Adventure">Title of the adventure followed, when it comes from the game's own content (<see cref="GameSession.Setting"/>);
/// otherwise found in the rule system by <paramref name="AdventureId"/>.</param>
public sealed record GameHeader(string Title, Language Language, int Turn, int Scenes, string? Location, string? AdventureId, string? Adventure,
    string? Campaign);

/// <summary>A saved game in a list: its id, header and when it was last saved (UTC).</summary>
public sealed record SavedGame(string Id, GameHeader Header, DateTime Updated);

/// <summary>A game's state before a turn (without its log) and the length of its log then, to undo the turn (<see cref="GameRepository.Save(GameSession, GameCheckpoint)"/>).</summary>
public sealed record GameCheckpoint(string State, int Events);

/// <summary>A named save point of a game (option branches): the game whole as it was, to branch from.</summary>
public sealed record SavePoint(int Number, string Name, int Turn, string? Location, DateTime Created);

/// <summary>
/// Stores games in the "games" collection of a <see cref="IDocumentStore"/>: the state of a game is one document (without its
/// log), its log the document's entries, one per event, appended as the game goes on — saving a turn writes the state and the
/// new events, never the whole log again. <see cref="Serialize"/> / <see cref="Deserialize"/> give a whole game as one JSON
/// text (bench, exchange).
/// </summary>
public sealed class GameRepository(IDocumentStore store)
{
    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>The same, compact, for what the store keeps (events, headers).</summary>
    private static readonly JsonSerializerOptions CompactOptions = new(JsonOptions) { WriteIndented = false };

    /// <summary>A game without its log: the state document.</summary>
    private static readonly JsonSerializerOptions StateOptions = new(CompactOptions)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { WithoutLog } },
    };

    private const string LogProperty = "log";

    private static void WithoutLog(JsonTypeInfo info)
    {
        if (info.Type != typeof(GameSession))
            return;
        for (int i = info.Properties.Count - 1; i >= 0; i--)
            if (info.Properties[i].Name == LogProperty)
                info.Properties.RemoveAt(i);
    }

    /// <summary>Where the games are kept, to tell the user.</summary>
    public string Location => store.Describe(Collections.Games);

    /// <summary>The saved games, by id, read from their headers (a game saved without one is loaded).</summary>
    public IReadOnlyList<SavedGame> List() =>
        store.List(Collections.Games).Select(d => new SavedGame(d.Id, ReadHeader(d.Header) ?? HeaderOf(Load(d.Id)), d.Updated)).ToList();

    private static GameHeader? ReadHeader(string? header)
    {
        if (header is null)
            return null;
        try
        {
            return JsonSerializer.Deserialize<GameHeader>(header, CompactOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static GameHeader HeaderOf(GameSession game) => new(game.Title, game.Language, game.Turn, game.Story.SceneCount,
        game.World.CurrentLocation?.Name, game.Adventure?.AdventureId,
        game.Adventure is { } progress ? game.Setting?.FindAdventure(progress.AdventureId)?.Title[game.Language] : null,
        game.Setting?.Campaign?.Title[game.Language]);

    /// <summary>Finds a game by id or title (case and accents ignored).</summary>
    public GameSession Find(string idOrTitle)
    {
        if (store.Exists(Collections.Games, idOrTitle))
            return Load(idOrTitle);
        var key = TextKeys.Normalize(idOrTitle);
        return List().FirstOrDefault(g => TextKeys.Normalize(g.Header.Title) == key) is { } found
            ? Load(found.Id)
            : throw new LocalizedException(
                $"Partie introuvable : « {idOrTitle} ». Voir « rpg play list ».",
                $"Game not found: \"{idOrTitle}\". See \"rpg play list\".");
    }

    /// <summary>
    /// Saves the game: its state, its header and the events of its log the store does not have yet. The events already stored
    /// are those of the game as it was loaded: the engine only appends to the log of a turn being saved.
    /// </summary>
    public void Save(GameSession session)
    {
        int stored = Math.Min(store.CountEntries(Collections.Games, session.Id), session.Log.Count);
        Write(session, stored, session.Log.Skip(stored));
    }

    private void Write(GameSession session, int entriesKept, IEnumerable<GameEvent> appended)
    {
        store.Write(Collections.Games, session.Id, SerializeState(session), JsonSerializer.Serialize(HeaderOf(session), CompactOptions),
            entriesKept, [.. appended.Select(e => JsonSerializer.Serialize(e, CompactOptions))]);
        // Its world's chronicle follows the game (an undone turn leaves it too); it stays when the game is deleted.
        new Chronicle.ChronicleArchive(store).Write(session);
    }

    /// <summary>The game as it is before a turn, to undo the turn once played.</summary>
    public static GameCheckpoint Checkpoint(GameSession session) => new(SerializeState(session), session.Log.Count);

    /// <summary>
    /// Saves the game after a turn, keeping its state from before it (<paramref name="before"/>) so that the turn can be undone
    /// (<see cref="Undo"/>), up to <see cref="MaxUndo"/> turns back. A turn that logged nothing (an invalid encounter command,
    /// help) keeps no undo point.
    /// </summary>
    public void Save(GameSession session, GameCheckpoint before)
    {
        if (session.Log.Count != before.Events)
        {
            var points = UndoPoints(session.Id);
            int sequence = points.Count == 0 ? 1 : points[^1].Sequence + 1;
            store.Write(Collections.Undo, $"{session.Id}.{sequence:D6}.{before.Events}.{session.Log.Count}", before.State);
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
    public bool CanUndo(GameSession session) => !session.Options.IronMode && UndoPoints(session.Id) is { Count: > 0 } points && points[^1].EventsAfter == session.Log.Count;

    /// <summary>
    /// Puts the game back as it was before its last turn (state, dice, memory, log) and saves it; null when there is nothing to
    /// undo. <c>Input</c> = what the player had typed for that turn (null for a roll, a fight command…), to give it back.
    /// </summary>
    public (GameSession Game, string? Input)? Undo(string id)
    {
        var current = Load(id);
        if (current.Options.IronMode)
            throw new LocalizedException("Mode fer : pas de retour en arrière.", "Iron mode: no going back.");
        var points = UndoPoints(id);
        if (points.Count == 0)
            return null;
        var last = points[^1];
        if (last.EventsAfter != current.Log.Count || last.EventsBefore > current.Log.Count)
        {
            // The game went on without undo points (played by the CLI): they no longer lead back to the turn before.
            foreach (var stale in points)
                store.Delete(Collections.Undo, stale.DocumentId);
            return null;
        }
        var state = store.Read(Collections.Undo, last.DocumentId) ?? throw new InvalidDataException($"Undo point lost: {last.DocumentId}.");
        var restored = Assemble(state, current.Log.Take(last.EventsBefore).Select(e => JsonSerializer.SerializeToNode(e, CompactOptions)));
        Write(restored, last.EventsBefore, []);
        store.Delete(Collections.Undo, last.DocumentId);
        var input = current.Log.Skip(last.EventsBefore).OfType<PlayerActed>().FirstOrDefault()?.Text;
        return (restored, input);
    }

    /// <summary>
    /// Undo points of a game, oldest first: documents "&lt;game id&gt;.&lt;sequence&gt;.&lt;events before the turn&gt;.&lt;events after it&gt;"
    /// holding the state before the turn.
    /// </summary>
    private List<(string DocumentId, int Sequence, int EventsBefore, int EventsAfter)> UndoPoints(string id) =>
        store.List(Collections.Undo)
            .Select(d => d.Id.Split('.'))
            .Where(p => p.Length == 4 && p[0] == id && int.TryParse(p[1], out _) && int.TryParse(p[2], out _) && int.TryParse(p[3], out _))
            .Select(p => (string.Join('.', p), int.Parse(p[1]), int.Parse(p[2]), int.Parse(p[3])))
            .OrderBy(p => p.Item2)
            .ToList();

    public void Delete(GameSession session)
    {
        store.Delete(Collections.Games, session.Id);
        foreach (var point in UndoPoints(session.Id))
            store.Delete(Collections.Undo, point.DocumentId);
        foreach (var point in SavePointIds(session.Id))
            store.Delete(Collections.Points, point.DocumentId);
    }

    /// <summary>Most save points kept per game: the oldest goes when another is made.</summary>
    public const int MaxSavePoints = 20;

    /// <summary>Longest name of a save point.</summary>
    public const int MaxSavePointName = 80;

    /// <summary>
    /// Keeps the game whole as it is now under <paramref name="name"/> (option branches; never in iron mode), in the "points"
    /// collection as <c>&lt;game&gt;.&lt;number&gt;</c>, its header holding what a list shows.
    /// </summary>
    /// <exception cref="LocalizedException">Option off, iron mode, or no name.</exception>
    public SavePoint MakeSavePoint(GameSession session, string name)
    {
        CheckBranches(session);
        name = name.Trim();
        if (name.Length is 0 or > MaxSavePointName)
            throw new LocalizedException($"Donnez un nom de 1 à {MaxSavePointName} caractères.", $"Give a name of 1 to {MaxSavePointName} characters.");
        var points = SavePointIds(session.Id);
        int number = points.Count == 0 ? 1 : points[^1].Number + 1;
        var point = new SavePoint(number, name, session.Turn, session.World.CurrentLocation?.Name, DateTime.UtcNow);
        store.Write(Collections.Points, $"{session.Id}.{number:D4}", Serialize(session), JsonSerializer.Serialize(point, JsonOptions));
        foreach (var old in points.Take(Math.Max(0, points.Count + 1 - MaxSavePoints)))
            store.Delete(Collections.Points, old.DocumentId);
        return point;
    }

    /// <summary>The save points of a game, oldest first.</summary>
    public IReadOnlyList<SavePoint> SavePoints(string id)
    {
        var headers = store.List(Collections.Points).ToDictionary(d => d.Id, d => d.Header);
        return [.. SavePointIds(id)
            .Select(p => headers.GetValueOrDefault(p.DocumentId) is { } header ? JsonSerializer.Deserialize<SavePoint>(header, JsonOptions) : null)
            .OfType<SavePoint>()];
    }

    /// <summary>Forgets a save point; false when there is none with that number.</summary>
    public bool DeleteSavePoint(string id, int number)
    {
        var point = SavePointIds(id).FirstOrDefault(p => p.Number == number);
        if (point.DocumentId is null)
            return false;
        store.Delete(Collections.Points, point.DocumentId);
        return true;
    }

    /// <summary>
    /// A new game going on from <paramref name="source"/> as it is now, or from its save point <paramref name="point"/>: a copy
    /// under a new id taken from <paramref name="title"/>, with its parent and the parent's turn then
    /// (<see cref="GameSession.ParentGame"/>); the source and its points stay as they are. The branch keeps no undo point.
    /// </summary>
    /// <exception cref="LocalizedException">Option off, iron mode, unknown point or no title.</exception>
    public GameSession Branch(GameSession source, string title, int? point = null)
    {
        CheckBranches(source);
        title = title.Trim();
        if (title.Length == 0)
            throw new LocalizedException("Donnez un titre à la nouvelle partie.", "Give the new game a title.");
        string json = Serialize(source);
        if (point is { } number)
        {
            var found = SavePointIds(source.Id).FirstOrDefault(p => p.Number == number);
            json = (found.DocumentId is null ? null : store.Read(Collections.Points, found.DocumentId))
                ?? throw new LocalizedException($"Point de sauvegarde inconnu : {number}.", $"Unknown save point: {number}.");
        }
        var save = JsonNode.Parse(json)!.AsObject();
        SaveMigrations.Upgrade(save);
        save["parentTurn"] = save["turn"]?.GetValue<int>() ?? 0;
        save["parentGame"] = source.Id;
        save["id"] = NewId(title);
        save["title"] = title;
        var branch = FromNode(save);
        Save(branch);
        return branch;
    }

    private static void CheckBranches(GameSession session)
    {
        if (!session.Options.Branches)
            throw new LocalizedException("Les points de sauvegarde et branches ne sont pas activés dans les options de la partie.", "Save points and branches are not on in the game's options.");
        if (session.Options.IronMode)
            throw new LocalizedException("Mode fer : aucun point de sauvegarde ni branche.", "Iron mode: no save point nor branch.");
    }

    private List<(string DocumentId, int Number)> SavePointIds(string id) =>
        store.List(Collections.Points)
            .Select(d => d.Id.Split('.'))
            .Where(p => p.Length == 2 && p[0] == id && int.TryParse(p[1], out _))
            .Select(p => (string.Join('.', p), int.Parse(p[1])))
            .OrderBy(p => p.Item2)
            .ToList();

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

    /// <summary>The whole game, log included, as one JSON text.</summary>
    public static string Serialize(GameSession session) => JsonSerializer.Serialize(session, JsonOptions);

    /// <summary>The game without its log (the state document).</summary>
    private static string SerializeState(GameSession session) => JsonSerializer.Serialize(session, StateOptions);

    /// <summary>
    /// Adds a whole game exported as one JSON text (<see cref="Serialize"/>, any format) under a new id taken from its title, so
    /// that it never replaces a game of the store; its undo points stay behind.
    /// </summary>
    /// <param name="systemId">The rule system of the store: a game of another one is refused.</param>
    /// <exception cref="InvalidDataException">Not a game file, or one of another rule system.</exception>
    public GameSession Import(string json, string systemId)
    {
        JsonObject save;
        try
        {
            save = JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("Empty game file.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Not a JSON game file.", ex);
        }
        if (save["title"]?.GetValueKind() != JsonValueKind.String || save["systemId"]?.GetValueKind() != JsonValueKind.String)
            throw new InvalidDataException("Not a game file.");
        if (save["systemId"]!.GetValue<string>() != systemId)
            throw new InvalidDataException($"A game of {save["systemId"]}, not {systemId}.");
        save["id"] = NewId(save["title"]!.GetValue<string>());
        GameSession session;
        try
        {
            session = FromNode(save);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Damaged game file.", ex);
        }
        Save(session);
        return session;
    }

    /// <summary>Reads a whole game of any format: older ones are upgraded first (<see cref="SaveMigrations"/>).</summary>
    public static GameSession Deserialize(string json) =>
        FromNode(JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("Empty game file."));

    private static GameSession FromNode(JsonObject save)
    {
        SaveMigrations.Upgrade(save);
        return save.Deserialize<GameSession>(JsonOptions) ?? throw new InvalidDataException("Empty game file.");
    }

    /// <summary>A game from its state document and its events.</summary>
    private static GameSession Assemble(string state, IEnumerable<JsonNode?> events)
    {
        var save = JsonNode.Parse(state) as JsonObject ?? throw new InvalidDataException("Empty game file.");
        save[LogProperty] = new JsonArray([.. events]);
        return FromNode(save);
    }

    internal GameSession Load(string id) => Assemble(
        store.Read(Collections.Games, id) ?? throw new InvalidDataException($"Game not found: {id}."),
        store.ReadEntries(Collections.Games, id).Select(e => JsonNode.Parse(e)));
}
