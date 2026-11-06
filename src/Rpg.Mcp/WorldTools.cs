using System.ComponentModel;
using System.Text;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Rpg.Game;
using Rpg.Game.GameMaster;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Mcp;

/// <summary>
/// Read-only MCP tools over the world of one game, for a game master model that can call tools (Claude Code): it looks up
/// what the engine's prompt only names (NPCs and places far away, old facts) and the past story the prompt only shows condensed. Answers are in the game's language. Nothing is
/// written: the GM keeps changing the world through the actions of its JSON answer. The save is read again on every call,
/// so the world is the one of the last saved turn.
/// </summary>
public sealed class WorldTools(Func<GameSession> load)
{
    [McpServerTool(Name = "list_known", Title = "List the world", ReadOnly = true, Idempotent = true)]
    [Description("Names of every NPC, place and quest of the game's world, with their state. Use the exact names with the other tools.")]
    public string ListKnown() => Run(world =>
    {
        var (session, l) = world;
        var w = session.World;
        var sb = new StringBuilder();
        sb.AppendLine(l.Pick("PNJ : ", "NPCs: ") + string.Join(", ", w.Npcs.Select(n =>
            $"{n.Name} ({string.Join(", ", new[] { n.Met ? null : l.Pick("pas rencontré", "not met"), n.Status == NpcStatus.Alive ? null : WorldActions.Label(n.Status)[l] }.OfType<string>().DefaultIfEmpty(WorldActions.Label(n.Attitude)[l]))})")));
        sb.AppendLine(l.Pick("Lieux : ", "Places: ") + string.Join(", ", w.Locations.Select(x =>
            x.Name + (x.Id == w.CurrentLocationId ? l.Pick(" (ici)", " (here)") : x.Destroyed ? $" ({WorldActions.DestroyedLabel[l]})" : x.Visited ? "" : l.Pick(" (pas visité)", " (not visited)")))));
        sb.AppendLine(l.Pick("Quêtes : ", "Quests: ") + string.Join(", ", w.Quests.Select(q => $"{q.Title} ({WorldActions.Label(q.Status)[l]})")));
        return sb.ToString().TrimEnd();
    });

    [McpServerTool(Name = "lookup_npc", Title = "Look up an NPC", ReadOnly = true, Idempotent = true)]
    [Description("Everything the game knows about an NPC: description, attitude, state, where they were seen, factions, secret (GM only), ties, what they know, what they already told the character, and the facts about them.")]
    public string LookupNpc([Description("The NPC's name (or a word of it).")] string name) => Run(world =>
    {
        var (session, l) = world;
        var npc = session.World.FindNpc(name) ?? Single(session.World.Npcs, n => n.Name, name, l, l.Pick("PNJ", "NPC"));
        var sb = new StringBuilder(GmPrompts.DescribeNpc(session.World, npc, l));
        if (!npc.Met)
            sb.Append(l.Pick(" (pas encore rencontré)", " (not met yet)"));
        AppendFacts(sb, session.World, Fact.NpcSubject(npc.Id), l);
        return sb.ToString();
    });

    [McpServerTool(Name = "lookup_location", Title = "Look up a place", ReadOnly = true, Idempotent = true)]
    [Description("Everything the game knows about a place: description, state, secret (GM only), what contains it, the places inside it or reachable from it with the travel, the NPCs found there, and the facts about it.")]
    public string LookupLocation([Description("The place's name (or a word of it).")] string name) => Run(world =>
    {
        var (session, l) = world;
        var w = session.World;
        var place = w.FindLocation(name) ?? Single(w.Locations, x => x.Name, name, l, l.Pick("lieu", "place"));
        var sb = new StringBuilder();
        var state = string.Join(", ", new[]
        {
            place.Id == w.CurrentLocationId ? l.Pick("le personnage y est", "the character is here") : null,
            place.Visited ? null : l.Pick("pas encore visité", "not visited yet"),
            place.Destroyed ? WorldActions.DestroyedLabel[l] : null,
        }.OfType<string>());
        sb.AppendLine($"{place.Name}{(state.Length > 0 ? $" ({state})" : "")} : {place.Description}");
        if (place.Secret is { } secret)
            sb.AppendLine(l.Pick("Secret (MJ) : ", "Secret (GM): ") + secret);
        if (w.Ancestors(place).ToList() is { Count: > 0 } ancestors)
            sb.AppendLine(l.Pick("Situé dans : ", "Located in: ") + string.Join(" > ", ancestors.Select(a => a.Name)));
        if (w.Nearby(place).ToList() is { Count: > 0 } nearby)
            sb.AppendLine(l.Pick("Accès : ", "Ways: ") + string.Join(", ", nearby.Select(n => n.Place.Name + (string.IsNullOrEmpty(n.Travel) ? "" : $" ({n.Travel})"))));
        if (w.Npcs.Where(n => n.LocationId == place.Id).ToList() is { Count: > 0 } npcs)
            sb.AppendLine(l.Pick("PNJ : ", "NPCs: ") + string.Join(", ", npcs.Select(n => n.Name + (n.Status == NpcStatus.Alive ? "" : $" ({WorldActions.Label(n.Status)[l]})"))));
        AppendFacts(sb, w, Fact.LocationSubject(place.Id), l);
        return sb.ToString().TrimEnd();
    });

