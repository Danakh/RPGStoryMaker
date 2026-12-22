using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Rpg.Game.Adventures;
using Rpg.Game.Settings;
using Rpg.Game.Storage;
using Rpg.Game.Story;

namespace Rpg.Game;

/// <summary>
/// An entry of a saved game that is not an event of its log: a part of the game that never changes once written. A later part
/// takes the place of an earlier one (an adventure to which a scene was added in play).
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = Kind)]
[JsonDerivedType(typeof(WorldPart), "world")]
[JsonDerivedType(typeof(CampaignPart), "campaign")]
[JsonDerivedType(typeof(AdventurePart), "adventure")]
[JsonDerivedType(typeof(ScenePart), "scene")]
internal abstract record GamePart
{
    public const string Kind = "part";
}

internal sealed record WorldPart(WorldDefinition World) : GamePart;

internal sealed record CampaignPart(CampaignDefinition Campaign) : GamePart;

/// <param name="Index">Its place in <see cref="GameSetting.Adventures"/>.</param>
internal sealed record AdventurePart(int Index, Adventure Adventure) : GamePart;

/// <summary>The exchanges of a scene that ended (<see cref="Scene.Transcript"/>).</summary>
/// <param name="Index">The scene's rank in the story, chapters put end to end.</param>
internal sealed record ScenePart(int Index, IReadOnlyList<TranscriptEntry> Exchanges) : GamePart;

/// <summary>What a store holds of a game read from it or saved to it: the next save only adds the rest (<see cref="GameLayout.Additions"/>).</summary>
/// <param name="Scenes">How many exchanges it has of each scene that ended, by the scene's rank (<see cref="ScenePart.Index"/>).</param>
internal sealed record StoredGame(IDocumentStore Store, int Entries, int Events, IReadOnlyDictionary<int, int> Scenes, WorldDefinition? World,
    CampaignDefinition? Campaign, IReadOnlyList<Adventure> Adventures)
{
    /// <summary>A game the store does not have yet, or has from an older version: everything is to write.</summary>
    public static StoredGame Nothing(IDocumentStore store) => new(store, 0, 0, new Dictionary<int, int>(), null, null, []);
}

/// <summary>
/// How a saved game is laid out in its document, so that a turn writes little. The document is the game's <b>state</b>: the game
/// without its log, its content (<see cref="GameSession.Setting"/>, most of a campaign's weight) nor the exchanges of the scenes
/// that ended. These never change once written: they are the document's <b>entries</b>, in the order they came, each an event of
/// the log or a <see cref="GamePart"/>. An entry is added, never rewritten: undoing a turn cuts them back to what they were.
/// </summary>
internal static class GameLayout
{
    /// <summary>Entries and headers: <see cref="GameRepository.JsonOptions"/>, compact.</summary>
    public static JsonSerializerOptions Compact { get; } = new(GameRepository.JsonOptions) { WriteIndented = false };

