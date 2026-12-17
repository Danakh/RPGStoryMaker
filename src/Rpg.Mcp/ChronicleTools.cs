using System.ComponentModel;
using System.Text;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Rpg.Game.Chronicle;
using Rpg.Game.GameMaster;
using Rpg.Game.Storage;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Mcp;

/// <summary>
/// Read-only MCP tools over the world chronicles (<see cref="ChronicleArchive"/>): every game played in a world leaves there
/// its places, people, scenes and adventures, linked together, with the player's knowledge and the game master's secrets.
/// For an author writing for that world, or a game master looking back on it. Labels in English; the games' texts in their
/// own language. The archive is read again on every call.
/// </summary>
/// <param name="defaultWorld">The world used when a tool is called without one (the world server's game); null: required.</param>
public sealed class ChronicleTools(IDocumentStore store, Func<string?>? defaultWorld = null)
{
    private const string ViewDescription =
        "\"player\": only what the player knows (their glossary, journal and the scenes they played); \"gm\": everything, secrets included. Default \"gm\".";

    private const string WorldDescription = "The world's key or title, as chronicle_worlds lists it.";

    [McpServerTool(Name = "chronicle_worlds", Title = "Worlds of the chronicle", ReadOnly = true, Idempotent = true)]
    [Description("The worlds games were played in, with how many games and scenes their chronicle holds. Start here.")]
    public string Worlds()
    {
        var worlds = new ChronicleArchive(store).Worlds();
        return worlds.Count == 0
            ? "No game was played yet: the chronicle is empty."
            : string.Join("\n", worlds.Select(w => $"- {w.Key}{(w.Title is { } t ? $" ({t})" : "")}: {w.Games} game(s), {w.Scenes} ended scene(s)"));
    }

    [McpServerTool(Name = "chronicle_games", Title = "Games of a world", ReadOnly = true, Idempotent = true)]
    [Description("The games played in a world, most recent first: hero, language, campaign, adventures completed, left or under way, scenes, and whether the game was deleted (its chronicle stays). Each game's story is its own: never the truth of another game.")]
    public string Games([Description(WorldDescription)] string? world = null) => Run(world, chronicle =>
    {
        var sb = new StringBuilder();
        foreach (var game in chronicle.Games)
        {
            var c = game.Chronicle;
            sb.Append($"- \"{c.Title}\" [{c.GameId}]");
            sb.Append(string.Concat(new[]
            {
                c.Hero is { } hero ? $", hero {hero}" : null,
                $", {c.Language.Code()}",
                c.CampaignTitle is { } campaign ? $", campaign {campaign}" : null,
                $", turn {c.Turn}, {c.Scenes.Count(s => s.IsEnded)} ended scene(s), {GameTime.Describe(c.Time).English}",
                c.ParentGame is { } parent ? $", branch of {parent}" : null,
                game.Deleted ? ", deleted" : null,
            }.OfType<string>()));
            sb.AppendLine();
            if (c.Adventures.Count > 0)
                sb.AppendLine("  Adventures: " + string.Join(", ", c.Adventures.Select(a => $"{a.Title} [{a.Id}] ({Label(a.State)})")));
            if (c.Here is { } here && c.Place(here) is { } place)
                sb.AppendLine($"  Now at: {place.Name}");
        }
        return sb.ToString().TrimEnd();
    });

    [McpServerTool(Name = "chronicle_place", Title = "A place in the chronicle", ReadOnly = true, Idempotent = true)]
    [Description("Everything the chronicle links to a place, game by game: its description and state, what contains it and what it contains, the people who live there, the scenes that took place there (or in a place inside it) and those that name it, the facts about it; in the GM view also its secret and hidden items.")]
    public string Place(
        [Description("The place's name, id or content id (or words of its name).")] string name,
        [Description(WorldDescription)] string? world = null,
        [Description(ViewDescription)] string? view = null,
        [Description("Only this game (id or title); every game when omitted.")] string? game = null) => Run(world, chronicle =>
    {
        var v = ParseView(view);
        var groups = chronicle.Places(name, v, game);
        if (groups.Count == 0)
            return $"No place named \"{name}\"{(v == ChronicleView.Player ? " known to the player" : "")} in the chronicle of {chronicle.Key}.";
        var sb = new StringBuilder();
        foreach (var group in groups)
        {
            var first = group[0];
            sb.AppendLine($"## {first.Place.Name} ({(first.Place.SourceId is { } source ? $"content id {source}" : "created in play")})");
            foreach (var entry in group)
                AppendPlace(sb, entry, v);
        }
        return sb.ToString().TrimEnd();
    });

