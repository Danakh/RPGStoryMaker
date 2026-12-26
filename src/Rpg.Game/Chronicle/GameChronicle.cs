using System.Text.Json;
using Rpg.Game.Settings;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Chronicle;

/// <summary>
/// What one game leaves in the chronicle of its world (<see cref="ChronicleArchive"/>): the places, the people and the factions
/// of its world as the game left them, with what the game master alone knows (secrets, notes, what NPCs know, ties), the
/// player's view of them (<see cref="Player"/>, built by <see cref="PlayerKnowledge"/>, the filter of what the player knows),
/// its facts and quests, its adventures and its scenes, each linked to where it took place, who took part and who it names.
/// Built by the engine alone from the save, no model call; texts are in the game's language.
/// </summary>
/// <param name="World">The archive the game belongs to: <see cref="WorldKey"/>.</param>
/// <param name="Hero">The hero's name, when the sheet tells it.</param>
/// <param name="Here">Id of the place where the character is.</param>
/// <param name="Scenes">Every scene of the game, the current one last (without summary).</param>
public sealed record GameChronicle(
    string GameId,
    string Title,
    string? Hero,
    string SystemId,
    Language Language,
    string World,
    string? WorldTitle,
    string? CampaignId,
    string? CampaignTitle,
    string? ParentGame,
    int Turn,
    long Time,
    string? Here,
    IReadOnlyList<ChronicleAdventure> Adventures,
    IReadOnlyList<ChroniclePlace> Places,
    IReadOnlyList<ChroniclePerson> People,
    IReadOnlyList<ChronicleFaction> Factions,
    IReadOnlyList<ChronicleFact> Facts,
    IReadOnlyList<ChronicleQuest> Quests,
    IReadOnlyList<ChronicleScene> Scenes,
    ChroniclePlayerView Player)
{
    /// <summary>Format of the record, raised when its shape changes.</summary>
    public int Format { get; init; } = CurrentFormat;

    public const int CurrentFormat = 1;

    /// <summary>Key of the archive of games played without a world nor an adventure (a free premise).</summary>
    public const string FreeGames = "free";

    /// <summary>
    /// The archive a game belongs to: its world's id; for an adventure played without a world, "adventure-" and the
    /// adventure's id; <see cref="FreeGames"/> for a game with neither.
    /// </summary>
    public static string WorldKey(GameSession session)
    {
        if (session.Setting?.World?.Id is { } world)
            return world;
        return (session.Setting?.Adventures.FirstOrDefault()?.Id ?? session.Adventure?.AdventureId) is { } adventure
            ? $"adventure-{adventure}"
            : FreeGames;
    }

    /// <summary>
    /// The key of an entity across the games of a world: its content id when it comes from the world or an adventure (the
    /// same place in every game), else the game's id and its own ("game-id/place-id": an entity created in play).
    /// </summary>
    public static string EntityKey(string gameId, string id, string? sourceId) => sourceId ?? $"{gameId}/{id}";

    /// <summary>The chronicle of <paramref name="session"/> as it is now.</summary>
    public static GameChronicle Of(GameSession session)
    {
        var world = session.World;
        var l = session.Language;
        var setting = session.Setting;

        var adventures = new List<ChronicleAdventure>();
        void AddAdventure(string id, ChronicleAdventureState state)
        {
            if (adventures.Any(a => a.Id == id))
                return;
            adventures.Add(new ChronicleAdventure(id, setting?.FindAdventure(id)?.Title[l] ?? id, state));
        }
        foreach (var id in session.CompletedAdventures)
            AddAdventure(id, ChronicleAdventureState.Completed);
        if (session.Adventure is { } progress)
            AddAdventure(progress.AdventureId, progress.Failure is not null ? ChronicleAdventureState.Left : progress.Completed ? ChronicleAdventureState.Completed : ChronicleAdventureState.Current);
        foreach (var id in session.Story.Chapters.SelectMany(c => c.Scenes).Select(s => s.AdventureId).OfType<string>())
            AddAdventure(id, ChronicleAdventureState.Left);

        var places = world.Locations.Select(p => new ChroniclePlace(
            p.Id, p.SourceId, p.Name, p.Description, p.Kind, p.ParentId,
            [.. p.Links.Select(k => new ChronicleWay(k.To, string.IsNullOrEmpty(k.Travel) ? null : k.Travel))],
            p.Secret, p.Visited, p.InGlossary, p.Destroyed,
            [.. p.Items.Where(i => i.Hidden).Select(i => i.Name)])).ToList();
        var people = world.Npcs.Select(n => new ChroniclePerson(
            n.Id, n.SourceId, n.Name, n.Description, n.LocationId, n.Status, n.Attitude, n.Met, n.InGlossary, n.Following, n.Companion,
            [.. n.Factions], n.Secret, [.. n.Notes], [.. n.Knows], [.. n.Told.Select(t => new ChronicleTold(t.Text, t.Chapter, t.Scene))],
            [.. n.Relations.Select(r => new ChronicleRelation(r.Npc, r.Relation))])).ToList();
        var factions = world.Factions.Select(f => new ChronicleFaction(f.Id, f.SourceId, f.Name, f.Description, f.Secret, f.Reputation,
            f.Threat is { } threat ? $"{threat.Name}: {string.Join(" > ", threat.Steps.Take(threat.Reached))}" : null)).ToList();
        var facts = world.Facts.Select(f => new ChronicleFact(f.Text, [.. f.Subjects], f.Chapter)).ToList();
        var quests = world.Quests.Select(q => new ChronicleQuest(q.Id, q.Title, q.Status, [.. q.Notes])).ToList();

        var names = new CampaignGlossary.Names(world);
        var scenes = session.Story.Chapters.SelectMany(c => c.Scenes.Select(s =>
        {
            var named = names.In($"{s.Title}. {s.Summary}");
            return new ChronicleScene(c.Number, c.Title, s.Number, s.Title, s.Summary, s.StartedAt, s.AdventureId,
                [.. s.Places], [.. s.People],
                [.. named.Places.Select(p => p.Id).Except(s.Places)], [.. named.Npcs.Select(n => n.Id).Except(s.People)]);
        })).ToList();

        var journal = PlayerKnowledge.Journal(session);
        return new GameChronicle(session.Id, session.Title, HeroName(session.Character), session.SystemId, l, WorldKey(session),
            setting?.World?.Title[l], setting?.Campaign?.Id, setting?.Campaign?.Title[l], session.ParentGame, session.Turn,
            session.Story.Time, world.CurrentLocationId, adventures, places, people, factions, facts, quests, scenes,
            new ChroniclePlayerView(journal.Glossary, journal.Quests));
    }

    /// <summary>The hero's name read from the sheet as the rule system saved it ("name"), null when it has none.</summary>
    private static string? HeroName(JsonElement character) =>
        character.ValueKind == JsonValueKind.Object
        && (character.TryGetProperty("name", out var name) || character.TryGetProperty("Name", out name))
        && name.ValueKind == JsonValueKind.String ? name.GetString() : null;

    public ChroniclePlace? Place(string id) => Places.FirstOrDefault(p => p.Id == id);

    public ChroniclePerson? Person(string id) => People.FirstOrDefault(p => p.Id == id);

    /// <summary>Key across games (<see cref="EntityKey"/>) of one of the game's places.</summary>
    public string KeyOf(ChroniclePlace place) => EntityKey(GameId, place.Id, place.SourceId);

    /// <summary>Key across games (<see cref="EntityKey"/>) of one of the game's NPCs.</summary>
    public string KeyOf(ChroniclePerson person) => EntityKey(GameId, person.Id, person.SourceId);
}

