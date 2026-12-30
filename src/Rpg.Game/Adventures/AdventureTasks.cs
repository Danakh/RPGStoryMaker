using Rpg.Localization;

namespace Rpg.Game.Adventures;

/// <summary>
/// Something an adventure asks for that the player may do in the order they like, or one way among several: a scene or a few
/// (<see cref="AdventureScene.Task"/>), done once one of their rewards that <see cref="AdventureReward.Achieves"/> it is given. The
/// adventure stays a single one, with one current scene: the GM never follows two quests at once, the engine alone counts.
/// </summary>
/// <param name="Title">What is to be done, as the player reads it in their journal from the start: it gives nothing away.</param>
/// <param name="Choice">Name shared by the tasks that are ways of the same thing: one done closes the others.</param>
public sealed record AdventureTask(string Id, LocalizedText Title, string? Choice = null);

/// <summary>What must be done before a way out opens (<see cref="AdventureExit.Needs"/>).</summary>
/// <param name="Tasks">Ids of tasks; null: all the adventure's.</param>
/// <param name="Count">How many of them must be done; null: every one, a choice between tasks counting once.</param>
public sealed record ExitNeeds(IReadOnlyList<string>? Tasks = null, int? Count = null);

public enum TaskState
{
    /// <summary>Still to do.</summary>
    Open,
    Done,
    /// <summary>Another way of the same choice was done instead.</summary>
    Closed,
}

/// <summary>Where the tasks of an adventure stand, and which ways out they open. Read from the rewards given: nothing more is saved.</summary>
public static class AdventureTasks
{
    /// <summary>More would be a list to tick off, not a story, and a long one for the GM to read.</summary>
    public const int Most = 6;

    public static IReadOnlySet<string> Done(Adventure adventure, AdventureProgress progress) => adventure.Tasks.Count == 0 ? new HashSet<string>() : adventure.Scenes
        .Where(s => s.Task is not null && s.PlannedRewards.Index().Any(r => r.Item.Achieves && progress.Rewarded.Contains(AdventureProgress.RewardKey(s.Id, r.Index))))
        .Select(s => s.Task!).ToHashSet(StringComparer.Ordinal);

    public static TaskState StatusOf(Adventure adventure, AdventureTask task, IReadOnlySet<string> done) => done.Contains(task.Id) ? TaskState.Done
        : task.Choice is { } choice && adventure.Tasks.Any(t => t.Choice == choice && done.Contains(t.Id)) ? TaskState.Closed : TaskState.Open;

    /// <summary>The task of <paramref name="scene"/> still to do; null: none, or it is settled.</summary>
    public static AdventureTask? OpenTask(Adventure adventure, AdventureProgress progress, AdventureScene scene) =>
        TaskOf(adventure, scene) is { } task && StatusOf(adventure, task, Done(adventure, progress)) == TaskState.Open ? task : null;

    public static AdventureTask? TaskOf(Adventure adventure, AdventureScene scene) => scene.Task is { } id ? adventure.Tasks.FirstOrDefault(t => t.Id == id) : null;

    /// <summary>The ways out of <paramref name="scene"/>: not those whose needs are unmet, nor those leading into a task already settled.</summary>
    public static IReadOnlyList<AdventureExit> OpenExits(Adventure adventure, AdventureScene scene, IReadOnlySet<string> done) =>
        adventure.Tasks.Count == 0 ? scene.Exits : [.. scene.Exits.Where(e => Meets(adventure, e.Needs, done) && !IsSettled(adventure, scene, e, done))];

    public static IReadOnlyList<AdventureExit> OpenExits(Adventure adventure, AdventureProgress progress) =>
        OpenExits(adventure, adventure.FindScene(progress.SceneId)!, Done(adventure, progress));

    /// <summary>The ways out the needs still close, which open once more is done.</summary>
    public static IReadOnlyList<AdventureExit> LockedExits(Adventure adventure, AdventureProgress progress)
    {
        var (scene, done) = (adventure.FindScene(progress.SceneId)!, Done(adventure, progress));
        return adventure.Tasks.Count == 0 ? [] : [.. scene.Exits.Where(e => !Meets(adventure, e.Needs, done) && !IsSettled(adventure, scene, e, done))];
    }

