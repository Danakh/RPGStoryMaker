using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Chronicle;

/// <summary>Whose knowledge a chronicle shows.</summary>
public enum ChronicleView
{
    /// <summary>What the player knows: the campaign glossary, the quests of their journal, the scenes they played.</summary>
    Player,
    /// <summary>Everything the game master knows, secrets included.</summary>
    GameMaster,
}

/// <summary>A place in one game of the chronicle, with what is linked to it there.</summary>
/// <param name="Glossary">The player's entry for it; null when the player does not know it.</param>
/// <param name="Inhabitants">NPCs who live there or were last seen there (GM view: all; player view: those of the glossary).</param>
/// <param name="ScenesHere">Scenes that took place there (or in a place inside it).</param>
/// <param name="ScenesNaming">Other scenes whose title or summary names it.</param>
public sealed record PlaceInGame(ArchivedGame Game, ChroniclePlace Place, GlossaryPlace? Glossary, IReadOnlyList<ChroniclePerson> Inhabitants,
    IReadOnlyList<ChronicleScene> ScenesHere, IReadOnlyList<ChronicleScene> ScenesNaming, IReadOnlyList<ChronicleFact> Facts);

/// <summary>An NPC in one game of the chronicle, with what is linked to them there.</summary>
/// <param name="Glossary">The player's entry for them; null when the player does not know them.</param>
/// <param name="ScenesWith">Scenes they took part in.</param>
/// <param name="ScenesNaming">Other scenes whose title or summary names them.</param>
public sealed record PersonInGame(ArchivedGame Game, ChroniclePerson Person, GlossaryNpc? Glossary, ChroniclePlace? Place,
    IReadOnlyList<ChronicleScene> ScenesWith, IReadOnlyList<ChronicleScene> ScenesNaming, IReadOnlyList<ChronicleFact> Facts);

/// <summary>An adventure in one game of the chronicle: its scenes, where they took place, who took part.</summary>
public sealed record AdventureInGame(ArchivedGame Game, ChronicleAdventure Adventure, IReadOnlyList<ChronicleScene> Scenes,
    IReadOnlyList<ChroniclePlace> Places, IReadOnlyList<ChroniclePerson> People);

/// <summary>
/// The chronicle of one world (<see cref="ChronicleArchive.Load"/>): the games played there and what links their places,
/// people, scenes and adventures, from either view. The player's view never reads a secret: it keeps only what
/// <see cref="ChroniclePlayerView"/> (built by <see cref="PlayerKnowledge"/>) knows, and the scenes the player played.
/// </summary>
public sealed class WorldChronicle(string key, IReadOnlyList<ArchivedGame> games)
{
    public string Key { get; } = key;

    /// <summary>Most recent first.</summary>
    public IReadOnlyList<ArchivedGame> Games { get; } = games;

    /// <summary>The games matching <paramref name="game"/> (id or title, loosely); every game when null or empty.</summary>
    public IReadOnlyList<ArchivedGame> GamesNamed(string? game) =>
        string.IsNullOrWhiteSpace(game) ? Games
        : [.. Games.Where(g => g.Chronicle.GameId == game || WorldState.SameName(g.Chronicle.Title, game))];

    /// <summary>
    /// A place by name, id or content id in every game (those of <paramref name="game"/> only when given), grouped by its key
    /// across games (<see cref="GameChronicle.EntityKey"/>); in the player's view, only the games where the player knows it.
    /// Exact names first; otherwise names holding every word of the query.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<PlaceInGame>> Places(string query, ChronicleView view, string? game = null)
    {
        var matches = Match(GamesNamed(game), g => g.Chronicle.Places, p => p.Name, p => p.Id, p => p.SourceId, query,
            (g, p) => Visible(g.Chronicle, p, view));
        return [.. matches.GroupBy(m => m.Game.Chronicle.KeyOf(m.Item)).Select(group => (IReadOnlyList<PlaceInGame>)[.. group.Select(m => PlaceIn(m.Game, m.Item, view))])];
    }