/// <summary>What became of an adventure in a game.</summary>
public enum ChronicleAdventureState
{
    /// <summary>Being played.</summary>
    Current,
    Completed,
    /// <summary>Begun, then left unfinished.</summary>
    Left,
}

public sealed record ChronicleAdventure(string Id, string Title, ChronicleAdventureState State);

/// <param name="SourceId">Its content id, null for a place created in play.</param>
/// <param name="Secret">What the game master alone knows.</param>
/// <param name="InGlossary">The player knows of it (visited or heard of).</param>
/// <param name="HiddenItems">Items hidden there, not found yet.</param>
public sealed record ChroniclePlace(string Id, string? SourceId, string Name, string Description, LocationKind Kind, string? ParentId,
    IReadOnlyList<ChronicleWay> Ways, string? Secret, bool Visited, bool InGlossary, bool Destroyed, IReadOnlyList<string> HiddenItems);

/// <param name="To">Id of the place reached.</param>
public sealed record ChronicleWay(string To, string? Travel);

/// <param name="LocationId">Where they live or were last seen.</param>
/// <param name="InGlossary">The player knows of them (met or heard of).</param>
/// <param name="Factions">Ids of their factions (the game master's knowledge).</param>
/// <param name="Knows">What they know (the game master's knowledge), told or not.</param>
/// <param name="Told">What they told the character.</param>
public sealed record ChroniclePerson(string Id, string? SourceId, string Name, string Description, string? LocationId, NpcStatus Status,
    NpcAttitude Attitude, bool Met, bool InGlossary, bool Following, bool Companion, IReadOnlyList<string> Factions, string? Secret,
    IReadOnlyList<string> Notes, IReadOnlyList<string> Knows, IReadOnlyList<ChronicleTold> Told, IReadOnlyList<ChronicleRelation> Relations);

public sealed record ChronicleTold(string Text, int Chapter, int Scene);

/// <param name="Npc">Id of the other NPC.</param>
public sealed record ChronicleRelation(string Npc, string Relation);

/// <param name="Threat">The faction's threat and the steps it reached, when there is one.</param>
public sealed record ChronicleFaction(string Id, string? SourceId, string Name, string Description, string? Secret, int Reputation, string? Threat);

/// <param name="Subjects">Subjects as <see cref="Fact.Subjects"/>: "npc:id", "location:id", "quest:id".</param>
public sealed record ChronicleFact(string Text, IReadOnlyList<string> Subjects, int Chapter);

public sealed record ChronicleQuest(string Id, string Title, QuestStatus Status, IReadOnlyList<string> Notes);

/// <summary>A scene of the game and what it is linked to.</summary>
/// <param name="Summary">Null for the scene being played.</param>
/// <param name="Places">Ids of the places where it took place (recorded by the engine since 2026-12-17).</param>
/// <param name="People">Ids of the NPCs met who were with the character.</param>
/// <param name="NamedPlaces">Ids of other places its title or summary names.</param>
/// <param name="NamedPeople">Ids of other NPCs its title or summary names.</param>
public sealed record ChronicleScene(int Chapter, string? ChapterTitle, int Number, string? Title, string? Summary, long? StartedAt,
    string? AdventureId, IReadOnlyList<string> Places, IReadOnlyList<string> People, IReadOnlyList<string> NamedPlaces,
    IReadOnlyList<string> NamedPeople)
{
    public bool IsEnded => Summary is not null;
}

/// <summary>What the player knows (<see cref="PlayerKnowledge.Journal"/>): the campaign glossary and the quests as their journal shows them.</summary>
public sealed record ChroniclePlayerView(CampaignGlossary Glossary, IReadOnlyList<JournalQuest> Quests);