    [McpServerTool(Name = "find_route", Title = "Find a way", ReadOnly = true, Idempotent = true)]
    [Description("The shortest known way between two places, stage by stage with the travel (the same the engine follows for the travel action).")]
    public string FindRoute(
        [Description("Destination place.")] string to,
        [Description("Starting place; the character's current place when omitted.")] string? from = null) => Run(world =>
    {
        var (session, l) = world;
        var w = session.World;
        var start = from is { Length: > 0 } ? w.FindLocation(from) ?? Single(w.Locations, x => x.Name, from, l, l.Pick("lieu", "place"))
            : w.CurrentLocation ?? throw new McpException("The current place is not set.");
        var end = w.FindLocation(to) ?? Single(w.Locations, x => x.Name, to, l, l.Pick("lieu", "place"));
        return w.Route(start, end) switch
        {
            null => l.Pick($"Aucun chemin connu de {start.Name} à {end.Name}.", $"No known way from {start.Name} to {end.Name}."),
            [] => l.Pick($"{start.Name} : c'est le même lieu.", $"{start.Name}: it is the same place."),
            var stages => start.Name + string.Concat(stages.Select(s => " → " + s.Place.Name + (s.Travel.Length > 0 ? $" ({s.Travel})" : ""))),
        };
    });

    [McpServerTool(Name = "search_facts", Title = "Search facts", ReadOnly = true, Idempotent = true)]
    [Description("The established facts of the game (canon of the world and facts recorded during play) containing words of the query or about a subject named in it.")]
    public string SearchFacts([Description("Words to look for, e.g. a name or a topic (\"chalice\", \"Varek\").")] string query) => Run(world =>
    {
        var (session, l) = world;
        var w = session.World;
        var words = Words(query).Where(x => x.Length >= 3).ToHashSet(StringComparer.Ordinal);
        var subjects = GmPrompts.Mentioned(w, [query]);
        var found = w.Facts.Where(f => f.Subjects.Any(subjects.Contains) || Words(f.Text).Any(words.Contains)).ToList();
        return found.Count == 0
            ? l.Pick("Aucun fait trouvé.", "No fact found.")
            : string.Join("\n", found.Select(f => "- " + Describe(w, f)));
    });

    /// <summary>Most chapters and scenes returned by <see cref="SearchStory"/>.</summary>
    public const int MaxStoryResults = 8;

    [McpServerTool(Name = "search_story", Title = "Search the story", ReadOnly = true, Idempotent = true)]
    [Description("Past chapters and scenes of the game (their summaries, also those the prompt only shows condensed) containing words of the query or naming an NPC, place or quest named in it: what happened, who promised what, where. The best matches, in story order.")]
    public string SearchStory([Description("Words to look for, e.g. a name or a topic (\"Varek\", \"debt\", \"chalice\").")] string query) => Run(world =>
    {
        var (session, l) = world;
        var w = session.World;
        var words = Words(query).Where(x => x.Length >= 3).ToHashSet(StringComparer.Ordinal);
        var subjects = GmPrompts.Mentioned(w, [query]);
        int Score(string? title, string summary) =>
            Words($"{title} {summary}").Where(words.Contains).Distinct().Count()
            + GmPrompts.Mentioned(w, [title ?? "", summary]).Count(subjects.Contains);

        var entries = new List<(double Order, int Score, string Text)>();
        foreach (var chapter in session.Story.Chapters)
        {
            if (chapter.Summary is { } chapterSummary && Score(chapter.Title, chapterSummary) is > 0 and var chapterScore)
                // After its scenes.
                entries.Add((chapter.Scenes.Select(s => s.Number).DefaultIfEmpty(0).Max() + 0.5, chapterScore,
                    l.Pick($"Chapitre {chapter.Number} « {chapter.Title} » (résumé) : ", $"Chapter {chapter.Number} \"{chapter.Title}\" (summary): ") + chapterSummary));
            foreach (var scene in chapter.Scenes)
                if (scene.Summary is { } summary && Score(scene.Title, summary) is > 0 and var score)
                    entries.Add((scene.Number, score,
                        l.Pick($"Scène {scene.Number} « {scene.Title} » (chapitre {chapter.Number}) : ", $"Scene {scene.Number} \"{scene.Title}\" (chapter {chapter.Number}): ") + summary));
        }
        return entries.Count == 0
            ? l.Pick("Rien de tel dans l'histoire passée.", "Nothing like that in the past story.")
            : string.Join("\n", entries.OrderByDescending(e => e.Score).ThenByDescending(e => e.Order).Take(MaxStoryResults)
                .OrderBy(e => e.Order).Select(e => "- " + e.Text));
    });

