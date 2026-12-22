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
/// The world chronicles of a player's space: the archive of all that was played in a world, each game told by its
/// <see cref="GameChronicle"/>. A saved game's is made from its save when it is read; when the game is deleted
/// (<see cref="GameRepository.Delete"/>) it is kept in the <c>chronicles</c> collection, as the document
/// "&lt;game id&gt;.&lt;seed&gt;". One game's story is never the truth of another: each entry says which game it comes from.
/// Read-only for the readers (the MCP tools): only deleting a game writes.
/// </summary>
public sealed class ChronicleArchive(IDocumentStore store)
{
    /// <summary>The document of a game's chronicle: its id and its seed, so that a new game reusing a deleted game's id never overwrites its chronicle.</summary>
    public static string DocumentId(GameSession session) => $"{session.Id}.{session.Seed:x16}";

    /// <summary>Keeps the chronicle of a game about to be deleted.</summary>
    internal void Keep(GameSession session)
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
        var games = new List<ArchivedGame>();
        // The seeds of the saved games by id; null for a save that cannot be read.
        var saved = new Dictionary<string, ulong?>(StringComparer.Ordinal);
        var repository = new GameRepository(store);
        foreach (var info in store.List(Collections.Games))
        {
            saved[info.Id] = null;
            try
            {
                var session = repository.Load(info.Id);
                saved[info.Id] = session.Seed;
                games.Add(new ArchivedGame(GameChronicle.Of(session), false, info.Updated));
            }
            catch (Exception e) when (e is JsonException or InvalidDataException or LocalizedException or NotSupportedException)
            {
            }
        }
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
            // Earlier versions wrote the chronicle at each save: a game still saved (same id, same seed) speaks for itself.
            bool live = header is not null && saved.TryGetValue(chronicle.GameId, out var seed) && (seed is null || seed == header.Seed);
            if (!live || saved[chronicle.GameId] is null)
                games.Add(new ArchivedGame(chronicle, !live, info.Updated));
        }
        return games;
    }
}