    /// <summary>An NPC, as <see cref="Places"/>.</summary>
    public IReadOnlyList<IReadOnlyList<PersonInGame>> People(string query, ChronicleView view, string? game = null)
    {
        var matches = Match(GamesNamed(game), g => g.Chronicle.People, p => p.Name, p => p.Id, p => p.SourceId, query,
            (g, p) => Visible(g.Chronicle, p, view));
        return [.. matches.GroupBy(m => m.Game.Chronicle.KeyOf(m.Item)).Select(group => (IReadOnlyList<PersonInGame>)[.. group.Select(m => PersonIn(m.Game, m.Item, view))])];
    }

    /// <summary>An adventure (id or title) in every game that played it.</summary>
    public IReadOnlyList<AdventureInGame> Adventures(string query, ChronicleView view, string? game = null) =>
        [.. GamesNamed(game).SelectMany(g => g.Chronicle.Adventures
            .Where(a => a.Id == query || WorldState.SameName(a.Title, query))
            .Select(a => AdventureIn(g, a, view)))];

    /// <summary>The ended scenes of a game in the given view, in story order.</summary>
    public static IEnumerable<ChronicleScene> Scenes(ArchivedGame game) => game.Chronicle.Scenes.Where(s => s.IsEnded);

    /// <summary>Most scenes <see cref="Search"/> returns.</summary>
    public const int MaxSearchResults = 12;

    /// <summary>
    /// The ended scenes whose title or summary holds words of the query (3 letters or more), or that are linked to a place
    /// or an NPC the query names; the best matches, most recent game first then story order.
    /// </summary>
    public IReadOnlyList<(ArchivedGame Game, ChronicleScene Scene)> Search(string query, ChronicleView view, string? game = null)
    {
        var words = WorldState.NameWords(query).Where(w => w.Length >= 3 && !GameMaster.GmPrompts.CommonWords.Contains(w)).ToHashSet(StringComparer.Ordinal);
        var found = new List<(ArchivedGame Game, ChronicleScene Scene, int Score, int Order)>();
        int order = 0;
        foreach (var g in GamesNamed(game))
        {
            var c = g.Chronicle;
            var linked = c.Places.Where(p => Visible(c, p, view) && words.Count > 0 && WorldState.NameWords(p.Name).Any(words.Contains)).Select(p => p.Id)
                .Concat(c.People.Where(p => Visible(c, p, view) && words.Count > 0 && WorldState.NameWords(p.Name).Any(words.Contains)).Select(p => p.Id))
                .ToHashSet(StringComparer.Ordinal);
            foreach (var scene in Scenes(g))
            {
                int score = WorldState.NameWords($"{scene.Title} {scene.Summary}").Where(words.Contains).Distinct().Count()
                    + scene.Places.Concat(scene.People).Concat(scene.NamedPlaces).Concat(scene.NamedPeople).Count(linked.Contains);
                if (score > 0)
                    found.Add((g, scene, score, order++));
            }
        }
        return [.. found.OrderByDescending(f => f.Score).ThenBy(f => f.Order).Take(MaxSearchResults).OrderBy(f => f.Order).Select(f => (f.Game, f.Scene))];
    }

    /// <summary>Whether the view shows the place: the GM sees every place, the player those of their glossary.</summary>
    public static bool Visible(GameChronicle chronicle, ChroniclePlace place, ChronicleView view) =>
        view == ChronicleView.GameMaster || chronicle.Player.Glossary.Places.Any(p => p.Id == place.Id);

    /// <summary>Whether the view shows the NPC: the GM sees every NPC, the player those of their glossary.</summary>
    public static bool Visible(GameChronicle chronicle, ChroniclePerson person, ChronicleView view) =>
        view == ChronicleView.GameMaster || chronicle.Player.Glossary.Npcs.Any(n => n.Id == person.Id);