    /// <summary>
    /// The ways out an answer may take: those open now, and those the current scene's task opens once done, since the same answer may
    /// give its reward ("I take the bell and go back"); it is refused without that reward (<see cref="GameMaster.AdventureActions.LockedScene"/>).
    /// </summary>
    public static IReadOnlyList<AdventureExit> WithinReach(Adventure adventure, AdventureProgress progress)
    {
        var scene = adventure.FindScene(progress.SceneId)!;
        if (adventure.Tasks.Count == 0)
            return scene.Exits;
        var done = Done(adventure, progress);
        return [.. OpenExits(adventure, scene, done).Union(CanAchieve(adventure, progress, scene) ? OpenOnceDone(adventure, progress) : []).OrderBy(e => scene.Exits.ToList().IndexOf(e))];
    }

    /// <summary>The ways out of the current scene once its task is done.</summary>
    public static IReadOnlyList<AdventureExit> OpenOnceDone(Adventure adventure, AdventureProgress progress)
    {
        var scene = adventure.FindScene(progress.SceneId)!;
        return OpenExits(adventure, scene, Done(adventure, progress).Concat(scene.Task is { } task ? [task] : []).ToHashSet(StringComparer.Ordinal));
    }

    private static bool CanAchieve(Adventure adventure, AdventureProgress progress, AdventureScene scene) => OpenTask(adventure, progress, scene) is not null
        && scene.PlannedRewards.Index().Any(r => r.Item.Achieves && !progress.Used.Contains(AdventureProgress.RewardKey(scene.Id, r.Index)));

    /// <summary>What <paramref name="needs"/> still lacks: the open tasks, and how many of them; none when they are met.</summary>
    public static (IReadOnlyList<AdventureTask> Tasks, int Count) Missing(Adventure adventure, ExitNeeds? needs, IReadOnlySet<string> done)
    {
        if (Meets(adventure, needs, done))
            return ([], 0);
        var asked = Asked(adventure, needs!).ToList();
        var open = asked.Where(t => StatusOf(adventure, t, done) == TaskState.Open).ToList();
        return (open, needs!.Count is { } count ? count - asked.Count(t => done.Contains(t.Id)) : open.DistinctBy(t => t.Choice ?? $"\0{t.Id}").Count());
    }

    /// <summary>Every way out has what it needs: the tasks still open may be done, nothing asks for them any more (two voices out of three won).</summary>
    public static bool Enough(Adventure adventure, IReadOnlySet<string> done) => adventure.Scenes.SelectMany(s => s.Exits).All(e => Meets(adventure, e.Needs, done));

    private static bool Meets(Adventure adventure, ExitNeeds? needs, IReadOnlySet<string> done) => needs is null
        || (needs.Count is { } count ? Asked(adventure, needs).Count(t => done.Contains(t.Id)) >= count
            : Asked(adventure, needs).All(t => StatusOf(adventure, t, done) != TaskState.Open));

    private static IEnumerable<AdventureTask> Asked(Adventure adventure, ExitNeeds needs) => adventure.Tasks.Where(t => needs.Tasks?.Contains(t.Id) != false);

    /// <summary>The way leads into a task that is over, from outside it.</summary>
    private static bool IsSettled(Adventure adventure, AdventureScene from, AdventureExit exit, IReadOnlySet<string> done) =>
        adventure.FindScene(exit.Scene) is { Task: not null } to && to.Task != from.Task
        && TaskOf(adventure, to) is { } task && StatusOf(adventure, task, done) != TaskState.Open;