    [McpServerTool(Name = "chronicle_person", Title = "A person in the chronicle", ReadOnly = true, Idempotent = true)]
    [Description("Everything the chronicle links to an NPC, game by game: description, state, where they live or were last seen, what they told the character, the scenes they took part in and those that name them, the facts about them; in the GM view also their secret, notes, what they know, factions and ties.")]
    public string Person(
        [Description("The NPC's name, id or content id (or words of their name).")] string name,
        [Description(WorldDescription)] string? world = null,
        [Description(ViewDescription)] string? view = null,
        [Description("Only this game (id or title); every game when omitted.")] string? game = null) => Run(world, chronicle =>
    {
        var v = ParseView(view);
        var groups = chronicle.People(name, v, game);
        if (groups.Count == 0)
            return $"No NPC named \"{name}\"{(v == ChronicleView.Player ? " known to the player" : "")} in the chronicle of {chronicle.Key}.";
        var sb = new StringBuilder();
        foreach (var group in groups)
        {
            var first = group[0];
            sb.AppendLine($"## {first.Person.Name} ({(first.Person.SourceId is { } source ? $"content id {source}" : "created in play")})");
            foreach (var entry in group)
                AppendPerson(sb, entry, v);
        }
        return sb.ToString().TrimEnd();
    });

    [McpServerTool(Name = "chronicle_adventure", Title = "An adventure in the chronicle", ReadOnly = true, Idempotent = true)]
    [Description("How an adventure went in each game that played it: completed, left or under way, its scenes in order with their summaries, the places they took place in and the people who took part.")]
    public string Adventure(
        [Description("The adventure's id or title.")] string adventure,
        [Description(WorldDescription)] string? world = null,
        [Description(ViewDescription)] string? view = null,
        [Description("Only this game (id or title); every game when omitted.")] string? game = null) => Run(world, chronicle =>
    {
        var v = ParseView(view);
        var found = chronicle.Adventures(adventure, v, game);
        if (found.Count == 0)
            return $"No game of {chronicle.Key} played the adventure \"{adventure}\". See chronicle_games.";
        var sb = new StringBuilder();
        foreach (var entry in found)
        {
            var c = entry.Game.Chronicle;
            sb.AppendLine($"### {entry.Adventure.Title} in {GameLabel(entry.Game)}: {Label(entry.Adventure.State)}");
            if (entry.Places.Count > 0)
                sb.AppendLine("Places: " + string.Join(", ", entry.Places.Select(p => p.Name)));
            if (entry.People.Count > 0)
                sb.AppendLine("People: " + string.Join(", ", entry.People.Select(p => PersonLabel(p, v))));
            AppendScenes(sb, "Scenes", c, entry.Scenes, v, withAdventure: false);
            sb.AppendLine();
        }
        return sb.ToString().TrimEnd();
    });

    [McpServerTool(Name = "chronicle_search", Title = "Search the chronicle", ReadOnly = true, Idempotent = true)]
    [Description("The scenes of a world's games whose title or summary holds words of the query, or that are linked to a place or an NPC it names: what happened, where, with whom. The best matches.")]
    public string Search(
        [Description("Words to look for: a name, a topic (\"Varek\", \"debt\", \"chalice\").")] string query,
        [Description(WorldDescription)] string? world = null,
        [Description(ViewDescription)] string? view = null,
        [Description("Only this game (id or title); every game when omitted.")] string? game = null) => Run(world, chronicle =>
    {
        var v = ParseView(view);
        var found = chronicle.Search(query, v, game);
        if (found.Count == 0)
            return "Nothing like that in the chronicle.";
        var sb = new StringBuilder();
        foreach (var byGame in found.GroupBy(f => f.Game))
            AppendScenes(sb, $"In {GameLabel(byGame.Key)}", byGame.Key.Chronicle, [.. byGame.Select(f => f.Scene)], v, withAdventure: true);
        return sb.ToString().TrimEnd();
    });