    private PlaceInGame PlaceIn(ArchivedGame game, ChroniclePlace place, ChronicleView view)
    {
        var c = game.Chronicle;
        // A scene in a place inside this one took place here too (a room of the inn, a street of the town).
        var within = new HashSet<string>(StringComparer.Ordinal) { place.Id };
        for (bool grown = true; grown;)
        {
            grown = false;
            foreach (var p in c.Places.Where(p => p.ParentId is { } parent && within.Contains(parent) && !within.Contains(p.Id)))
                grown |= within.Add(p.Id);
        }
        var here = Scenes(game).Where(s => s.Places.Any(within.Contains)).ToList();
        var naming = Scenes(game).Where(s => !here.Contains(s) && s.NamedPlaces.Contains(place.Id)).ToList();
        var inhabitants = c.People.Where(p => p.LocationId == place.Id && !p.Following && Visible(c, p, view)).ToList();
        string subject = Fact.LocationSubject(place.Id);
        return new PlaceInGame(game, place, c.Player.Glossary.Places.FirstOrDefault(p => p.Id == place.Id), inhabitants, here, naming,
            FactsAbout(c, subject, view));
    }

    private PersonInGame PersonIn(ArchivedGame game, ChroniclePerson person, ChronicleView view)
    {
        var c = game.Chronicle;
        var with = Scenes(game).Where(s => s.People.Contains(person.Id)).ToList();
        var naming = Scenes(game).Where(s => !with.Contains(s) && s.NamedPeople.Contains(person.Id)).ToList();
        var place = person.LocationId is { } id && c.Place(id) is { } p && Visible(c, p, view) ? p : null;
        return new PersonInGame(game, person, c.Player.Glossary.Npcs.FirstOrDefault(n => n.Id == person.Id), place, with, naming,
            FactsAbout(c, Fact.NpcSubject(person.Id), view));
    }

    private static AdventureInGame AdventureIn(ArchivedGame game, ChronicleAdventure adventure, ChronicleView view)
    {
        var c = game.Chronicle;
        var scenes = Scenes(game).Where(s => s.AdventureId == adventure.Id).ToList();
        var places = scenes.SelectMany(s => s.Places).Distinct().Select(c.Place).OfType<ChroniclePlace>().Where(p => Visible(c, p, view)).ToList();
        var people = scenes.SelectMany(s => s.People).Distinct().Select(c.Person).OfType<ChroniclePerson>().Where(p => Visible(c, p, view)).ToList();
        return new AdventureInGame(game, adventure, scenes, places, people);
    }

    /// <summary>
    /// The facts about a subject: every one for the GM; for the player, those their glossary shows (facts about a known
    /// place or NPC, <see cref="CampaignGlossary.Of"/>).
    /// </summary>
    private static List<ChronicleFact> FactsAbout(GameChronicle c, string subject, ChronicleView view)
    {
        var facts = c.Facts.Where(f => f.Subjects.Contains(subject)).ToList();
        if (view == ChronicleView.GameMaster)
            return facts;
        var shown = c.Player.Glossary.Places.SelectMany(p => p.Facts).Concat(c.Player.Glossary.Npcs.SelectMany(n => n.Facts)).ToHashSet(StringComparer.Ordinal);
        return [.. facts.Where(f => shown.Contains(f.Text))];
    }

    private static List<(ArchivedGame Game, T Item)> Match<T>(IEnumerable<ArchivedGame> games, Func<ArchivedGame, IEnumerable<T>> items,
        Func<T, string> name, Func<T, string> id, Func<T, string?> sourceId, string query, Func<ArchivedGame, T, bool> visible)
    {
        var all = games.SelectMany(g => items(g).Where(i => visible(g, i)).Select(i => (Game: g, Item: i))).ToList();
        var exact = all.Where(m => WorldState.SameName(name(m.Item), query) || id(m.Item) == query || sourceId(m.Item) == query).ToList();
        if (exact.Count > 0)
            return exact;
        var words = WorldState.NameWords(query).Where(w => !GameMaster.GmPrompts.CommonWords.Contains(w)).ToList();
        return words.Count == 0 ? [] : [.. all.Where(m => WorldState.NameWords(name(m.Item)).ToHashSet(StringComparer.Ordinal).IsSupersetOf(words))];
    }
}