    /// <summary>Errors of the tasks: what they name, and that whatever the order the player picks, the adventure can always be completed.</summary>
    internal static IEnumerable<string> Errors(Adventure adventure)
    {
        var id = adventure.Id;
        var known = adventure.Tasks.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var scene in adventure.Scenes)
        {
            var where = $"{id}/{scene.Id}";
            if (scene.Task is { } task && !known.Contains(task))
                yield return $"{where}: unknown task \"{task}\".";
            if (scene.Task is not null && scene.IsFinal)
                yield return $"{where}: a final scene belongs to no task.";
            if (scene.Task is null && scene.PlannedRewards.Any(r => r.Achieves))
                yield return $"{where}: a planned reward \"achieves\" a task, but the scene has no \"task\".";
            foreach (var needs in scene.Exits.Select(e => e.Needs).OfType<ExitNeeds>())
            {
                if (adventure.Tasks.Count == 0)
                    yield return $"{where}: an exit has \"needs\", but the adventure has no \"tasks\".";
                foreach (var unknown in (needs.Tasks ?? []).Where(t => !known.Contains(t)))
                    yield return $"{where}: an exit needs the unknown task \"{unknown}\".";
                if (needs.Tasks is { Count: 0 })
                    yield return $"{where}: an exit needs an empty list of tasks (leave \"tasks\" out for all of them).";
                if (needs.Count is { } count && (count < 1 || count > (needs.Tasks?.Count ?? adventure.Tasks.Count)))
                    yield return $"{where}: an exit needs {count} tasks out of {needs.Tasks?.Count ?? adventure.Tasks.Count}.";
            }
        }
        if (adventure.Tasks.Count == 0)
            yield break;
        if (adventure.Tasks.Count > Most)
        {
            yield return $"{id}: {adventure.Tasks.Count} tasks, {Most} at most.";
            yield break;
        }
        foreach (var twice in adventure.Tasks.GroupBy(t => t.Id).Where(g => g.Count() > 1))
            yield return $"{id}: duplicate task id \"{twice.Key}\".";
        foreach (var alone in adventure.Tasks.Where(t => t.Choice is not null).GroupBy(t => t.Choice).Where(g => g.Count() == 1))
            yield return $"{id}: the task \"{alone.First().Id}\" is the only one of the choice \"{alone.Key}\".";
        // A reward lost to a fight, or waiting for an item, would leave no way to do the task.
        foreach (var task in adventure.Tasks.Where(t => !adventure.Scenes.Any(s => s.Task == t.Id && s.PlannedRewards.Any(r => r.Achieves && r.Avoids is null))))
            yield return $"{id}: the task \"{task.Id}\" needs a planned reward that \"achieves\" it whether or not a fight breaks out (in one of its scenes, without \"avoids\").";
        foreach (var stuck in DeadEnds(adventure))
            yield return stuck;
    }

    /// <summary>Every scene and set of tasks done the player may reach, from which no way leads to a good end.</summary>
    private static IEnumerable<string> DeadEnds(Adventure adventure)
    {
        var ids = adventure.Tasks.Select(t => t.Id).ToList();
        var start = (Scene: adventure.Scenes[0].Id, Done: 0);
        var before = new Dictionary<(string Scene, int Done), List<(string, int)>> { [start] = [] };
        var queue = new Queue<(string Scene, int Done)>([start]);
        while (queue.TryDequeue(out var state))
        {
            var scene = adventure.FindScene(state.Scene)!;
            var done = ids.Where((_, i) => (state.Done & 1 << i) != 0).ToHashSet(StringComparer.Ordinal);
            var next = OpenExits(adventure, scene, done).Where(e => adventure.FindScene(e.Scene) is not null).Select(e => (e.Scene, state.Done)).ToList();
            if (OpenTaskAt(scene, done) is >= 0 and var achieved)
                next.Add((state.Scene, state.Done | 1 << achieved));
            foreach (var to in next)
            {
                if (!before.TryGetValue(to, out var from))
                {
                    before[to] = from = [];
                    queue.Enqueue(to);
                }
                from.Add(state);
            }
        }
        // Backwards from the good ends: what is not reached cannot be completed.
        var fine = before.Keys.Where(s => adventure.FindScene(s.Scene) is { IsFinal: true, Fails: false }).ToHashSet();
        var back = new Queue<(string, int)>(fine);
        while (back.TryDequeue(out var state))
            foreach (var from in before[state])
                if (fine.Add(from))
                    back.Enqueue(from);
        var lost = before.Keys.Where(s => !fine.Contains(s) && adventure.FindScene(s.Scene) is { IsFinal: false }).ToList();
        foreach (var scene in lost.GroupBy(s => s.Scene))
        {
            var done = string.Join(", ", ids.Where((_, i) => (scene.First().Done & 1 << i) != 0).Select(t => $"\"{t}\""));
            yield return $"{adventure.Id}/{scene.Key}: no way to the end of the adventure from there {(done.Length == 0 ? "before any task is done" : $"once {done} done")}: add an exit, or ask for less in \"needs\".";
        }
        foreach (var never in adventure.Scenes.Where(s => before.Keys.All(k => k.Scene != s.Id)))
            yield return $"{adventure.Id}/{never.Id}: never reached, whatever the tasks done.";

        int OpenTaskAt(AdventureScene scene, IReadOnlySet<string> done) =>
            scene.PlannedRewards.Any(r => r.Achieves) && TaskOf(adventure, scene) is { } task && StatusOf(adventure, task, done) == TaskState.Open ? ids.IndexOf(task.Id) : -1;
    }
}