    private static void AppendPlace(StringBuilder sb, PlaceInGame entry, ChronicleView view)
    {
        var c = entry.Game.Chronicle;
        var place = entry.Place;
        sb.AppendLine($"### In {GameLabel(entry.Game)}");
        if (view == ChronicleView.Player)
        {
            // Only the player's glossary: never the world itself.
            var known = entry.Glossary!;
            sb.AppendLine($"{known.Name}{(known.Visited ? "" : " (heard of, not visited)")}{(known.Destroyed ? " (destroyed)" : "")}: {known.Description}");
            if (known.Within is { } within)
                sb.AppendLine($"Within: {within}");
            if (known.Contains.Count > 0)
                sb.AppendLine("Contains: " + string.Join(", ", known.Contains));
            if (known.Ways.Count > 0)
                sb.AppendLine("Ways: " + string.Join(", ", known.Ways.Select(w => w.Place + (w.Travel is { } t ? $" ({t})" : ""))));
            if (known.Npcs.Count > 0)
                sb.AppendLine("People met there: " + string.Join(", ", known.Npcs));
        }
        else
        {
            var state = string.Join(", ", new[]
            {
                place.Id == c.Here ? "the character is here" : null,
                place.Visited ? "visited" : place.InGlossary ? "the player heard of it" : "unknown to the player",
                place.Destroyed ? WorldActions.DestroyedLabel.English : null,
            }.OfType<string>());
            sb.AppendLine($"{place.Name} ({state}): {place.Description}");
            if (place.Secret is { } secret)
                sb.AppendLine($"Secret (GM): {secret}");
            if (place.ParentId is { } parent && c.Place(parent) is { } container)
                sb.AppendLine($"Within: {container.Name}");
            if (c.Places.Where(p => p.ParentId == place.Id).ToList() is { Count: > 0 } inside)
                sb.AppendLine("Contains: " + string.Join(", ", inside.Select(p => p.Name)));
            if (place.Ways.Select(w => (Place: c.Place(w.To), w.Travel)).Where(w => w.Place is not null).ToList() is { Count: > 0 } ways)
                sb.AppendLine("Ways: " + string.Join(", ", ways.Select(w => w.Place!.Name + (w.Travel is { } t ? $" ({t})" : ""))));
            if (place.HiddenItems.Count > 0)
                sb.AppendLine("Hidden items (GM): " + string.Join(", ", place.HiddenItems));
            if (entry.Inhabitants.Count > 0)
                sb.AppendLine("People there: " + string.Join(", ", entry.Inhabitants.Select(p => PersonLabel(p, view))));
        }
        AppendFacts(sb, entry.Facts);
        AppendScenes(sb, "Scenes here", c, entry.ScenesHere, view, withAdventure: true);
        AppendScenes(sb, "Scenes naming it", c, entry.ScenesNaming, view, withAdventure: true);
        sb.AppendLine();
    }

    private static void AppendPerson(StringBuilder sb, PersonInGame entry, ChronicleView view)
    {
        var c = entry.Game.Chronicle;
        var person = entry.Person;
        sb.AppendLine($"### In {GameLabel(entry.Game)}");
        if (view == ChronicleView.Player)
        {
            var known = entry.Glossary!;
            var state = string.Join(", ", new[]
            {
                known.Met ? known.Attitude is { } attitude ? WorldActions.Label(attitude).English : null : "heard of, not met",
                known.Status == NpcStatus.Alive ? null : WorldActions.Label(known.Status).English,
                known.Companion ? "companion" : known.WithCharacter ? "goes along with the character" : null,
            }.OfType<string>());
            sb.AppendLine($"{known.Name}{(state.Length > 0 ? $" ({state})" : "")}: {known.Description}");
            if (known.SeenAt is { } seen)
                sb.AppendLine($"Last seen at: {seen}");
            if (known.Told.Count > 0)
                sb.AppendLine("Told the character: " + string.Join(" | ", known.Told));
        }
        else
        {
            sb.AppendLine($"{person.Name} ({PersonState(person)}): {person.Description}");
            if (entry.Place is { } place)
                sb.AppendLine($"{(person.Following ? "With the character, at" : "Lives at or last seen at")}: {place.Name}");
            if (person.Secret is { } secret)
                sb.AppendLine($"Secret (GM): {secret}");
            if (person.Factions.Count > 0)
                sb.AppendLine("Factions (GM): " + string.Join(", ", person.Factions.Select(f => c.Factions.FirstOrDefault(x => x.Id == f)?.Name ?? f)));
            if (person.Relations.Count > 0)
                sb.AppendLine("Ties (GM): " + string.Join(", ", person.Relations.Select(r => $"{c.Person(r.Npc)?.Name ?? r.Npc}: {r.Relation}")));
            if (person.Knows.Count > 0)
                sb.AppendLine("Knows (GM): " + string.Join(" | ", person.Knows));
            if (person.Told.Count > 0)
                sb.AppendLine("Told the character: " + string.Join(" | ", person.Told.Select(t => t.Text)));
            if (person.Notes.Count > 0)
                sb.AppendLine("GM notes: " + string.Join(" | ", person.Notes));
        }
        AppendFacts(sb, entry.Facts);
        AppendScenes(sb, "Scenes with them", c, entry.ScenesWith, view, withAdventure: true);
        AppendScenes(sb, "Scenes naming them", c, entry.ScenesNaming, view, withAdventure: true);
        sb.AppendLine();
    }