    [McpServerTool(Name = "read_chapter", Title = "Read a chapter", ReadOnly = true, Idempotent = true)]
    [Description("A chapter of the game in detail: its summary and the summary of each of its ended scenes (the prompt only shows old chapters condensed, and the start of a long chapter condensed).")]
    public string ReadChapter([Description("Chapter number; the current chapter when omitted.")] int? number = null) => Run(world =>
    {
        var (session, l) = world;
        var story = session.Story;
        var chapter = number is { } n
            ? story.Chapters.FirstOrDefault(c => c.Number == n) ?? throw new McpException(l.Pick(
                $"Pas de chapitre {n} : la partie en compte {story.Chapters.Count}.", $"No chapter {n}: the game has {story.Chapters.Count}."))
            : story.CurrentChapter;
        var sb = new StringBuilder();
        sb.AppendLine(l.Pick($"Chapitre {chapter.Number}", $"Chapter {chapter.Number}")
            + (chapter.Title is { } title ? l.Pick($" « {title} »", $" \"{title}\"") : "")
            + (chapter.IsEnded ? "" : l.Pick(" (en cours)", " (current)")));
        if (chapter.Summary is { } summary)
            sb.AppendLine(l.Pick("Résumé : ", "Summary: ") + summary);
        var scenes = chapter.Scenes.Where(s => s.IsEnded).ToList();
        if (scenes.Count == 0)
            sb.AppendLine(l.Pick("Aucune scène terminée.", "No ended scene."));
        foreach (var scene in scenes)
            sb.AppendLine(l.Pick($"- Scène {scene.Number} « {scene.Title} » : ", $"- Scene {scene.Number} \"{scene.Title}\": ") + scene.Summary);
        return sb.ToString().TrimEnd();
    });

    private static void AppendFacts(StringBuilder sb, WorldState world, string subject, Language l)
    {
        var facts = world.Facts.Where(f => f.Subjects.Contains(subject)).ToList();
        if (facts.Count == 0)
            return;
        sb.AppendLine();
        sb.AppendLine(l.Pick("Faits :", "Facts:"));
        foreach (var fact in facts)
            sb.AppendLine("- " + Describe(world, fact));
    }

    private static string Describe(WorldState world, Fact fact)
    {
        var about = fact.Subjects.Select(world.SubjectName).OfType<string>().ToList();
        return fact.Text + (about.Count > 0 ? $" [{string.Join(", ", about)}]" : "");
    }

    /// <summary>The one item whose name has a word of <paramref name="name"/>; an error listing the candidates otherwise.</summary>
    private static T Single<T>(IEnumerable<T> items, Func<T, string> nameOf, string name, Language l, string what)
    {
        var words = Words(name).Where(w => w.Length >= 3).ToHashSet(StringComparer.Ordinal);
        var matches = items.Where(i => Words(nameOf(i)).Any(words.Contains)).ToList();
        return matches.Count == 1
            ? matches[0]
            : throw new McpException(matches.Count == 0
                ? l.Pick($"Aucun {what} nommé « {name} ». Voir list_known.", $"No {what} named \"{name}\". See list_known.")
                : l.Pick($"Plusieurs {what}s correspondent à « {name} » : {string.Join(", ", matches.Select(nameOf))}.",
                    $"Several {what}s match \"{name}\": {string.Join(", ", matches.Select(nameOf))}."));
    }

    private static IEnumerable<string> Words(string text) =>
        System.Text.RegularExpressions.Regex.Split(text, @"[^\p{L}\p{N}]+").Select(TextKeys.Normalize).Where(w => w.Length > 0);

    private string Run(Func<(GameSession Session, Language Language), string> action)
    {
        GameSession session;
        try
        {
            session = load();
        }
        catch (LocalizedException ex)
        {
            throw new McpException(ex.Text.English, ex);
        }
        return action((session, session.Language));
    }
}