    private static readonly JsonSerializerOptions StateOptions = new(Compact)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { GameRepository.WithoutComputed, WithoutEntries } },
    };

    private const string Log = "log", Setting = "setting", Transcript = "transcript";

    private static void WithoutEntries(JsonTypeInfo info)
    {
        if (info.Type == typeof(GameSession))
            foreach (var property in info.Properties.Where(p => p.Name is Log or Setting).ToList())
                info.Properties.Remove(property);
        else if (info.Type == typeof(Scene))
            info.Properties.First(p => p.Name == Transcript).ShouldSerialize = (scene, _) => !((Scene)scene).IsEnded;
    }

    /// <summary>How the state of a game of the current format begins (its first property).</summary>
    private static readonly string CurrentState = $"{{\"{SaveMigrations.FormatProperty}\":{SaveMigrations.Current},";

    private const string PartStart = $"{{\"{GamePart.Kind}\":";

    /// <summary>The state document of a game.</summary>
    public static string State(GameSession session) => JsonSerializer.Serialize(session, StateOptions);

    /// <summary>The entries a game has more than what is stored of it, and what is stored once they are added.</summary>
    public static (IReadOnlyList<string> Entries, StoredGame Stored) Additions(GameSession session, StoredGame stored)
    {
        var parts = new List<GamePart>();
        var setting = session.Setting;
        if (setting?.World is { } world && !ReferenceEquals(world, stored.World))
            parts.Add(new WorldPart(world));
        if (setting?.Campaign is { } campaign && !ReferenceEquals(campaign, stored.Campaign))
            parts.Add(new CampaignPart(campaign));
        for (int i = 0; i < setting?.Adventures.Count; i++)
            if (i >= stored.Adventures.Count || !ReferenceEquals(setting.Adventures[i], stored.Adventures[i]))
                parts.Add(new AdventurePart(i, setting.Adventures[i]));
        var scenes = new Dictionary<int, int>(stored.Scenes);
        foreach (var (index, scene) in Scenes(session).Index())
            if (scene.IsEnded && scenes.GetValueOrDefault(index) != scene.Transcript.Count)
            {
                parts.Add(new ScenePart(index, scene.Transcript));
                scenes[index] = scene.Transcript.Count;
            }

        List<string> entries = [.. parts.Select(p => JsonSerializer.Serialize(p, Compact)),
            .. session.Log.Skip(stored.Events).Select(e => JsonSerializer.Serialize(e, Compact))];
        return (entries, new StoredGame(stored.Store, stored.Entries + entries.Count, session.Log.Count, scenes, setting?.World, setting?.Campaign,
            [.. setting?.Adventures ?? []]));
    }

    private static IEnumerable<Scene> Scenes(GameSession session) => session.Story.Chapters.SelectMany(c => c.Scenes);

    /// <summary>A game from its state document and its entries. One of an older format comes back upgraded, to be written whole (<see cref="GameSession.Stored"/> null).</summary>
    public static GameSession Read(IDocumentStore store, string id, string state, IReadOnlyList<string> entries)
    {
        if (!state.StartsWith(CurrentState, StringComparison.Ordinal))
            return GameRepository.FromNode(Whole(state, entries));
        var session = JsonSerializer.Deserialize<GameSession>(state, StateOptions) ?? throw new InvalidDataException("Empty game file.");
        WorldDefinition? world = null;
        CampaignDefinition? campaign = null;
        var adventures = new List<Adventure>();
        var scenes = Scenes(session).ToList();
        var ended = new Dictionary<int, int>();
        foreach (var entry in Parsed(store, id, entries))
            switch (entry)
            {
                case GameEvent gameEvent:
                    session.Log.Add(gameEvent);
                    break;
                case WorldPart part:
                    world = part.World;
                    break;
                case CampaignPart part:
                    campaign = part.Campaign;
                    break;
                case AdventurePart part when part.Index < adventures.Count:
                    adventures[part.Index] = part.Adventure;
                    break;
                case AdventurePart part:
                    adventures.Add(part.Adventure);
                    break;
                case ScenePart part:
                    ended[part.Index] = part.Exchanges.Count;
                    // Read while a turn is being saved, the entries may be ahead of the state.
                    if (part.Index < scenes.Count && scenes[part.Index] is { IsEnded: true } scene)
                    {
                        scene.Transcript.Clear();
                        scene.Transcript.AddRange(part.Exchanges);
                    }
                    break;
            }
        if (world is not null || campaign is not null || adventures.Count > 0)
            session.Setting = new GameSetting { World = world, Campaign = campaign, Adventures = adventures };
        session.Stored = new StoredGame(store, entries.Count, session.Log.Count, ended, world, campaign, [.. adventures]);
        return session;
    }

    /// <summary>The entries of the last game read from each store: every request reads its game again, and entries never change.</summary>
    private static readonly ConditionalWeakTable<IDocumentStore, LastRead> Reads = new();

    private sealed record LastRead(string Game, IReadOnlyList<(string Text, object Entry)> Entries);

    private static IEnumerable<object> Parsed(IDocumentStore store, string id, IReadOnlyList<string> entries)
    {
        var known = Reads.TryGetValue(store, out var last) && last.Game == id ? last.Entries : [];
        var parsed = new (string Text, object Entry)[entries.Count];
        for (int i = 0; i < parsed.Length; i++)
            parsed[i] = i < known.Count && known[i].Text == entries[i] ? known[i] : (entries[i], Parse(entries[i]));
        Reads.AddOrUpdate(store, new LastRead(id, parsed));
        return parsed.Select(p => p.Entry);
    }

    private static object Parse(string entry) => (entry.StartsWith(PartStart, StringComparison.Ordinal)
        ? JsonSerializer.Deserialize<GamePart>(entry, Compact)
        : (object?)JsonSerializer.Deserialize<GameEvent>(entry, Compact)) ?? throw new InvalidDataException("Empty entry in a saved game.");

    /// <summary>
    /// The whole game as one JSON (<see cref="GameRepository.Serialize"/>) from its document and its entries, whatever its
    /// format: what <see cref="SaveMigrations"/> work on.
    /// </summary>
    public static JsonObject Whole(string state, IEnumerable<string> entries)
    {
        var save = JsonNode.Parse(state) as JsonObject ?? throw new InvalidDataException("Empty game file.");
        var log = new JsonArray();
        JsonObject? setting = null;
        JsonObject Content() => setting ??= (JsonObject)(save[Setting] ??= new JsonObject());
        foreach (var entry in entries)
        {
            var node = JsonNode.Parse(entry);
            if (node is not JsonObject part || (string?)part[GamePart.Kind] is not { } kind)
            {
                log.Add(node);
                continue;
            }
            JsonNode? Take(string property)
            {
                var value = part[property];
                part.Remove(property);
                return value;
            }
            switch (kind)
            {
                case "world" or "campaign":
                    Content()[kind] = Take(kind);
                    break;
                case "adventure":
                    var adventures = (JsonArray)(Content()["adventures"] ??= new JsonArray());
                    int index = part["index"]!.GetValue<int>();
                    if (index < adventures.Count)
                        adventures[index] = Take(kind);
                    else
                        adventures.Add(Take(kind));
                    break;
                case "scene":
                    save["story"]!["chapters"]!.AsArray().SelectMany(c => c!["scenes"]!.AsArray()).ElementAt(part["index"]!.GetValue<int>())![Transcript] = Take("exchanges");
                    break;
            }
        }
        save[Log] = log;
        return save;
    }
}
