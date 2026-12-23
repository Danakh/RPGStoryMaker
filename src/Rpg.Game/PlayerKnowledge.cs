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
    /// the character is. Places only heard of are on it, marked; ways lead only between known places. A place of the content
    /// keeps where its author drew it (<see cref="SettingLocation.MapPosition"/>, read from the game's copy of the content),
    /// the others are drawn by the <see cref="WorldCartographer"/> from the whole world, so that no place moves when the player
    /// discovers another.
    /// </summary>
    public static PlayerMap Map(GameSession session)
    {
        var world = session.World;
        var positions = Positions(session);
        var known = world.Locations.Where(p => p.InGlossary).ToList();
        var ids = known.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var places = known.Select(p => new MapPlace(p.Id, p.Name, p.Kind, p.Visited, p.Id == world.CurrentLocationId, p.Destroyed,
            world.Ancestors(p).FirstOrDefault(a => ids.Contains(a.Id))?.Id, PositionOf(p))
        {
            Description = p.Description,
            Terrain = world.TerrainOf(p),
        }).ToList();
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

        // A place inside another has no position: it is found through that one, unless the player never heard of it.
        MapPosition? PositionOf(Location place)
        {
            if (positions.TryGetValue(place.Id, out var own))
                return own;
            foreach (var holder in world.Ancestors(place))
                if (positions.TryGetValue(holder.Id, out var position))
                    return holder.Kind != LocationKind.Region && ids.Contains(holder.Id) ? null : position;
            return null;
        }
    }

    /// <summary>Where every place of the game is on the map: the content's first, as its author would see it, then those created in play around them.</summary>
    private static IReadOnlyDictionary<string, MapPosition> Positions(GameSession session)
    {
        var content = session.Setting?.Resolve() is { } setting ? WorldCartographer.Draw(WorldCartographer.Chart(setting.Locations)) : null;
        return WorldCartographer.Draw([.. session.World.Locations.Select(p => new ChartedPlace(p.Id, p.Kind, p.ParentId,
            p.SourceId is { } source ? content?.GetValueOrDefault(source) : null, [.. p.Links.Select(k => new ChartedWay(k.To, k.Travel))]))]);
    }

    /// <summary>
    /// The game as a story to read or share (<see cref="GameStory"/>: Markdown or HTML): its title and hero, then what the
    /// player saw (<see cref="GameHistory"/>): the GM's narration, the player's inputs, rolls and fight lines, the engine's
    /// notes; each chapter's summary closes it, the rule system's license statement closes the story. Warnings and the GM's
    /// secrets are left out. In the game's language.
    /// </summary>
    /// <param name="hero">The hero's name, for the player's lines.</param>
    /// <param name="details">Rolls, fight lines and notes too; false: the narration and the player's words only.</param>
    /// <param name="attribution">The rule system's license statement (<see cref="Rules.IGameRules.Attribution"/>); null: none.</param>
    public static GameStory Story(GameSession session, string hero, bool details = true, LocalizedText? attribution = null)
    {
        var l = session.Language;
        var subtitle = new List<string> { l.Pick($"Avec {hero}", $"With {hero}") };
        if (session.Setting?.Campaign is { } campaign)
            subtitle.Add(campaign.Title[l]);
        else if (session.Setting?.Adventures.FirstOrDefault() is { } adventure)
            subtitle.Add(adventure.Title[l]);
        subtitle.Add(World.GameTime.Describe(session.Story.Time)[l]);
        var blocks = new List<StoryBlock>();
        foreach (var (gameEvent, output) in GameHistory.ReplayEvents(session))
        {
            var text = output.Text[l].Trim();
            if (text.Length > 0)
            {
                switch (output.Kind)
                {
                    case GameOutputKind.Narration:
                        blocks.Add(new(StoryBlockKind.Narration, text));
                        break;
                    case GameOutputKind.Player:
                        blocks.Add(new(StoryBlockKind.Player, text, Speaker: hero));
                        break;
                    case GameOutputKind.Roll or GameOutputKind.Encounter when details:
                        blocks.Add(new(StoryBlockKind.Roll, text));
                        break;
                    case GameOutputKind.Note when details && gameEvent is not (SceneEnded or ChapterEnded):
                        blocks.Add(new(StoryBlockKind.Note, text));
                        break;
                }
            }
            if (gameEvent is ChapterEnded chapter)
                blocks.Add(new(StoryBlockKind.Chapter, chapter.Summary.Trim(),
                    Title: $"{l.Pick("Chapitre", "Chapter")} {chapter.Number}{(chapter.Title is { Length: > 0 } title ? $" — {title}" : "")}"));
            else if (gameEvent is SceneEnded)
                blocks.Add(new(StoryBlockKind.SceneBreak, ""));
        }
        return new GameStory(l, session.Title, string.Join(" — ", subtitle), blocks, attribution?[l]);
    }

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
/// <param name="Within">Id of the closest known place containing it.</param>
/// <param name="Position">Where it is on the map; null: inside the known place containing it.</param>
public sealed record MapPlace(string Id, string Name, LocationKind Kind, bool Visited, bool Here, bool Destroyed, string? Within,
    MapPosition? Position = null)
{
    public string Description { get; init; } = "";

    /// <summary>Id of the land there (<see cref="Rules.Terrain"/>); null when unknown.</summary>
    public string? Terrain { get; init; }
}

/// <summary>A known way between two known places (both directions), with its travel when known.</summary>
public sealed record MapWay(string From, string To, string? Travel);
