using Rpg.Game.Settings;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game;

/// <summary>
/// What the player knows of their game, and nothing more: the one filter every player view goes through (the journal, the
/// world map, the export of a game). It reads the save and leaves out what only the GM knows — secrets of places, NPCs and
/// factions, hidden items, places and NPCs never heard of, ties between NPCs, threats, the adventure's script — so that a new
/// player view cannot leak them by reading the world itself.
/// </summary>
public static class PlayerKnowledge
{
    /// <summary>The player's journal of <paramref name="session"/>.</summary>
    public static PlayerJournal Journal(GameSession session)
    {
        var story = session.Story;
        var quests = session.World.Quests
            .Select(q => new JournalQuest(q.Id, q.Title, q.Status, [.. q.Notes],
                [.. session.World.Facts.Where(f => f.Subjects.Contains(Fact.QuestSubject(q.Id))).Select(f => f.Text)]))
            // Open quests first, then the closed ones, each in the order they were given.
            .OrderBy(q => q.Status == QuestStatus.Active ? 0 : 1)
            .ToList();
        var chapters = story.Chapters
            .Select(c => new JournalChapter(c.Number, c.Title, c.Summary, c.Digest, c.DigestedScenes,
                [.. c.Scenes.Select(s => new JournalScene(s.Number, s.Title, s.Summary, s.StartedAt))]))
            .ToList();
        return new PlayerJournal(CampaignGlossary.Of(session.World), quests, story.Chronicle, story.ChronicledChapters, chapters,
            [.. story.Notes], story.Time);
    }

    /// <summary>
    /// The world map as the player knows it: the places of the glossary, the ways between them (links and nesting), where
    /// the character is. Places only heard of are on it, marked; ways lead only between known places.
    /// </summary>
    public static PlayerMap Map(GameSession session)
    {
        var world = session.World;
        var known = world.Locations.Where(p => p.InGlossary).ToList();
        var ids = known.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var places = known.Select(p => new MapPlace(p.Id, p.Name, p.Kind, p.Visited, p.Id == world.CurrentLocationId, p.Destroyed,
            p.ParentId is { } parent && ids.Contains(parent) ? parent : null)).ToList();
        var ways = new List<MapWay>();
        var seen = new HashSet<(string, string)>();
        foreach (var place in known)
            foreach (var (other, travel) in world.Nearby(place))
            {
                // Nesting is drawn by the parent, not as a way.
                if (!ids.Contains(other.Id) || other.ParentId == place.Id || place.ParentId == other.Id)
                    continue;
                var key = string.CompareOrdinal(place.Id, other.Id) < 0 ? (place.Id, other.Id) : (other.Id, place.Id);
                if (seen.Add(key))
                    ways.Add(new MapWay(key.Item1, key.Item2, string.IsNullOrEmpty(travel) ? null : travel));
            }
        return new PlayerMap(places, ways, world.CurrentLocationId is { } here && ids.Contains(here) ? here : null);
    }

