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

    public void Delete(GameSession session) => store.Delete(Collections.Games, session.Id);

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
