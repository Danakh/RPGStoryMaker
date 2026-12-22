using Rpg.Game.GameMaster;
using Rpg.Game.World;

namespace Rpg.Game.Story;

/// <summary>
/// Hierarchical memory of a long game, so that the GM prompt stays bounded however long the game lasts (a campaign of
/// several adventures on a small model): the current scene verbatim; the latest scene summaries of the current chapter,
/// older ones condensed into the chapter's <see cref="Chapter.Digest"/>; the latest chapter summaries, older ones condensed
/// into the story's <see cref="StoryState.Chronicle"/>; and a few summaries of past scenes recalled when what they are about
/// (place, NPCs) comes back (<see cref="Recall"/>). Folding is decided here, the condensed texts are written by the summarizer.
/// </summary>
public static class StoryMemory
{
    /// <summary>Ended scenes of the current chapter shown with their own summary before the oldest are folded.</summary>
    public const int MaxSceneSummaries = 6;
    /// <summary>Latest scene summaries kept as they are when the older ones are folded.</summary>
    public const int KeptScenes = 3;
    /// <summary>Ended chapters shown with their own summary before the oldest are folded into the chronicle.</summary>
    public const int MaxChapterSummaries = 4;
    /// <summary>Latest chapter summaries kept as they are when the older ones are folded.</summary>
    public const int KeptChapters = 2;
    /// <summary>Most summaries of past scenes recalled in the GM prompt.</summary>
    public const int MaxRecalled = 3;

    /// <summary>The ended scenes of <paramref name="chapter"/> to fold into its digest now (empty: none).</summary>
    public static IReadOnlyList<Scene> ScenesToFold(Chapter chapter)
    {
        var ended = chapter.Scenes.Skip(chapter.DigestedScenes).TakeWhile(s => s.IsEnded).ToList();
        return ended.Count > MaxSceneSummaries ? ended[..^KeptScenes] : [];
    }

    /// <summary>The ended chapters to fold into the chronicle now (empty: none).</summary>
    public static IReadOnlyList<Chapter> ChaptersToFold(StoryState story)
    {
        var ended = story.Chapters.Skip(story.ChronicledChapters).TakeWhile(c => c.IsEnded).ToList();
        return ended.Count > MaxChapterSummaries ? ended[..^KeptChapters] : [];
    }

    /// <summary>The scenes of <paramref name="chapter"/> whose own summary is shown (after its digest).</summary>
    public static IEnumerable<Scene> ShownScenes(Chapter chapter) =>
        chapter.Scenes.Skip(chapter.DigestedScenes).Where(s => s.IsEnded);

    /// <summary>The ended chapters whose own summary is shown (after the chronicle).</summary>
    public static IEnumerable<Chapter> ShownChapters(StoryState story) =>
        story.Chapters.Skip(story.ChronicledChapters).Where(c => c.IsEnded);

    /// <summary>
    /// The subjects (<see cref="Fact"/> ids) the current scene is about: the current place, the NPCs met who are there,
    /// and the NPCs and places named in <paramref name="context"/> (the current scene's texts).
    /// </summary>
    public static HashSet<string> ContextSubjects(WorldState world, IReadOnlyList<string> context)
    {
        var subjects = GmPrompts.Mentioned(world, context);
        subjects.RemoveWhere(s => s.StartsWith(Fact.QuestSubject(""), StringComparison.Ordinal));
        if (world.CurrentLocation is { } here)
        {
            subjects.Add(Fact.LocationSubject(here.Id));
            subjects.UnionWith(world.Npcs.Where(n => n.Met && n.Status == NpcStatus.Alive && n.LocationId == here.Id).Select(n => Fact.NpcSubject(n.Id)));
        }
        return subjects;
    }

    /// <summary>
    /// Past scenes whose own summary is no longer shown (folded into a digest, or of an ended chapter) and that are about
    /// <paramref name="subjects"/>: those naming the most of them, then the latest, at most <see cref="MaxRecalled"/>, in story order.
    /// </summary>
    public static IReadOnlyList<(Chapter Chapter, Scene Scene)> Recall(StoryState story, WorldState world, IReadOnlySet<string> subjects)
    {
        if (subjects.Count == 0)
            return [];
        var names = new GmPrompts.WorldNames(world);
        var current = story.CurrentChapter;
        var candidates = story.Chapters.Where(c => c.IsEnded).SelectMany(c => c.Scenes.Where(s => s.IsEnded).Select(s => (Chapter: c, Scene: s)))
            .Concat(current.IsEnded ? [] : current.Scenes.Take(current.DigestedScenes).Where(s => s.IsEnded).Select(s => (Chapter: current, Scene: s)));
        return candidates
            .Select(x => (x.Chapter, x.Scene, Score: names.In([x.Scene.Title ?? "", x.Scene.Summary!]).Count(subjects.Contains)))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score).ThenByDescending(x => x.Scene.Number)
            .Take(MaxRecalled)
            .OrderBy(x => x.Scene.Number)
            .Select(x => (x.Chapter, x.Scene))
            .ToList();
    }
}
