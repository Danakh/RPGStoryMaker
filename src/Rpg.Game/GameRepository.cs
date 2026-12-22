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

/// <summary>A game as it was stored before a turn — its state, how many entries it had, how many of them events of its log — to undo the turn (<see cref="GameRepository.Save(GameSession, GameCheckpoint)"/>).</summary>
public sealed record GameCheckpoint(string State, int Entries, int Events);

/// <summary>A named save point of a game (option branches): the game whole as it was, to branch from.</summary>
public sealed record SavePoint(int Number, string Name, int Turn, string? Location, DateTime Created);

/// <summary>
/// Stores games in the "games" collection of a <see cref="IDocumentStore"/>: the state of a game is one document; its log, its
/// content and the exchanges of its past scenes are the document's entries, appended as the game goes on
/// (<see cref="GameLayout"/>) — saving a turn writes the state and what is new, never the whole game again.
/// <see cref="Serialize"/> / <see cref="Deserialize"/> give a whole game as one JSON text (bench, exchange).
/// </summary>
public sealed class GameRepository(IDocumentStore store)
{
    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { WithoutComputed } },
    };

    /// <summary>
    /// A property computed from the others (the current chapter, scene, place…) is not written: it would not be read back, and
    /// would repeat what it shows.
    /// </summary>
    internal static void WithoutComputed(JsonTypeInfo info)
    {
        for (int i = info.Properties.Count - 1; i >= 0; i--)
            if (info.Properties[i] is { Set: null, AssociatedParameter: null })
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
            return JsonSerializer.Deserialize<GameHeader>(header, GameLayout.Compact);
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
    /// Saves the game: its state, its header and the entries the store does not have yet. The entries already stored are those
    /// of the game as it was read: the engine only adds to a game. A game the store does not have as this session read it (a
    /// new one, one of an older format, one saved by another process since) is written whole, and its undo points, which count
    /// on the entries it had, are dropped.
    /// </summary>
    public void Save(GameSession session)
    {
        var stored = IsStored(session) ? session.Stored! : StoredGame.Nothing(store);
        var (entries, after) = GameLayout.Additions(session, stored);
        store.Write(Collections.Games, session.Id, GameLayout.State(session), Header(session), stored.Entries, entries);
        session.Stored = after;
        if (stored.Entries == 0)
            DropUndoPoints(session.Id);
    }

    /// <summary>The store holds the game as this session read it or last saved it: only what is new is to write.</summary>
    private bool IsStored(GameSession session) => session.Stored is { } stored && ReferenceEquals(stored.Store, store)
        && stored.Entries == store.CountEntries(Collections.Games, session.Id) && stored.Events <= session.Log.Count;

    private static string Header(GameSession session) => JsonSerializer.Serialize(HeaderOf(session), GameLayout.Compact);

    /// <summary>The game as stored before a turn, to undo the turn once played; it is saved first when the store does not have it so.</summary>
    public GameCheckpoint Checkpoint(GameSession session)
    {
        if (!IsStored(session))
            Save(session);
        return new(store.Read(Collections.Games, session.Id)!, session.Stored!.Entries, session.Log.Count);
    }

    /// <summary>
    /// Saves the game after a turn, keeping its state from before it (<paramref name="before"/>) so that the turn can be undone
    /// (<see cref="Undo"/>), up to <see cref="MaxUndo"/> turns back. A turn that logged nothing (an invalid encounter command,
    /// help) keeps no undo point.
    /// </summary>
    public void Save(GameSession session, GameCheckpoint before)
    {
        bool undoable = session.Log.Count != before.Events && IsStored(session) && session.Stored!.Entries == before.Entries;
        Save(session);
        if (!undoable)
            return;
        var points = UndoPoints(session.Id);
        int sequence = points.Count == 0 ? 1 : points[^1].Sequence + 1;
        store.Write(Collections.Undo, $"{session.Id}.{sequence:D6}.{before.Entries}.{session.Stored!.Entries}", before.State);
        foreach (var old in points.Take(Math.Max(0, points.Count + 1 - MaxUndo)))
            store.Delete(Collections.Undo, old.DocumentId);
    }

    /// <summary>Turns that can be undone at most.</summary>
    public const int MaxUndo = 10;

    /// <summary>
    /// Whether the game's last turn can be undone: an undo point was kept after it (a game played elsewhere since, by the CLI,
    /// leaves none).
    /// </summary>
    public bool CanUndo(GameSession session) => !session.Options.IronMode && UndoPoints(session.Id) is { Count: > 0 } points
        && points[^1].EntriesAfter == store.CountEntries(Collections.Games, session.Id);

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
        var entries = store.ReadEntries(Collections.Games, id);
        if (last.EntriesAfter != entries.Count || last.EntriesBefore > entries.Count)
        {
            // The game went on without undo points (played by the CLI): they no longer lead back to the turn before.
            DropUndoPoints(id);
            return null;
        }
        var state = store.Read(Collections.Undo, last.DocumentId) ?? throw new InvalidDataException($"Undo point lost: {last.DocumentId}.");
        // The state goes back as it was written, with the entries it had: nothing to write again, whatever its format.
        var restored = GameLayout.Read(store, id, state, [.. entries.Take(last.EntriesBefore)]);
        store.Write(Collections.Games, id, state, Header(restored), last.EntriesBefore, []);
        store.Delete(Collections.Undo, last.DocumentId);
        var input = current.Log.Skip(restored.Log.Count).OfType<PlayerActed>().FirstOrDefault()?.Text;
        return (restored, input);
    }

    private void DropUndoPoints(string id)
    {
        foreach (var point in UndoPoints(id))
            store.Delete(Collections.Undo, point.DocumentId);
    }

    /// <summary>
    /// Undo points of a game, oldest first: documents "&lt;game id&gt;.&lt;sequence&gt;.&lt;entries before the turn&gt;.&lt;entries after it&gt;"
    /// holding the state before the turn.
    /// </summary>
    private List<(string DocumentId, int Sequence, int EntriesBefore, int EntriesAfter)> UndoPoints(string id) =>
        store.List(Collections.Undo)
            .Select(d => d.Id.Split('.'))
            .Where(p => p.Length == 4 && p[0] == id && int.TryParse(p[1], out _) && int.TryParse(p[2], out _) && int.TryParse(p[3], out _))
            .Select(p => (string.Join('.', p), int.Parse(p[1]), int.Parse(p[2]), int.Parse(p[3])))
            .OrderBy(p => p.Item2)
            .ToList();

    /// <summary>Deletes a game and its points; its chronicle stays, for the archive of its world (<see cref="Chronicle.ChronicleArchive"/>).</summary>
    public void Delete(GameSession session)
    {
        new Chronicle.ChronicleArchive(store).Keep(session);
        store.Delete(Collections.Games, session.Id);
        DropUndoPoints(session.Id);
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

    internal static GameSession FromNode(JsonObject save)
    {
        SaveMigrations.Upgrade(save);
        return save.Deserialize<GameSession>(JsonOptions) ?? throw new InvalidDataException("Empty game file.");
    }

    internal GameSession Load(string id) => GameLayout.Read(store, id,
        store.Read(Collections.Games, id) ?? throw new InvalidDataException($"Game not found: {id}."), store.ReadEntries(Collections.Games, id));
}