    /// <summary>
    /// The game as a story to read or share, in Markdown: its title and hero, then what the player saw (<see cref="GameHistory"/>):
    /// the GM's narration as paragraphs, the player's inputs as quotes, rolls and fight lines in italics, the engine's notes
    /// in small print; each chapter's summary closes it. Warnings and the GM's secrets are left out. In the game's language.
    /// </summary>
    /// <param name="hero">The hero's name, for the player's lines.</param>
    /// <param name="details">Rolls, fight lines and notes too; false: the narration and the player's words only.</param>
    public static string Story(GameSession session, string hero, bool details = true)
    {
        var l = session.Language;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"# {Escape(session.Title)}").AppendLine();
        var subtitle = new List<string> { l.Pick($"Avec {hero}", $"With {hero}") };
        if (session.Setting?.Campaign is { } campaign)
            subtitle.Add(campaign.Title[l]);
        else if (session.Setting?.Adventures.FirstOrDefault() is { } adventure)
            subtitle.Add(adventure.Title[l]);
        subtitle.Add(World.GameTime.Describe(session.Story.Time)[l]);
        sb.AppendLine($"*{Escape(string.Join(" — ", subtitle))}*").AppendLine();
        foreach (var (gameEvent, output) in GameHistory.ReplayEvents(session))
        {
            var text = output.Text[l].Trim();
            if (text.Length == 0)
                continue;
            switch (output.Kind)
            {
                case GameOutputKind.Narration:
                    sb.AppendLine(Escape(text)).AppendLine();
                    break;
                case GameOutputKind.Player:
                    sb.AppendLine($"> **{Escape(hero)}** — {Escape(text).Replace("\n", "\n> ")}").AppendLine();
                    break;
                case GameOutputKind.Roll or GameOutputKind.Encounter when details:
                    sb.AppendLine($"*{Escape(text).Replace("\n", "*  \n*")}*").AppendLine();
                    break;
                case GameOutputKind.Note when details && gameEvent is not (SceneEnded or ChapterEnded):
                    sb.AppendLine($"<small>{Escape(text)}</small>").AppendLine();
                    break;
            }
            if (gameEvent is ChapterEnded chapter)
            {
                sb.AppendLine("---").AppendLine();
                sb.AppendLine($"## {l.Pick("Chapitre", "Chapter")} {chapter.Number}{(chapter.Title is { Length: > 0 } title ? $" — {Escape(title)}" : "")}").AppendLine();
                sb.AppendLine($"*{Escape(chapter.Summary.Trim())}*").AppendLine();
                sb.AppendLine("---").AppendLine();
            }
            else if (gameEvent is SceneEnded)
                sb.AppendLine("<p align=\"center\">⁂</p>").AppendLine();
        }
        return sb.ToString().TrimEnd() + Environment.NewLine;
    }

    /// <summary>Text with the characters Markdown would read as markup (at the start of a line, emphasis, HTML) made plain.</summary>
    private static string Escape(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text.Replace("\\", "\\\\").Replace("*", "\\*").Replace("_", "\\_").Replace("<", "&lt;"),
            @"(?m)^(\s*)([#>\-+]|\d+\.)", "$1\\$2");

    /// <summary>The longest note the player may write.</summary>
    public const int MaxNoteLength = 2000;

    /// <summary>Notes kept at most per game.</summary>
    public const int MaxNotes = 200;

    /// <summary>
    /// Writes one of the player's own notes: <paramref name="index"/> null adds one, otherwise the note at that index is
    /// replaced, or removed when <paramref name="text"/> is empty. The GM never reads them. Returns the notes after.
    /// </summary>
    /// <exception cref="LocalizedException">Unknown note, text too long, too many notes, or an empty new note.</exception>
    public static IReadOnlyList<PlayerNote> WriteNote(GameSession session, int? index, string? text)
    {
        var notes = session.Story.Notes;
        text = (text ?? "").Trim();
        if (text.Length > MaxNoteLength)
            throw new LocalizedException($"{MaxNoteLength} caractères au plus.", $"{MaxNoteLength} characters at most.");
        if (index is null)
        {
            if (text.Length == 0)
                throw new LocalizedException("La note est vide.", "The note is empty.");
            if (notes.Count >= MaxNotes)
                throw new LocalizedException($"{MaxNotes} notes au plus par partie.", $"{MaxNotes} notes at most per game.");
            notes.Add(new PlayerNote(text, session.Story.Time));
        }
        else if (index < 0 || index >= notes.Count)
            throw new LocalizedException($"Note inconnue : {index}.", $"Unknown note: {index}.");
        else if (text.Length == 0)
            notes.RemoveAt(index.Value);
        else
            notes[index.Value] = notes[index.Value] with { Text = text };
        return notes;
    }
}

/// <summary>
/// The player's journal: the campaign glossary (places and NPCs), the quests, the story as it was summarized (chronicle,
/// chapters, scenes) and the player's own notes. <paramref name="Time"/> = the game's clock now.
/// </summary>
public sealed record PlayerJournal(CampaignGlossary Glossary, IReadOnlyList<JournalQuest> Quests, string? Chronicle, int ChronicledChapters,
    IReadOnlyList<JournalChapter> Chapters, IReadOnlyList<PlayerNote> Notes, long Time);

/// <param name="Facts">Facts recorded about the quest during the game.</param>
public sealed record JournalQuest(string Id, string Title, QuestStatus Status, IReadOnlyList<string> Notes, IReadOnlyList<string> Facts);

/// <param name="Summary">Null while the chapter goes on.</param>
/// <param name="Digest">The first <paramref name="DigestedScenes"/> scenes told in one text (a long chapter).</param>
public sealed record JournalChapter(int Number, string? Title, string? Summary, string? Digest, int DigestedScenes, IReadOnlyList<JournalScene> Scenes);

/// <param name="Summary">Null while the scene goes on.</param>
/// <param name="StartedAt">Game time when it started; null in older saves.</param>
public sealed record JournalScene(int Number, string? Title, string? Summary, long? StartedAt);

/// <summary>The world map as the player knows it (<see cref="PlayerKnowledge.Map"/>).</summary>
/// <param name="Here">Id of the place where the character is; null when not on the map.</param>
public sealed record PlayerMap(IReadOnlyList<MapPlace> Places, IReadOnlyList<MapWay> Ways, string? Here);

/// <param name="Visited">The character has been there; false: only heard of.</param>
/// <param name="Within">Id of the known place containing it.</param>
public sealed record MapPlace(string Id, string Name, LocationKind Kind, bool Visited, bool Here, bool Destroyed, string? Within);

/// <summary>A known way between two known places (both directions), with its travel when known.</summary>
public sealed record MapWay(string From, string To, string? Travel);