    private static void AppendFacts(StringBuilder sb, IReadOnlyList<ChronicleFact> facts)
    {
        if (facts.Count > 0)
            sb.AppendLine("Facts: " + string.Join(" | ", facts.Select(f => f.Text)));
    }

    /// <summary>Scenes with their time, adventure, places and people (those the view shows) and summary.</summary>
    private static void AppendScenes(StringBuilder sb, string heading, GameChronicle c, IReadOnlyList<ChronicleScene> scenes, ChronicleView view, bool withAdventure)
    {
        if (scenes.Count == 0)
            return;
        sb.AppendLine($"{heading}:");
        foreach (var scene in scenes)
        {
            var where = scene.Places.Select(c.Place).OfType<ChroniclePlace>().Where(p => WorldChronicle.Visible(c, p, view)).Select(p => p.Name).ToList();
            var who = scene.People.Select(c.Person).OfType<ChroniclePerson>().Where(p => WorldChronicle.Visible(c, p, view)).Select(p => p.Name).ToList();
            var details = string.Join("; ", new[]
            {
                scene.StartedAt is { } time ? GameTime.Describe(time).English : null,
                withAdventure && scene.AdventureId is { } id ? "adventure " + (c.Adventures.FirstOrDefault(a => a.Id == id)?.Title ?? id) : null,
                where.Count > 0 ? "at " + string.Join(", ", where) : null,
                who.Count > 0 ? "with " + string.Join(", ", who) : null,
            }.OfType<string>());
            sb.AppendLine($"- Chapter {scene.Chapter}, scene {scene.Number} \"{scene.Title}\"{(details.Length > 0 ? $" ({details})" : "")}: {scene.Summary}");
        }
    }

    private static string GameLabel(ArchivedGame game) =>
        $"game \"{game.Chronicle.Title}\" [{game.Chronicle.GameId}]{(game.Chronicle.Hero is { } hero ? $", hero {hero}" : "")}{(game.Deleted ? ", deleted" : "")}";

    private static string PersonLabel(ChroniclePerson person, ChronicleView view) =>
        view == ChronicleView.Player
            ? person.Name + (person.Status == NpcStatus.Alive ? "" : $" ({WorldActions.Label(person.Status).English})")
            : $"{person.Name} ({PersonState(person)})";

    private static string PersonState(ChroniclePerson person) => string.Join(", ", new[]
    {
        person.Status == NpcStatus.Alive ? WorldActions.Label(person.Attitude).English : WorldActions.Label(person.Status).English,
        person.Companion ? "companion" : person.Following ? "follows the character" : null,
        person.Met ? null : person.InGlossary ? "heard of, not met" : "unknown to the player",
    }.OfType<string>());

    private static string Label(ChronicleAdventureState state) => state switch
    {
        ChronicleAdventureState.Current => "under way",
        ChronicleAdventureState.Completed => "completed",
        _ => "left unfinished",
    };

    private static ChronicleView ParseView(string? view) => view?.Trim().ToLowerInvariant() switch
    {
        null or "" or "gm" or "mj" or "game master" or "gamemaster" => ChronicleView.GameMaster,
        "player" or "joueur" => ChronicleView.Player,
        _ => throw new McpException($"Unknown view \"{view}\": \"player\" or \"gm\"."),
    };

    private string Run(string? world, Func<WorldChronicle, string> action)
    {
        var key = string.IsNullOrWhiteSpace(world) ? defaultWorld?.Invoke() : world;
        if (string.IsNullOrWhiteSpace(key))
            throw new McpException("Name the world (see chronicle_worlds).");
        var chronicle = new ChronicleArchive(store).Load(key)
            ?? throw new McpException($"No game was played in \"{key}\". See chronicle_worlds.");
        return action(chronicle);
    }
}
