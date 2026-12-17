using System.Text.Json;
using Rpg.Game.Storage;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Chronicle;

/// <summary>Header of an archived chronicle (<see cref="DocumentInfo.Header"/>), so that a list never reads them all.</summary>
public sealed record ChronicleHeader(string World, string GameId, ulong Seed, string Title, int Turn, int Scenes);

/// <summary>A game of a world's chronicle.</summary>
/// <param name="Deleted">The game is no longer saved: only its chronicle is left.</param>
/// <param name="Updated">When it was last written (UTC).</param>
public sealed record ArchivedGame(GameChronicle Chronicle, bool Deleted, DateTime Updated);

/// <summary>A world of the archive and how many games it holds.</summary>
public sealed record ChronicleWorld(string Key, string? Title, int Games, int Scenes);

/// <summary>
/// The world chronicles of a player's space: every game writes its <see cref="GameChronicle"/> into the <c>chronicles</c>
/// collection each time it is saved (<see cref="GameRepository"/>), as the document "&lt;game id&gt;.&lt;seed&gt;", and the
/// chronicle stays when the game is deleted: the archive of all that was played in a world. One game's story is never the
/// truth of another: each entry says which game it comes from. Games saved before the archive existed are read from their
/// saves (<see cref="Load"/>) until they are saved again. Read-only for the readers (the MCP tools): only saving a game writes.
/// </summary>
public sealed class ChronicleArchive(IDocumentStore store)
{
    /// <summary>The document of a game's chronicle: its id and its seed, so that a new game reusing a deleted game's id never overwrites its chronicle.</summary>
    public static string DocumentId(GameSession session) => $"{session.Id}.{session.Seed:x16}";

    /// <summary>Writes the chronicle of <paramref name="session"/> as it is now.</summary>
    public void Write(GameSession session)
    {
        var chronicle = GameChronicle.Of(session);
        var header = new ChronicleHeader(chronicle.World, session.Id, session.Seed, session.Title, session.Turn, session.Story.SceneCount);
        store.Write(Collections.Chronicles, DocumentId(session), JsonSerializer.Serialize(chronicle, GameRepository.JsonOptions),
            JsonSerializer.Serialize(header, GameRepository.JsonOptions));
    }

    /// <summary>The worlds that have a chronicle, by key.</summary>
    public IReadOnlyList<ChronicleWorld> Worlds() =>
        [.. LoadAll().GroupBy(g => g.Chronicle.World, StringComparer.Ordinal)
            .Select(g => new ChronicleWorld(g.Key, g.Select(x => x.Chronicle.WorldTitle).FirstOrDefault(t => t is not null), g.Count(),
                g.Sum(x => x.Chronicle.Scenes.Count(s => s.IsEnded))))
            .OrderBy(w => w.Key, StringComparer.Ordinal)];

    /// <summary>
    /// The chronicle of a world (its key or its title, case and accents ignored): every game played there, most recent
    /// first. Null when no game was played there.
    /// </summary>
    public WorldChronicle? Load(string world)
    {
        var all = LoadAll();
        var games = all.Where(g => g.Chronicle.World == world).ToList();
        if (games.Count == 0)
            games = [.. all.Where(g => g.Chronicle.WorldTitle is { } title && WorldState.SameName(title, world))];
        return games.Count == 0 ? null : new WorldChronicle(games[0].Chronicle.World, [.. games.OrderByDescending(g => g.Updated)]);
    }

    private List<ArchivedGame> LoadAll()
    {
        var saved = store.List(Collections.Games).ToDictionary(g => g.Id, StringComparer.Ordinal);
        var games = new List<ArchivedGame>();
        var archived = new HashSet<string>(StringComparer.Ordinal);
        foreach (var info in store.List(Collections.Chronicles))
        {
            if (store.Read(Collections.Chronicles, info.Id) is not { } json)
                continue;
            GameChronicle? chronicle;
            try
            {
                chronicle = JsonSerializer.Deserialize<GameChronicle>(json, GameRepository.JsonOptions);
            }
            catch (JsonException)
            {
                continue;
            }
            if (chronicle is null)
                continue;
            var header = info.Header is { } h ? JsonSerializer.Deserialize<ChronicleHeader>(h, GameRepository.JsonOptions) : null;
            // The game is still saved when a game of that id is there with the same seed (written by the same save).
            bool live = saved.ContainsKey(chronicle.GameId) && header is not null && IsSameGame(chronicle.GameId, header.Seed);
            if (live)
                archived.Add(chronicle.GameId);
            games.Add(new ArchivedGame(chronicle, !live, info.Updated));
        }
        // Games saved before the archive: read from their saves.
        var repository = new GameRepository(store);
        foreach (var (id, info) in saved.Where(s => !archived.Contains(s.Key)))
        {
            GameSession session;
            try
            {
                session = repository.Load(id);
            }
            catch (Exception e) when (e is JsonException or InvalidDataException or LocalizedException or NotSupportedException)
            {
                continue;
            }
            games.Add(new ArchivedGame(GameChronicle.Of(session), false, info.Updated));
        }
        return games;
    }

    private readonly Dictionary<string, ulong?> _seeds = new(StringComparer.Ordinal);

    /// <summary>The saved game <paramref name="id"/> has the seed <paramref name="seed"/> (read from its state once).</summary>
    private bool IsSameGame(string id, ulong seed)
    {
        if (!_seeds.TryGetValue(id, out var known))
        {
            known = null;
            if (store.Read(Collections.Games, id) is { } json)
            {
                try
                {
                    using var document = JsonDocument.Parse(json);
                    if (document.RootElement.TryGetProperty("seed", out var value) && value.TryGetUInt64(out var s))
                        known = s;
                }
                catch (JsonException)
                {
                }
            }
            _seeds[id] = known;
        }
        return known == seed;
    }
}
