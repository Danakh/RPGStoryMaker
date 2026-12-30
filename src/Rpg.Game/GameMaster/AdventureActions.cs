using System.Text;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.GameMaster;

/// <summary>
/// Prompts for a written adventure (<see cref="Adventure"/>). While the current scene has exits, every GM answer carries a
/// required "scene" field (<see cref="SceneChoices"/>): the scene the character is in at the end of the narration.
/// Small models forget optional transition actions; a required field makes them decide at every answer.
/// </summary>
public static class AdventureActions
{
    /// <summary>Value of the "scene" field, in the last scene, that concludes the adventure.</summary>
    public static LocalizedText EndLabel { get; } = new("(fin de l'aventure)", "(end of the adventure)");

    /// <summary>
    /// Value of the "scene" field when the player leaves the adventure's frame (offered with <see cref="GameEngineOptions.GenerateScenes"/>):
    /// the engine has a scene written for it.
    /// </summary>
    public static LocalizedText OffScriptLabel { get; } = new("(hors du cadre : nouvelle scène)", "(off the script: new scene)");

    /// <summary>Whether the "scene" field asks for a scene outside the adventure's frame.</summary>
    public static bool IsOffScript(string? title) =>
        title is not null && (WorldState.SameName(title, OffScriptLabel.French) || WorldState.SameName(title, OffScriptLabel.English));

    /// <summary>
    /// Value of the "scene" field when the player gives the quest up (open worlds only): the engine fails it and brings them back to town.
    /// </summary>
    public static LocalizedText GiveUpLabel { get; } = new("(renoncer à la quête)", "(give the quest up)");

    /// <summary>Whether the "scene" field says that the player gives the quest up.</summary>
    public static bool IsGivenUp(string? title) =>
        title is not null && (WorldState.SameName(title, GiveUpLabel.French) || WorldState.SameName(title, GiveUpLabel.English));

    /// <summary>For the reminder, while the quest may be given up: when to answer <see cref="GiveUpLabel"/>.</summary>
    public static string GiveUpReminder(string town, Language l) => l.Pick(
        $"« scene » = « {GiveUpLabel[l]} » dès que le joueur renonce clairement à la quête (il arrête là, rentre pour de bon, dit qu'il n'ira pas) : raconte sa décision, le moteur le ramène à {town} et applique le prix de l'échec ; n'invente pas de trajet de retour. Pas pour un repli dont il compte revenir, ni pour une hésitation.",
        $"\"scene\" = \"{GiveUpLabel[l]}\" as soon as the player plainly gives the quest up (they stop there, go home for good, say they will not do it): narrate their decision, the engine brings them back to {town} and applies the price of failure; do not make up a journey home. Not for a retreat they mean to come back from, nor for a hesitation.");

    /// <summary>Prefix of the ids of scenes written during a game (<see cref="Settings.SceneGenerator"/>).</summary>
    public const string GeneratedScenePrefix = "generated-";

    /// <summary>For the reminder, while a scene may be written: when to answer <see cref="OffScriptLabel"/>.</summary>
    public static string OffScriptReminder(Language l) => l.Pick(
        $"« scene » = « {OffScriptLabel[l]} » seulement quand le joueur part, de lui-même, vers un lieu ou une piste qu'aucune scène de l'aventure ne prévoit : une scène sera écrite pour la suite ; sinon garde les scènes prévues.",
        $"\"scene\" = \"{OffScriptLabel[l]}\" only when the player heads, of their own accord, for a place or a lead no scene of the adventure plans: a scene will be written for what follows; otherwise keep to the planned scenes.");

    /// <summary>
    /// Values allowed in the "scene" field: the current scene first, then its exits within reach (<see cref="AdventureTasks.WithinReach"/>; or, in the last scene, <see cref="EndLabel"/>);
    /// null once the adventure is completed.
    /// </summary>
    public static IReadOnlyList<string>? SceneChoices(Adventure adventure, AdventureProgress progress, Language l)
    {
        var current = adventure.FindScene(progress.SceneId)!;
        if (progress.Completed)
            return null;
        return current.IsFinal
            ? [current.Title[l], EndLabel[l]]
            : [current.Title[l], .. AdventureTasks.WithinReach(adventure, progress).Select(e => adventure.FindScene(e.Scene)!.Title[l]).Distinct()];
    }

    /// <summary>What the "scene" field asks: move to <paramref name="Next"/>, conclude the adventure (<paramref name="End"/>), or nothing.</summary>
    public sealed record SceneChange(AdventureScene? Next, bool End, LocalizedText? Error);

    /// <summary>
    /// The exit (or the end) named by the "scene" field; nothing when the character stays in the current scene (or the field
    /// is missing); an error for the GM when the value is none of them.
    /// </summary>
    public static SceneChange Resolve(string? title, Adventure adventure, AdventureProgress progress)
    {
        var none = new SceneChange(null, false, null);
        if (title is null || progress.Completed || IsGivenUp(title))
            return none;
        var current = adventure.FindScene(progress.SceneId)!;
        if (SameTitle(current, title))
            return none;
        if (current.IsFinal && (WorldState.SameName(title, EndLabel.French) || WorldState.SameName(title, EndLabel.English)))
            return new SceneChange(null, true, null);
        var next = AdventureTasks.WithinReach(adventure, progress).Select(e => adventure.FindScene(e.Scene)!).FirstOrDefault(s => SameTitle(s, title));
        if (next is not null)
            return new SceneChange(next, false, null);
        if (AdventureTasks.LockedExits(adventure, progress).FirstOrDefault(e => SameTitle(adventure.FindScene(e.Scene)!, title)) is { } locked)
            return new SceneChange(null, false, LocalizedText.Create(l => l.Pick(
                $"« scene » : « {title} » n'est pas encore ouverte. {StillNeeded(adventure, progress, locked, l)} Garde « {current.Title[l]} » et raconte ce que le personnage peut faire d'ici là.",
                $"\"scene\": \"{title}\" is not open yet. {StillNeeded(adventure, progress, locked, l)} Keep \"{current.Title[l]}\" and narrate what the character can do meanwhile.")));
        return new SceneChange(null, false, LocalizedText.Create(l => l.Pick(
            $"« scene » : « {title} » n'est pas une valeur possible ({string.Join(", ", SceneChoices(adventure, progress, l)!.Select(s => $"« {s} »"))}).",
            $"\"scene\": \"{title}\" is not a possible value ({string.Join(", ", SceneChoices(adventure, progress, l)!.Select(s => $"\"{s}\""))}).")));
    }

    /// <summary>
    /// An answer leaving by a way that opens only once the current scene's task is done (<see cref="AdventureTasks.WithinReach"/>), without the
    /// reward that does it, or with a reward that closes that way (another way of doing the same): the correction for the GM. Null: the way is open.
    /// </summary>
    public static LocalizedText? LockedScene(GmResponse response, Adventure adventure, AdventureProgress progress)
    {
        if (adventure.Tasks.Count == 0 || Resolve(response.Scene, adventure, progress).Next is not { } next)
            return null;
        var achieving = AvailableRewards(adventure, progress).Where(r => r.Reward.Achieves).Select(r => r.Reward.Label).ToList();
        bool achieved = achieving.Any(label => response.Rewards?.Any(named => Adventure.SameLabel(label, named)) == true);
        if ((achieved ? AdventureTasks.OpenOnceDone(adventure, progress) : AdventureTasks.OpenExits(adventure, progress)).Any(e => e.Scene == next.Id))
            return null;
        var current = adventure.FindScene(progress.SceneId)!;
        if (achieved)
            return LocalizedText.Create(l => l.Pick(
                $"« {next.Title[l]} » n'est plus nécessaire une fois faite la tâche de cette scène : garde scene = « {current.Title[l]} », ou une suite encore utile.",
                $"\"{next.Title[l]}\" is not needed any more once this scene's task is done: keep scene = \"{current.Title[l]}\", or an exit that still matters."));
        return LocalizedText.Create(l => l.Pick(
            $"« {next.Title[l]} » ne s'ouvre qu'une fois faite la tâche de cette scène. Si le personnage l'a accomplie, ajoute {string.Join(" ou ", achieving.Select(a => $"« {a[l]} »"))} à « rewards » ; sinon garde scene = « {current.Title[l]} » et ne raconte pas ce départ.",
            $"\"{next.Title[l]}\" only opens once this scene's task is done. If the character did it, add {string.Join(" or ", achieving.Select(a => $"\"{a[l]}\""))} to \"rewards\"; otherwise keep scene = \"{current.Title[l]}\" and do not narrate that departure."));
    }

    /// <summary>For the GM: the scene did not change, whatever its narration says.</summary>
    public static string StillClosed(AdventureScene next, Language l) => l.Pick(
        $"{GmPrompts.EngineTag(l)} La scène « {next.Title[l]} » n'est pas ouverte : la tâche qui l'ouvre n'est pas faite. Le personnage est toujours dans la scène en cours.",
        $"{GmPrompts.EngineTag(l)} The scene \"{next.Title[l]}\" is not open: the task that opens it is not done. The character is still in the current scene.");

    /// <summary>"Still to do: A, B." or "Still to do: one of A, B.": what closes a way out, for the GM and the player.</summary>
    private static string StillNeeded(Adventure adventure, AdventureProgress progress, AdventureExit exit, Language l)
    {
        var (tasks, count) = AdventureTasks.Missing(adventure, exit.Needs, AdventureTasks.Done(adventure, progress));
        var titles = string.Join(", ", tasks.Select(t => l.Pick($"« {t.Title[l]} »", $"\"{t.Title[l]}\"")));
        return count >= tasks.Count ? l.Pick($"Reste à faire : {titles}.", $"Still to do: {titles}.")
            : l.Pick($"Reste à faire, au choix ({count} sur {tasks.Count}) : {titles}.", $"Still to do, by choice ({count} of {tasks.Count}): {titles}.");
    }

    /// <summary>When the story moves on by <paramref name="exit"/>, and by which reward when this scene's task opens it.</summary>
    private static string When(Adventure adventure, AdventureProgress progress, AdventureExit exit, Language l) =>
        AdventureTasks.OpenExits(adventure, progress).Contains(exit) ? exit.When[l]
            : exit.When[l].TrimEnd('.') + l.Pick(" (avec la récompense qui accomplit la tâche de cette scène, dans la même réponse ou avant)", " (with the reward that does this scene's task, in the same answer or before)");

    /// <summary>The tasks as they stand, for the reminder: what is done, what is left, in the order the player likes. Empty without tasks.</summary>
    private static string TasksLeft(Adventure adventure, AdventureProgress progress, Language l)
    {
        if (adventure.Tasks.Count == 0)
            return "";
        var done = AdventureTasks.Done(adventure, progress);
        string Titles(TaskState status) => string.Join(", ", adventure.Tasks.Where(t => AdventureTasks.StatusOf(adventure, t, done) == status).Select(t => l.Pick($"« {t.Title[l]} »", $"\"{t.Title[l]}\"")));
        var parts = new List<string>();
        if (Titles(TaskState.Done) is { Length: > 0 } over)
            parts.Add(l.Pick($"faites : {over}", $"done: {over}"));
        if (Titles(TaskState.Open) is { Length: > 0 } left)
            parts.Add(AdventureTasks.Enough(adventure, done) ? l.Pick($"c'est assez pour conclure ; encore possible, si le joueur y tient : {left}", $"that is enough to conclude; still possible, if the player cares to: {left}")
                : adventure.Tasks.Count == 1 ? l.Pick($"à faire : {left}", $"to do: {left}")
                : l.Pick($"à faire : {left}, dans l'ordre que le joueur veut", $"to do: {left}, in the order the player likes"));
        return l.Pick($" Tâches de la quête, comptées par le moteur, {string.Join(" ; ", parts)}.", $" Tasks of the quest, counted by the engine, {string.Join("; ", parts)}.");
    }

    /// <summary>The tasks of the adventure, for its section of the prompt.</summary>
    private static void AppendTasks(StringBuilder sb, Adventure adventure, AdventureProgress progress, Language l)
    {
        if (adventure.Tasks.Count == 0)
            return;
        // A single one is the objective itself: no order to speak of.
        sb.AppendLine(adventure.Tasks.Count == 1 ? l.Pick(
            "Objectif de la quête, compté par le moteur : il n'est atteint que lorsque sa récompense est donnée (« rewards »), et la fin ne s'ouvre qu'ensuite ; ne le dis pas atteint avant.",
            "Objective of the quest, counted by the engine: it is reached only once its reward is given (\"rewards\"), and the end opens only then; do not call it reached before.") : l.Pick(
            "Tâches de la quête : le joueur choisit laquelle faire et dans quel ordre ; s'il hésite, rappelle ce qui reste, sans choisir pour lui. Tu ne joues que la scène en cours : une autre tâche se joue dans sa propre scène. Une tâche n'est faite que lorsque sa récompense est donnée (« rewards ») ; ne la dis pas faite avant.",
            "Tasks of the quest: the player chooses which one to do and in what order; if they hesitate, remind them of what is left, without choosing for them. You only play the current scene: another task is played in a scene of its own. A task is done only once its reward is given (\"rewards\"); do not call it done before."));
        var done = AdventureTasks.Done(adventure, progress);
        var here = adventure.FindScene(progress.SceneId)!.Task;
        foreach (var task in adventure.Tasks)
        {
            var state = AdventureTasks.StatusOf(adventure, task, done) switch
            {
                TaskState.Done => l.Pick("faite", "done"),
                TaskState.Closed => l.Pick("plus nécessaire, une autre façon a réussi", "not needed any more, another way succeeded"),
                _ => task.Id == here ? l.Pick("en cours ici", "being done here") : l.Pick("à faire", "to do"),
            };
            var others = task.Choice is null ? [] : adventure.Tasks.Where(t => t.Choice == task.Choice && t != task).Select(t => l.Pick($"« {t.Title[l]} »", $"\"{t.Title[l]}\"")).ToList();
            sb.AppendLine($"- {task.Title[l]} [{state}]" + (others.Count == 0 ? "" : l.Pick($" (une façon parmi d'autres : une seule suffit, elle remplace {string.Join(", ", others)})", $" (one way among others: one is enough, it replaces {string.Join(", ", others)})")));
        }
    }

    /// <summary>
    /// The planned outcome of a roll whose reason is a planned check of the current scene, for the GM along with the roll
    /// result ("Issue prévue : …"); null when the roll is not a planned check or the check has no outcome for that result.
    /// A check that can surprise (<see cref="AdventureCheck.Surprise"/>) sets <see cref="AdventureProgress.FightSurprise"/>
    /// by its result and says so.
    /// </summary>
    public static string? PlannedOutcome(Adventure adventure, AdventureProgress progress, string? reason, bool? success, Language l)
    {
        if (reason is null || success is null || progress.Completed)
            return null;
        var check = FindCheck(adventure, progress, reason);
        var outcome = success.Value ? check?.Success : check?.Failure;
        // A reward given already, or lost to the fight it avoids, is not reached: the GM has no such reward to name.
        if (outcome is not null && RewardMention(outcome[l]) is { Success: true } mention
            && adventure.FindScene(progress.SceneId)!.PlannedRewards.Any(r => mention.Value.Contains(r.Label[l], StringComparison.OrdinalIgnoreCase))
            && !AvailableRewards(adventure, progress).Any(r => mention.Value.Contains(r.Reward.Label[l], StringComparison.OrdinalIgnoreCase)))
            outcome = LocalizedText.Invariant(outcome[l].Remove(mention.Index, mention.Length));
        // Who the check caught off guard (AdventureCheck.Surprise): the scene's next planned fight starts that way.
        if (check?.Surprise is not null)
            progress.FightSurprise = check.SurpriseAfter(success.Value);
        var surprise = progress.FightSurprise is { } who && check?.Surprise is not null
            ? " " + (who == Surprised.Foes
                ? l.Pick("Si un combat prévu éclate, les adversaires seront surpris.", "If a planned fight breaks out, the foes will be surprised.")
                : l.Pick("Si un combat prévu éclate, le personnage sera surpris.", "If a planned fight breaks out, the character will be surprised."))
            : "";
        return outcome is null
            ? surprise.Length == 0 ? null : surprise.TrimStart()
            : l.Pick($"Issue prévue par l'aventure : {outcome[l].TrimEnd('.')}.", $"Outcome planned by the adventure: {outcome[l].TrimEnd('.')}.") + surprise;
    }

    /// <summary>"(récompense « … » atteinte)", one or several, which planned outcomes tell the GM.</summary>
    private static System.Text.RegularExpressions.Match RewardMention(string outcome) =>
        System.Text.RegularExpressions.Regex.Match(outcome, @"\s*\((?:récompenses?|rewards?)\b[^)]*\)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// What a successful planned check establishes, as a fact of the story ("Dire les mots des morts : les morts se
    /// recouchent"): the planned outcome without the reward it names nor what follows it, which speak to the GM. Null when
    /// the roll is no planned check, or has no outcome.
    /// </summary>
    public static string? SuccessFact(Adventure adventure, AdventureProgress progress, string? reason, Language l)
    {
        if (reason is null || progress.Completed || FindCheck(adventure, progress, reason) is not { Success: { } success } check)
            return null;
        var outcome = success[l];
        if (RewardMention(outcome) is { Success: true } mention)
            outcome = outcome[..mention.Index];
        outcome = outcome.Trim().TrimEnd('.');
        return outcome.Length == 0 ? null : l.Pick($"{check.Action[l]} : {outcome}.", $"{check.Action[l]}: {outcome}.");
    }

    /// <summary>Ids of the hidden items the current scene's planned check named <paramref name="reason"/> finds when it succeeds.</summary>
    public static IReadOnlyList<string> Reveals(Adventure adventure, AdventureProgress progress, string? reason) =>
        reason is null || progress.Completed ? [] : FindCheck(adventure, progress, reason)?.Reveals ?? [];

    /// <summary>
    /// The actions applied when the current scene's planned check named <paramref name="reason"/> fails
    /// (<see cref="AdventureCheck.OnFailure"/>), "reason" filled with the check's action.
    /// </summary>
    public static IReadOnlyList<GmAction> FailureActions(Adventure adventure, AdventureProgress progress, string? reason, Language l)
    {
        if (reason is null || progress.Completed || FindCheck(adventure, progress, reason) is not { OnFailure: { Count: > 0 } consequences } check)
            return [];
        return [.. consequences.Select(c =>
        {
            var action = System.Text.Json.Nodes.JsonNode.Parse(c.GetRawText())!.AsObject();
            var type = action["type"]!.GetValue<string>();
            action.Remove("type");
            action["reason"] ??= check.Action[l];
            return new GmAction(type, System.Text.Json.JsonSerializer.SerializeToElement(action));
        })];
    }

    /// <summary>
    /// How the current scene's planned checks already rolled ended, by their action (both languages), from the rolls logged since
    /// the scene started.
    /// </summary>
    public static IReadOnlyDictionary<string, bool> CheckResults(Adventure adventure, AdventureProgress progress, IEnumerable<GameEvent> sinceScene)
    {
        var results = new Dictionary<string, bool>(StringComparer.Ordinal);
        if (progress.Completed)
            return results;
        foreach (var roll in sinceScene.OfType<RollResolved>())
            if (roll.Success is { } success && roll.Action?.GetText("reason") is { } reason && FindCheck(adventure, progress, reason) is { } check)
                results[check.Action.French] = results[check.Action.English] = success;
        return results;
    }

    /// <summary>The current scene's planned check whose action is <paramref name="reason"/> (the "reason" of its roll).</summary>
    private static AdventureCheck? FindCheck(Adventure adventure, AdventureProgress progress, string reason) => adventure.FindScene(progress.SceneId)!.Checks
        .FirstOrDefault(c => WorldState.SameName(c.Action.French, reason) || WorldState.SameName(c.Action.English, reason));

    /// <summary>Label of the "check" field when the player attempts none of the planned checks.</summary>
    public static LocalizedText NoCheck { get; } = new("aucun", "none");

    /// <summary>Values of the "check" field ("none", then the planned checks the engine can roll); null when there is none.</summary>
    public static IReadOnlyList<string>? CheckChoices(Adventure adventure, AdventureProgress progress, Language l)
    {
        if (progress.Completed)
            return null;
        var checks = AvailableChecks(adventure, progress).ToList();
        return checks.Count == 0 ? null : [NoCheck[l], .. checks.Select(c => c.Check.Action[l])];
    }

    /// <summary>Planned checks with a roll, not used yet in this game, with their key.</summary>
    private static IEnumerable<(AdventureCheck Check, string Key)> AvailableChecks(Adventure adventure, AdventureProgress progress, bool includeUsed = false) =>
        adventure.FindScene(progress.SceneId)!.Checks
            .Select((check, index) => (check, AdventureProgress.CheckKey(progress.SceneId, index)))
            .Where(c => c.check.Roll is not null && (includeUsed || !progress.Used.Contains(c.Item2)));

    /// <summary>
    /// Marks the planned check of <paramref name="key"/> as used, once its roll is requested; a check that sets where the
    /// character stands (<see cref="AdventureCheck.Distance"/>) sets the starting distance of the scene's planned fights.
    /// </summary>
    public static void UseCheck(Adventure adventure, AdventureProgress progress, string key)
    {
        progress.Used.Add(key);
        progress.FightSurprise = null;
        var check = AvailableChecks(adventure, progress, includeUsed: true).FirstOrDefault(c => c.Key == key).Check;
        progress.FightDistance = check?.Distance;
    }

    /// <summary>
    /// The roll of the planned check named by the "check" field (its "reason" filled with the check's action),
    /// null for "none" or a missing field; an error for the GM when the label is unknown.
    /// </summary>
    public static (GmAction? Roll, LocalizedText? Error) PlannedRoll(string? label, Adventure adventure, AdventureProgress progress, IReadOnlyList<GmActionDefinition> actions, Language l)
        => PlannedRoll(label, adventure, progress, actions, l, out _);

    /// <summary>The same, with the check's key.</summary>
    /// <param name="key">Key to add to <see cref="AdventureProgress.Used"/> once the roll is requested.</param>
    public static (GmAction? Roll, LocalizedText? Error) PlannedRoll(string? label, Adventure adventure, AdventureProgress progress, IReadOnlyList<GmActionDefinition> actions, Language l, out string? key)
    {
        key = null;
        if (label is null || CheckChoices(adventure, progress, l) is not { } choices || WorldState.SameName(label, NoCheck[l]))
            return (null, null);
        var found = AvailableChecks(adventure, progress)
            .FirstOrDefault(c => WorldState.SameName(c.Check.Action.French, label) || WorldState.SameName(c.Check.Action.English, label));
        var check = found.Check;
        key = found.Key;
        if (check is null)
            return (null, LocalizedText.Create(lang => lang.Pick(
                $"« check » : « {label} » n'est pas un test prévu ; valeurs possibles : {string.Join(", ", choices.Select(c => $"« {c} »"))}.",
                $"\"check\": \"{label}\" is not a planned check; possible values: {string.Join(", ", choices.Select(c => $"\"{c}\""))}.")));
        var roll = System.Text.Json.Nodes.JsonNode.Parse(check.Roll!.Value.GetRawText())!.AsObject();
        var type = roll["type"]!.GetValue<string>();
        if (roll["reason"] is null && actions.FirstOrDefault(a => a.Type == type)?.Parameters.Any(p => p.Name == "reason") == true)
            roll["reason"] = check.Action[l];
        return (new GmAction(type, System.Text.Json.JsonSerializer.SerializeToElement(roll)), null);
    }

    /// <summary>
    /// The current scene's planned rewards still to give, with their key: not given nor forgone yet, and not lost to the fight
    /// they avoid (<see cref="AdventureReward.Avoids"/>: lost once it started) nor to the other way of a choice, already given
    /// (<see cref="AdventureReward.Choice"/>).
    /// </summary>
    public static IEnumerable<(AdventureReward Reward, string Key)> AvailableRewards(Adventure adventure, AdventureProgress progress)
    {
        var scene = adventure.FindScene(progress.SceneId)!;
        return scene.PlannedRewards
            .Select((reward, index) => (reward, AdventureProgress.RewardKey(scene.Id, index)))
            .Where(r => !progress.Used.Contains(r.Item2) && !Fought(scene, progress, r.reward) && !Chosen(scene, progress, r.reward));
    }

    /// <summary>A reward of the same <see cref="AdventureReward.Choice"/> was given: the player chose.</summary>
    private static bool Chosen(AdventureScene scene, AdventureProgress progress, AdventureReward reward) =>
        reward.Choice is { } choice && scene.PlannedRewards.Select((other, index) => (other, index))
            .Any(r => r.other.Choice == choice && progress.Rewarded.Contains(AdventureProgress.RewardKey(scene.Id, r.index)));

    /// <summary>The choices of the current scene still open, each with the labels of its rewards (two at least).</summary>
    public static IReadOnlyList<IReadOnlyList<string>> OpenChoices(Adventure adventure, AdventureProgress progress, Language l) =>
        [.. AvailableRewards(adventure, progress).Where(r => r.Reward.Choice is not null).GroupBy(r => r.Reward.Choice)
            .Where(g => g.Count() > 1).Select(g => (IReadOnlyList<string>)[.. g.Select(r => r.Reward.Label[l])])];

    /// <summary>For the GM: of the rewards of each open choice, only one can be given. Empty when there is none.</summary>
    public static string OnlyOne(Adventure adventure, AdventureProgress progress, Language l) =>
        string.Concat(OpenChoices(adventure, progress, l).Select(choice => l.Pick(
            $" Une seule de ces récompenses, celle que le joueur a choisie, jamais les deux : {string.Join(" ; ", choice.Select(c => $"« {c} »"))}.",
            $" Only one of these rewards, the one the player chose, never both: {string.Join("; ", choice.Select(c => $"\"{c}\""))}.")));

    /// <summary>The planned rewards given so far in this adventure (<see cref="AdventureProgress.Rewarded"/>), every scene.</summary>
    public static IEnumerable<AdventureReward> GivenRewards(Adventure adventure, AdventureProgress progress) =>
        adventure.Scenes.SelectMany(scene => scene.PlannedRewards.Select((reward, index) => (reward, AdventureProgress.RewardKey(scene.Id, index))))
            .Where(r => progress.Rewarded.Contains(r.Item2)).Select(r => r.reward);

    /// <summary>
    /// The planned rewards still to come: the current scene's still to give (<see cref="AvailableRewards"/>), and those of the
    /// scenes not reached yet.
    /// </summary>
    public static IEnumerable<(AdventureReward Reward, AdventureScene Scene)> UpcomingRewards(Adventure adventure, AdventureProgress progress)
    {
        var scene = adventure.FindScene(progress.SceneId)!;
        return AvailableRewards(adventure, progress).Select(r => (r.Reward, scene))
            .Concat(adventure.Scenes.Where(s => s.Id != scene.Id && !progress.Visited.Contains(s.Id))
                .SelectMany(s => s.PlannedRewards.Select(reward => (reward, s))));
    }

    /// <summary>The fight a reward avoids has started.</summary>
    private static bool Fought(AdventureScene scene, AdventureProgress progress, AdventureReward reward) =>
        reward.Avoids is { } avoided && scene.Encounters.Select((encounter, index) => (encounter, index))
            .Any(e => Adventure.SameLabel(e.encounter.Label, avoided) && progress.Used.Contains(AdventureProgress.FightKey(scene.Id, e.index)));

    /// <summary>
    /// Values of the "rewards" field: the current scene's planned rewards still to give; null when there is none, or once the
    /// adventure is completed (unless the engine is <paramref name="concluding"/> it: the final scene's rewards are asked then).
    /// </summary>
    public static IReadOnlyList<string>? RewardChoices(Adventure adventure, AdventureProgress progress, Language l, bool concluding = false)
    {
        if (progress.Completed && !concluding)
            return null;
        var rewards = AvailableRewards(adventure, progress).Select(r => r.Reward.Label[l]).ToList();
        return rewards.Count == 0 ? null : rewards;
    }

    /// <summary>A planned reward named in the "rewards" field, with the actions it grants.</summary>
    public sealed record GrantedReward(string Key, AdventureReward Reward, IReadOnlyList<GmAction> Grants);

    /// <summary>
    /// The planned rewards named in the "rewards" field and their actions ("reason" filled with the label); an error for the GM
    /// when a label is not a reward still to give, or when its item is not lying here (nor put down by <paramref name="answerActions"/>).
    /// </summary>
    public static (IReadOnlyList<GrantedReward> Rewards, LocalizedText? Error) PlannedRewards(IReadOnlyList<string>? labels, Adventure adventure,
        AdventureProgress progress, IReadOnlyList<GmActionDefinition> actions, Language l, WorldState world, IReadOnlyList<GmAction> answerActions,
        bool concluding = false)
    {
        if (labels is not { Count: > 0 })
            return ([], null);
        var choices = RewardChoices(adventure, progress, l, concluding) ?? [];
        var available = AvailableRewards(adventure, progress).ToList();
        var granted = new List<GrantedReward>();
        var errors = new List<LocalizedText>();
        foreach (var label in labels)
        {
            var found = available.FirstOrDefault(r => Adventure.SameLabel(r.Reward.Label, label));
            if (found.Reward is null || choices.Count == 0)
            {
                var possible = choices.Count == 0 ? l.Pick("aucune (laisse « rewards » vide)", "none (leave \"rewards\" empty)")
                    : string.Join(", ", choices.Select(c => l.Pick($"« {c} »", $"\"{c}\"")));
                errors.Add(LocalizedText.Create(lang => lang.Pick(
                    $"« rewards » : « {label} » n'est pas une récompense prévue encore à donner dans cette scène (déjà donnée, perdue ou inconnue) ; valeurs possibles : {possible}.",
                    $"\"rewards\": \"{label}\" is not a planned reward still to give in this scene (already given, lost or unknown); possible values: {possible}.")));
                continue;
            }
            if (granted.Any(g => g.Key == found.Key))
                continue;
            if (found.Reward.Item is { } itemId && ItemName(adventure, itemId, world, l) is { } item && !LiesHere(item, world, answerActions))
            {
                errors.Add(LocalizedText.Create(lang => lang.Pick(
                    $"« rewards » : « {label} » demande que « {item} » soit posé ici, et il n'y est pas : si le personnage le pose, ajoute leave_item ; sinon retire cette récompense de « rewards ».",
                    $"\"rewards\": \"{label}\" needs \"{item}\" to lie here, and it does not: if the character puts it down, add leave_item; otherwise remove this reward from \"rewards\".")));
                continue;
            }
            if (found.Reward.Choice is { } choice && granted.FirstOrDefault(g => g.Reward.Choice == choice) is { } other)
            {
                errors.Add(LocalizedText.Create(lang => lang.Pick(
                    $"« rewards » : « {other.Reward.Label[l]} » et « {label} » sont les deux issues d'un même choix : ne garde que celle que le joueur a choisie, ou aucune s'il n'a pas choisi.",
                    $"\"rewards\": \"{other.Reward.Label[l]}\" and \"{label}\" are the two ways of one choice: keep only the one the player chose, or neither if they did not choose.")));
                continue;
            }
            granted.Add(new GrantedReward(found.Key, found.Reward, [.. found.Reward.Grants.Select(g => Grant(g, found.Reward.Label[l], actions))]));
        }
        return errors.Count > 0 ? ([], LocalizedText.Create(lang => string.Join(" ", errors.Select(e => e[lang])))) : (granted, null);
    }

    /// <summary>A planned reward's action, its "reason" filled with the reward's label when the action has one.</summary>
    private static GmAction Grant(System.Text.Json.JsonElement grant, string label, IReadOnlyList<GmActionDefinition> actions)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(grant.GetRawText())!.AsObject();
        var type = node["type"]!.GetValue<string>();
        if (node["reason"] is null && actions.FirstOrDefault(a => a.Type == type)?.Parameters.Any(p => p.Name == "reason") == true)
            node["reason"] = label;
        return new GmAction(type, System.Text.Json.JsonSerializer.SerializeToElement(node));
    }

    /// <summary>Name of the adventure's (or its world's) item <paramref name="id"/>, in the game's language.</summary>
    private static string? ItemName(Adventure adventure, string id, WorldState world, Language l) =>
        adventure.FindItem(id)?.Name[l] ?? world.Locations.SelectMany(p => p.Items).FirstOrDefault(i => i.Id == id)?.Name;

    /// <summary>The item lies at the character's place (not carried by an NPC), or the answer puts it down there.</summary>
    private static bool LiesHere(string item, WorldState world, IReadOnlyList<GmAction> answerActions)
    {
        if (world.CurrentLocation?.FindItem(item) is { Holder: null })
            return true;
        var itemWords = WorldState.NameWords(item).ToHashSet(StringComparer.Ordinal);
        return answerActions.Any(a => a.Type == WorldActions.LeaveItem && a.GetText("item") is { } left
            && (WorldState.SameName(left, item) || WorldState.NameWords(left).Where(w => w.Length >= 3).ToList() is { Count: > 0 } words && words.All(itemWords.Contains)));
    }

    /// <summary>"award_xp 75 ; give_money 25 po": what a planned reward grants, for the GM.</summary>
    public static string DescribeGrants(AdventureReward reward) => string.Join(" ; ", reward.Grants.Select(g =>
        string.Join(" ", g.EnumerateObject().Where(p => p.Name != "reason")
            .Select(p => p.Value.ValueKind == System.Text.Json.JsonValueKind.String ? p.Value.GetString() : p.Value.GetRawText()))));

    /// <summary>Values of the "fight" field ("none", then the planned fights the system can start); null when there is none.</summary>
    public static IReadOnlyList<string>? FightChoices(Adventure adventure, AdventureProgress progress, IGameRules rules, Language l, WorldState? world = null)
    {
        if (progress.Completed)
            return null;
        var fights = PlannedFights(adventure, progress, rules, l, world).ToList();
        return fights.Count == 0 ? null : [NoCheck[l], .. fights.Select(f => f.Encounter.Label[l])];
    }

    /// <summary>Planned fights the system can start, not fought yet in this game and with a foe still alive, with their key.</summary>
    private static IEnumerable<(AdventureEncounter Encounter, string Key)> PlannedFights(Adventure adventure, AdventureProgress progress, IGameRules rules, Language l, WorldState? world) =>
        adventure.FindScene(progress.SceneId)!.Encounters
            .Select((encounter, index) => (encounter, AdventureProgress.FightKey(progress.SceneId, index)))
            .Where(e => !progress.Used.Contains(e.Item2) && e.encounter.Foes.All(f => rules.FoeAction(f, l) is not null)
                && Foes(adventure, e.encounter, progress, world).Any());

    /// <summary>
    /// The actions starting the planned fight named by the "fight" field, null for "none" or a missing field;
    /// an error for the GM when the label is unknown.
    /// </summary>
    public static (IReadOnlyList<GmAction>? Actions, LocalizedText? Error) PlannedFight(string? label, Adventure adventure, AdventureProgress progress, IGameRules rules, Language l, WorldState? world = null)
        => PlannedFight(label, adventure, progress, rules, l, out _, world);

    public static (IReadOnlyList<GmAction>? Actions, LocalizedText? Error) PlannedFight(string? label, Adventure adventure, AdventureProgress progress, IGameRules rules, Language l, out string? key, WorldState? world = null)
    {
        key = null;
        if (label is null || FightChoices(adventure, progress, rules, l, world) is not { } choices || WorldState.SameName(label, NoCheck[l]))
            return (null, null);
        var found = PlannedFights(adventure, progress, rules, l, world)
            .FirstOrDefault(e => WorldState.SameName(e.Encounter.Label.French, label) || WorldState.SameName(e.Encounter.Label.English, label));
        var encounter = found.Encounter;
        key = found.Key;
        return encounter is not null
            ? ([.. Foes(adventure, encounter, progress, world).Select(f => rules.FoeAction(f, l, NpcName(adventure, f, l), progress.FightSurprise)!)], null)
            : (null, LocalizedText.Create(lang => lang.Pick(
                $"« fight » : « {label} » n'est pas un combat prévu ; valeurs possibles : {string.Join(", ", choices.Select(c => $"« {c} »"))}.",
                $"\"fight\": \"{label}\" is not a planned fight; possible values: {string.Join(", ", choices.Select(c => $"\"{c}\""))}.")));
    }

    /// <summary>
    /// An answer that starts by hand (rule-system actions, "fight" left to "none") one of the scene's planned fights, against
    /// the same opponent (first parameter of the action, e.g. the creature): read as that planned fight, so that it starts
    /// as written (foes, distance, NPC names) instead of being judged as an improvised fight. An answer that names a planned
    /// fight in "fight" and also starts its foes by hand: those duplicates are dropped (the planned fight starts them).
    /// </summary>
    public static GmResponse AdoptPlannedFight(GmResponse response, Adventure adventure, AdventureProgress progress, IGameRules rules,
        IReadOnlyList<GmActionDefinition> actions, Language l, WorldState? world = null)
    {
        if (progress.Completed)
            return response;
        bool none = response.Fight is not { } named || WorldState.SameName(named, NoCheck[l]);
        foreach (var (encounter, _) in PlannedFights(adventure, progress, rules, l, world))
        {
            if (!none && !Languages.All.Any(lang => WorldState.SameName(encounter.Label[lang], response.Fight!)))
                continue;
            var planned = Foes(adventure, encounter, progress, world).Select(f => rules.FoeAction(f, l, NpcName(adventure, f, l), progress.FightSurprise)!).ToList();
            var started = response.Actions.Where(a => StartsFoe(a, planned, actions)).ToList();
            if (started.Count > 0)
                return response with { Fight = encounter.Label[l], Actions = [.. response.Actions.Except(started)] };
        }
        return response;
    }

    /// <summary>
    /// A change_location without description to the title of an adventure scene ("The Altar of Sheaves", "Back to Mistmere")
    /// instead of a place: Qwen4 35B A3B did it about 25 times in its 12-class pass, then was asked to describe the scene as a
    /// new place. The move goes to that scene's place (its name and description); it is dropped when the scene has no place of
    /// its own (it happens where the character is, and the "scene" field moves the story).
    /// </summary>
    public static GmResponse SceneTitlesAsPlaces(GmResponse response, Adventure adventure, WorldState world, Language l)
    {
        var actions = new List<GmAction>();
        bool changed = false;
        foreach (var action in response.Actions)
        {
            if (action.Type != WorldActions.ChangeLocation || action.GetText("description") is not null
                || action.GetText("location") is not { } name || WorldActions.Destination(action, world) is not null
                || adventure.Scenes.FirstOrDefault(s => Languages.All.Any(lang => WorldState.PlaceCore(s.Title[lang]) == WorldState.PlaceCore(name))) is not { } scene)
            {
                actions.Add(action);
                continue;
            }
            changed = true;
            if (scene.Location is not { } place)
                continue;
            var arguments = System.Text.Json.Nodes.JsonNode.Parse(action.Arguments.GetRawText())!.AsObject();
            arguments["location"] = place.Name[l];
            arguments["description"] = place.Description[l];
            actions.Add(new GmAction(action.Type, System.Text.Json.JsonSerializer.SerializeToElement(arguments)));
        }
        return changed ? response with { Actions = actions } : response;
    }

    /// <summary>The planned fights of <paramref name="scene"/> already fought in this game.</summary>
    private static IEnumerable<AdventureEncounter> FoughtHere(AdventureScene scene, AdventureProgress progress) =>
        scene.Encounters.Where((e, i) => progress.Used.Contains(AdventureProgress.FightKey(scene.Id, i)));

    /// <summary>The prompt's line naming the scene's planned fights already fought, so that the GM does not start them again.</summary>
    private static string FoughtLine(Language l, IReadOnlyList<AdventureEncounter> fought)
    {
        var labels = string.Join(" ; ", fought.Select(e => $"« {e.Label[l]} »"));
        return l.Pick($"Combats prévus déjà livrés dans cette scène (ne les relance pas) : {labels}.",
            $"Planned fights already fought in this scene (do not start them again): {labels.Replace("« ", "\"").Replace(" »", "\"")}.");
    }

    /// <summary>The action starts one of <paramref name="planned"/>'s opponents: same type, same first parameter (the creature).</summary>
    private static bool StartsFoe(GmAction action, IReadOnlyList<GmAction> planned, IReadOnlyList<GmActionDefinition> actions) =>
        planned.Any(p => p.Type == action.Type
            && actions.FirstOrDefault(d => d.Type == action.Type)?.Parameters.FirstOrDefault()?.Name is { } key
            && action.GetText(key) is { } mine && p.GetText(key) is { } theirs && WorldState.SameName(mine, theirs));

    /// <summary>
    /// One-shot net: an answer starting by hand a planned fight of the current scene that already took place (its opponents'
    /// creatures, e.g. "2 bandits and a wolf" again once the camp's fight was won) — small models replay the scene's fight when
    /// the player lingers there. Null when there is none.
    /// </summary>
    public static LocalizedText? RepeatedFight(GmResponse response, Adventure adventure, AdventureProgress progress, IGameRules rules,
        IReadOnlyList<GmActionDefinition> actions, Language l)
    {
        if (progress.Completed || adventure.FindScene(progress.SceneId) is not { } scene)
            return null;
        foreach (var (encounter, index) in scene.Encounters.Select((e, i) => (e, i)))
        {
            if (!progress.Used.Contains(AdventureProgress.FightKey(scene.Id, index)))
                continue;
            var planned = encounter.Foes.Select(f => rules.FoeAction(f, l)).OfType<GmAction>().ToList();
            if (response.Actions.Any(a => StartsFoe(a, planned, actions)))
                return LocalizedText.Create(lang => lang.Pick(
                    $"le combat prévu « {encounter.Label[lang]} » a déjà eu lieu dans cette scène : ne le relance pas, retire l'action qui le recommence et raconte la suite (le lieu après le combat, ce que le personnage peut faire maintenant, les sorties de la scène). S'il s'agit vraiment de nouveaux adversaires, renvoie ta réponse telle quelle.",
                    $"the planned fight \"{encounter.Label[lang]}\" already took place in this scene: do not start it again, remove the action that restarts it and narrate what comes next (the place after the fight, what the character can do now, the scene's exits). If these really are new opponents, send your answer back unchanged."));
        }
        return null;
    }

    /// <summary>
    /// One-shot net: an answer that stays in a scene with no planned fight left and starts by hand the creatures of a planned
    /// fight of an exit scene, not fought yet ("The first dead emerge…": Qwen4 played the siege's first wave in the scene before
    /// it, with foes of its own, then the siege played its two waves — a lone ranger died there). The GM is asked to move to that
    /// scene, where the planned fight starts as written. Null when there is none.
    /// </summary>
    public static LocalizedText? FightAhead(GmResponse response, Adventure adventure, AdventureProgress progress, IGameRules rules,
        IReadOnlyList<GmActionDefinition> actions, Language l, WorldState? world = null)
    {
        if (progress.Completed || Resolve(response.Scene, adventure, progress) is not { Next: null, End: false }
            || response.Fight is { } named && !WorldState.SameName(named, NoCheck[l])
            || PlannedFights(adventure, progress, rules, l, world).Any())
            return null;
        foreach (var exit in AdventureTasks.WithinReach(adventure, progress))
        {
            var next = adventure.FindScene(exit.Scene)!;
            foreach (var (encounter, index) in next.Encounters.Select((e, i) => (e, i)))
            {
                if (progress.Used.Contains(AdventureProgress.FightKey(next.Id, index)))
                    continue;
                var planned = encounter.Foes.Select(f => rules.FoeAction(f, l)).OfType<GmAction>().ToList();
                if (response.Actions.Any(a => StartsFoe(a, planned, actions)))
                    return LocalizedText.Create(lang => lang.Pick(
                        $"ces adversaires sont ceux du combat prévu « {encounter.Label[lang]} » de la scène « {next.Title[lang]} » ({exit.When[lang].TrimEnd('.')}) : s'ils arrivent maintenant, mets « scene » à « {next.Title[lang]} » et retire les actions qui les font combattre ; ce combat s'y jouera tel qu'il est prévu. S'il s'agit vraiment d'autres adversaires, renvoie ta réponse telle quelle.",
                        $"these foes are those of the planned fight \"{encounter.Label[lang]}\" of the scene \"{next.Title[lang]}\" ({exit.When[lang].TrimEnd('.')}): if they are arriving now, set \"scene\" to \"{next.Title[lang]}\" and remove the actions that make them fight; that fight will be played there as planned. If these really are other foes, send your answer back unchanged."));
            }
        }
        return null;
    }

    /// <summary>
    /// The foes of a planned fight, at the distance set by a planned check if any (<see cref="AdventureProgress.FightDistance"/>),
    /// without the NPCs who are dead or gone in <paramref name="world"/>.
    /// </summary>
    public static IEnumerable<AdventureFoe> Foes(Adventure adventure, AdventureEncounter encounter, AdventureProgress progress, WorldState? world = null) => encounter.Foes
        .Where(f => f.Npc is null || world is null || adventure.FindNpc(f.Npc) is not { } npc
            || world.Npcs.FirstOrDefault(n => n.SourceId == npc.Id || Languages.All.Any(l => WorldState.SameName(n.Name, npc.Name[l]))) is not { } state
            || state.Status == NpcStatus.Alive)
        .Select(f => progress.FightDistance is { } distance ? f with { Distance = distance } : f);

    /// <summary>Name of the NPC a foe is (<see cref="AdventureFoe.Npc"/>), in <paramref name="l"/>; null for a plain creature.</summary>
    public static string? NpcName(Adventure adventure, AdventureFoe foe, Language l) =>
        foe.Npc is { } id && adventure.FindNpc(id) is { } npc ? npc.Name[l] : null;

    /// <summary>
    /// The NPC of the adventure named <paramref name="name"/> (a foe killed in a fight), as the world state knows it: found
    /// by name or source id, or added (met) when the GM had not introduced it yet. Null when the adventure has no such NPC.
    /// </summary>
    public static Npc? NpcState(Adventure adventure, WorldState world, string name)
    {
        var npc = adventure.Npcs.FirstOrDefault(n => Languages.All.Any(l => WorldState.SameName(n.Name[l], name)));
        if (npc is null)
            return world.FindNpc(name);
        if ((world.Npcs.FirstOrDefault(n => n.SourceId == npc.Id) ?? world.FindNpc(name)) is { } known)
            return known;
        var added = new Npc
        {
            Id = WorldState.NewId(name, world.Npcs.Select(n => n.Id)),
            Name = name,
            Description = npc.Description[Languages.All.First(l => WorldState.SameName(npc.Name[l], name))],
            Attitude = npc.Attitude,
            LocationId = world.CurrentLocationId,
            Creature = npc.Creature,
        };
        world.Npcs.Add(added);
        return added;
    }

    /// <summary>
    /// A departure the GM narrated without moving the character (the "scene" field kept the current scene): an exit of the
    /// current scene is named both in what the player announced and in the narration (by a word of its title, its place or its condition
    /// that the current scene's title, place, goal and notes do not have), and the answer does not leave it for later. Returns the
    /// correction for the GM, who may keep its answer if the character does not leave.
    /// </summary>
    /// <param name="announced">The player's last input and the intents listed since.</param>
    /// <param name="motion">The exit's word must stand in a narration sentence with a word of motion (<see cref="ContinuityChecks.MotionWords"/>):
    /// medium quality, where Claude Haiku's NPCs telling of the next place in indirect speech were taken for departures.</param>
    /// <param name="intents">What the player's latest input attempts, by kind (null: not known): without a departure among them, the character stays.</param>
    public static LocalizedText? MissedSceneChange(Adventure adventure, AdventureProgress progress, GmResponse response, IReadOnlyList<string> announced,
        bool motion = false, IReadOnlyList<GmIntent>? intents = null)
    {
        if (intents is not null && !Departs(intents))
            return null;
        if (progress.Completed || response.Narration.Length == 0 || Resolve(response.Scene, adventure, progress) is not { Next: null, End: false })
            return null;
        var current = adventure.FindScene(progress.SceneId)!;
        if (current.IsFinal)
            return null;
        var own = Words(current).ToHashSet(StringComparer.Ordinal);
        // Words of the current scene's goal and notes (its NPCs, its objects: "free Pell") do not mean leaving it.
        var here = new[] { current.Goal.French, current.Goal.English, current.Notes.French, current.Notes.English }.SelectMany(Words).ToHashSet(StringComparer.Ordinal);
        // What NPCs say (« the Bramble Path is the shortest way ») does not move the character.
        var narration = (motion
            ? System.Text.RegularExpressions.Regex.Split(ContinuityChecks.WithoutSpeech(response.Narration), @"[.!?;
…]+")
                .Select(t => Words(t).ToList()).Where(t => t.Any(ContinuityChecks.MotionWords.Contains)).SelectMany(t => t)
            : Words(ContinuityChecks.WithoutSpeech(response.Narration))).ToHashSet(StringComparer.Ordinal);
        var player = announced.SelectMany(Words).ToHashSet(StringComparer.Ordinal);
        var later = (response.Remaining ?? []).SelectMany(Words).ToHashSet(StringComparer.Ordinal);
        // What the answer records as told by an NPC or learned (Aldric's account of the shrine, in indirect speech) is no departure.
        later.UnionWith(response.Actions.Where(a => a.Type is WorldActions.NpcTold or WorldActions.RecordFact)
            .SelectMany(a => new[] { a.GetText("info"), a.GetText("fact") }).OfType<string>().SelectMany(Words));
        var exits = AdventureTasks.WithinReach(adventure, progress);
        foreach (var way in exits)
        {
            var exit = adventure.FindScene(way.Scene)!;
            // The exit's condition ("the character heads for the shrine hill") names where the character goes even when the
            // next scene's title does not; words shared with another exit's condition do not tell them apart.
            var others = exits.Where(e => e != way).SelectMany(e => Words(e.When.French).Concat(Words(e.When.English))).ToHashSet(StringComparer.Ordinal);
            var condition = Words(way.When.French).Concat(Words(way.When.English)).Where(w => !others.Contains(w));
            var word = Words(exit).Concat(condition).Where(w => w.Length >= 4 && !own.Contains(w) && !here.Contains(w) && !ConditionWords.Contains(w))
                .FirstOrDefault(w => narration.Contains(w) && player.Contains(w) && !later.Contains(w));
            if (word is null)
                continue;
            return LocalizedText.Create(l => l.Pick(
                $"ta narration fait partir le personnage vers « {exit.Title[l]} », mais « scene » reste « {current.Title[l]} ». Renvoie la même réponse avec seulement scene = « {exit.Title[l]} » (ta narration peut rester telle quelle : le moteur te donnera ensuite la scène suivante). Garde « {current.Title[l]} » seulement si le personnage ne s'y rend pas du tout.",
                $"your narration takes the character towards \"{exit.Title[l]}\", but \"scene\" stays \"{current.Title[l]}\". Send the same answer with only scene = \"{exit.Title[l]}\" (your narration may stay as it is: the engine will then give you the next scene). Keep \"{current.Title[l]}\" only if the character does not go there at all."));
        }
        return null;

    }

    /// <summary>
    /// The reverse of <see cref="MissedSceneChange"/>: the answer moves to an exit while the player's input neither leaves nor
    /// names where that exit leads. The haunted house's vault, once quiet: "examine the bones before leaving" was narrated in
    /// the vault with "scene" at the village the next morning. The GM may keep its answer: an exit's condition may be met
    /// without the player going anywhere. In 1212 saved answers, 3 of the 99 scene changes are caught, all three too early.
    /// An input that only acts on what is at hand (<see cref="ActsOnTheSpot"/>) is protected even from a narration that leaves:
    /// "pick up the coins" had the character walk home.
    /// </summary>
    /// <param name="intents">What the input attempts, by kind.</param>
    public static LocalizedText? EarlySceneChange(Adventure adventure, AdventureProgress progress, GmResponse response, string input, IReadOnlyList<GmIntent> intents)
    {
        bool onTheSpot = ActsOnTheSpot(intents);
        // Without a narration, only what the player attempts can tell: a move to the next scene that says nothing took the
        // character away while they searched the grain sacks "before leaving" (deeds-willowford, 2026-12-28).
        if (progress.Completed || response.Narration.Length == 0 && !onTheSpot || Resolve(response.Scene, adventure, progress).Next is not { } next
            || Departs(intents) || NamesExit(adventure, progress, input))
            return null;
        var current = adventure.FindScene(progress.SceneId)!;
        var words = Words(WithoutLaterDeparture(input)).ToHashSet(StringComparer.Ordinal);
        if (!onTheSpot && TellsTheWay(response.Narration))
            return null;
        var here = Words(current).Concat(new[] { current.Goal.French, current.Goal.English, current.Notes.French, current.Notes.English }.SelectMany(Words))
            .ToHashSet(StringComparer.Ordinal);
        var condition = current.Exits.Where(e => e.Scene == next.Id).SelectMany(e => Words(e.When.French).Concat(Words(e.When.English)));
        if (condition.Any(w => w.Length >= 4 && !here.Contains(w) && !ConditionWords.Contains(w) && words.Contains(w)))
            return null;
        // Told on the way already, or nothing told: the same narration would not do, the departure has to go.
        if (onTheSpot && (response.Narration.Length == 0 || TellsTheWay(response.Narration) || response.Actions.Any(a => a.Type is WorldActions.ChangeLocation or WorldActions.Travel)))
            return LocalizedText.Create(l => l.Pick(
                $"ta réponse emmène le personnage vers « {next.Title[l]} », alors que le joueur a seulement dit « {input} » : c'est lui qui décide de partir. Récris la réponse avec scene = « {current.Title[l]} » : raconte ce qu'il fait ici et ce que cela donne, sans départ ni trajet ni changement de lieu, puis rends-lui la main.",
                $"your answer takes the character to \"{next.Title[l]}\", while the player only said \"{input}\": leaving is their decision. Write the answer again with scene = \"{current.Title[l]}\": tell what they do here and what comes of it, without any departure, journey or change of place, then give them the turn back."));
        return LocalizedText.Create(l => l.Pick(
            $"« scene » passe à « {next.Title[l]} », alors que le joueur agit encore ici (« {input} ») et n'annonce pas son départ : le personnage serait emmené ailleurs aussitôt, sans pouvoir poursuivre. Renvoie la même réponse avec scene = « {current.Title[l]} » ; la scène changera quand le joueur partira. Garde « {next.Title[l]} » seulement si ta narration emmène vraiment le personnage là-bas.",
            $"\"scene\" moves to \"{next.Title[l]}\", while the player still acts here (\"{input}\") and does not say they leave: the character would be taken elsewhere at once, unable to go on. Send the same answer with scene = \"{current.Title[l]}\"; the scene will change when the player leaves. Keep \"{next.Title[l]}\" only if your narration really takes the character there."));
    }

    /// <summary>
    /// Whether the player only acts on what is at hand ("ramasser les pièces", "je prends la bourse"): a departure in the answer
    /// is then the GM's own idea.
    /// </summary>
    internal static bool ActsOnTheSpot(IReadOnlyList<GmIntent> intents) => intents.All(i => i.Kind is GmIntent.Search or GmIntent.Take
        or GmIntent.Give or GmIntent.Rest or GmIntent.Cast or GmIntent.Use);

    /// <summary>Whether the player's character leaves for another place, in what an input attempts.</summary>
    private static bool Departs(IReadOnlyList<GmIntent> intents) => intents.Any(i => i is { Kind: GmIntent.Go, By: null });

    /// <summary>The narration itself moves the character: "vous" or "you" right before a word of motion ("Vous descendez", "you both leave").</summary>
    private static bool TellsTheWay(string narration)
    {
        var words = Words(ContinuityChecks.WithoutSpeech(narration)).ToList();
        return words.Where((w, i) => w is "vous" or "you" && words.Skip(i + 1).Take(2).Any(m => ContinuityChecks.MotionWords.Contains(m)
            || m is "repartez" or "remontez" or "redescendez" or "rentrez" or "regagnez")).Any();
    }

    /// <summary>
    /// The NPCs of the current scene's exit scenes who are not in the current scene, with the first exit scene that has them:
    /// the character meets them by changing scene. Not those following the character or dead.
    /// </summary>
    public static IReadOnlyList<(AdventureNpc Npc, AdventureScene Scene)> ElsewhereNpcs(Adventure adventure, AdventureProgress progress, WorldState world, Language l)
    {
        if (progress.Completed)
            return [];
        var current = adventure.FindScene(progress.SceneId)!;
        var found = new List<(AdventureNpc, AdventureScene)>();
        var seen = current.Npcs.ToHashSet(StringComparer.Ordinal);
        foreach (var exit in AdventureTasks.WithinReach(adventure, progress).Select(e => adventure.FindScene(e.Scene)!))
            foreach (var id in exit.Npcs.Where(seen.Add))
            {
                if (adventure.FindNpc(id) is not { } npc
                    || WorldNpc(npc, world, l) is { } state && (state.Following || state.Status != NpcStatus.Alive || state.LocationId is { } at && at == world.CurrentLocationId && state.Met))
                    continue;
                found.Add((npc, exit));
            }
        return found;
    }

    private static Npc? WorldNpc(AdventureNpc npc, WorldState world, Language l) =>
        world.Npcs.FirstOrDefault(w => (npc.FromWorld && w.SourceId == npc.Id) || WorldState.SameName(w.Name, npc.Name[l]));

    /// <summary>
    /// For the reminder (<see cref="GmQuality.Medium"/>): the NPCs of the exit scenes, who are not here. Claude held a whole
    /// conversation with Osric, at the market, while the game stayed in the temple scene: his planned checks and the chalice
    /// stayed out of reach. Empty when there are none.
    /// </summary>
    public static string Elsewhere(Adventure adventure, AdventureProgress progress, WorldState world, Language l)
    {
        var npcs = ElsewhereNpcs(adventure, progress, world, l);
        return npcs.Count == 0 ? ""
            : Elsewhere(l, string.Join(l.Pick(" ; ", "; "), npcs.Select(n => l.Pick($"{n.Npc.Name[l]} (scène « {n.Scene.Title[l]} »)", $"{n.Npc.Name[l]} (scene \"{n.Scene.Title[l]}\")"))));
    }

    public static string Elsewhere(Language l, string npcs) => l.Pick(
        $"Ailleurs dans l'aventure, pas ici : {npcs}. Ils ne parlent ni n'agissent ici : si le joueur s'adresse à l'un d'eux d'ici, raconte qu'il n'est pas là et propose d'aller le trouver dans « suggestions » ; change de scène (champ « scene ») quand le joueur dit y aller. Parler d'eux ici ne les fait pas venir.",
        $"Elsewhere in the adventure, not here: {npcs}. They neither speak nor act here: if the player addresses one of them from here, narrate that they are not there and offer to go and find them in \"suggestions\"; change scenes (\"scene\" field) when the player says they go. Talking about them here does not bring them.");

    /// <summary>
    /// An NPC of an exit scene (<see cref="ElsewhereNpcs"/>) speaking or acting on the spot while "scene" stays put: outside quoted
    /// speech, a sentence starts with their name ("Osric leans over his counter", "says Osric") or attributes a line to them
    /// ("Behind the stall, Osric: « … »"), and names no NPC who is here ("Ysolde speaks of Osric: « … »" is a mention). Returns
    /// the correction for the GM, who may keep its answer if the NPC really came.
    /// </summary>
    public static LocalizedText? ElsewhereNpc(Adventure adventure, AdventureProgress progress, GmResponse response, WorldState world, Language language)
    {
        if (progress.Completed || response.Narration.Length == 0 || Resolve(response.Scene, adventure, progress) is not { Next: null, End: false })
            return null;
        var elsewhere = ElsewhereNpcs(adventure, progress, world, language);
        if (elsewhere.Count == 0)
            return null;
        var current = adventure.FindScene(progress.SceneId)!;
        // Who is here: the scene's NPCs, those met at this place, the party's followers (the hero is "you").
        var present = current.Npcs.Select(adventure.FindNpc).OfType<AdventureNpc>().SelectMany(n => new[] { n.Name.French, n.Name.English })
            .Concat(world.Npcs.Where(n => n.Following || n.Met && n.LocationId is { } at && at == world.CurrentLocationId).Select(n => n.Name))
            .SelectMany(NameKeys).ToHashSet(StringComparer.Ordinal);
        var others = adventure.Npcs.Where(n => elsewhere.All(e => e.Npc.Id != n.Id)).SelectMany(n => new[] { n.Name.French, n.Name.English })
            .SelectMany(Words).ToHashSet(StringComparer.Ordinal);
        const string speech = "speechmark";
        var sentences = System.Text.RegularExpressions.Regex.Split(ContinuityChecks.MarkSpeech(response.Narration.Replace('’', '\''), speech), @"[.!?;\n…]+")
            .Select(s => System.Text.RegularExpressions.Regex.Split(s, @"[^\p{L}\p{N}']+").Where(w => w.Length > 0).ToList())
            .Where(s => s.Count > 0).ToList();
        foreach (var (npc, scene) in elsewhere)
        {
            var keys = new[] { npc.Name.French, npc.Name.English }.SelectMany(NameKeys).Where(k => !others.Contains(k)).ToHashSet(StringComparer.Ordinal);
            if (keys.Count == 0)
                continue;
            foreach (var raw in sentences)
            {
                bool quoted = raw.Any(w => w == speech);
                var words = raw.Where(w => w != speech).ToList();
                // A capitalized word of the name, not possessive ("Osric's stall", "l'échoppe d'Osric").
                int at = words.FindIndex(w => char.IsUpper(w[0]) && keys.Contains(TextKeys.Normalize(w)));
                if (at < 0 || !quoted && at > 2 || words.SelectMany(w => w.Split('\'')).Any(w => present.Contains(TextKeys.Normalize(w)) && !keys.Contains(TextKeys.Normalize(w))))
                    continue;
                if (words.Any(w => w.EndsWith("'s", StringComparison.Ordinal) && keys.Contains(TextKeys.Normalize(w[..^2]))))
                    continue;
                // What the reminder asks for: "Osric is not here", « Osric n'est pas là ».
                if (words.SelectMany(w => w.Split('\'')).Select(TextKeys.Normalize).Any(AbsenceWords.Contains))
                    continue;
                var exit = current.Exits.First(e => e.Scene == scene.Id);
                return LocalizedText.Create(l => l.Pick(
                    $"ta narration fait parler ou agir ici {npc.Name[l]}, qui est dans la scène « {scene.Title[l]} » (sortie : {exit.When[l].TrimEnd('.')}), mais « scene » reste « {current.Title[l]} » : ses tests, objets et récompenses prévus ne se jouent que dans sa scène. Réécris sans {npc.Name[l]} sur place : si le joueur s'adresse à {npc.Name[l]}, raconte que {npc.Name[l]} n'est pas là et propose d'aller le trouver dans « suggestions » ; ne fais pas partir le personnage à sa place. Seulement si le joueur a dit se rendre auprès de {npc.Name[l]}, renvoie ta réponse avec scene = « {scene.Title[l]} » et une narration qui s'arrête au départ (ce qu'il veut de {npc.Name[l]} va dans « remaining »). Si {npc.Name[l]} se trouve vraiment ici, renvoie ta réponse telle quelle.",
                    $"your narration has {npc.Name[l]} speak or act here, but {npc.Name[l]} is in the scene \"{scene.Title[l]}\" (exit: {exit.When[l].TrimEnd('.')}) and \"scene\" stays \"{current.Title[l]}\": their planned checks, items and rewards are only played in their scene. Rewrite without {npc.Name[l]} on the spot: if the player addresses {npc.Name[l]}, narrate that {npc.Name[l]} is not there and offer to go and find them in \"suggestions\"; do not make the character leave in the player's stead. Only if the player said they go to {npc.Name[l]}, send your answer again with scene = \"{scene.Title[l]}\" and a narration that stops at the departure (what they want from {npc.Name[l]} goes in \"remaining\"). If {npc.Name[l]} really came here, send your answer again unchanged."));
            }
        }
        return null;
    }

    /// <summary>Words saying that someone is not there, in either language (normalized; "isn't" splits into "isn" and "t").</summary>
    private static readonly HashSet<string> AbsenceWords = new(StringComparer.Ordinal)
    {
        "not", "isn", "wasn", "never", "nowhere", "absent", "elsewhere", "gone",
        "pas", "jamais", "absente", "ailleurs", "nulle",
    };

    /// <summary>The words that tell a name apart (4 letters or more, not a title or article), normalized.</summary>
    private static IEnumerable<string> NameKeys(string name) => Words(name).Where(w => w.Length >= 4 && !GmPrompts.CommonWords.Contains(w));

    /// <summary>
    /// For the reminder (<see cref="GmQuality.Medium"/>): what the current scene still holds that the character has not met or
    /// found — its NPCs not met yet, the hidden things of the place —, lest the GM skip them (Wenna never questioned, Hedda never
    /// met, the archivist's key never found). Empty when nothing is left.
    /// </summary>
    public static string ToDiscover(Adventure adventure, AdventureProgress progress, WorldState world, Language l)
    {
        if (progress.Completed)
            return "";
        var current = adventure.FindScene(progress.SceneId)!;
        var unmet = current.Npcs.Select(adventure.FindNpc).OfType<AdventureNpc>()
            .Where(n => world.Npcs.FirstOrDefault(w => (n.FromWorld && w.SourceId == n.Id) || WorldState.SameName(w.Name, n.Name[l])) is not { Met: true })
            .Select(n => n.Name[l]).ToList();
        var hidden = world.CurrentLocation?.Items.Where(i => i.Hidden && i.Spot is not null).Select(i => l.Pick($"quelque chose {i.Spot}", $"something {i.Spot}")).ToList() ?? [];
        var parts = new List<string>();
        if (unmet.Count > 0)
            parts.Add(l.Pick($"PNJ de la scène pas encore rencontrés : {string.Join(", ", unmet)}", $"NPCs of the scene not met yet: {string.Join(", ", unmet)}"));
        if (hidden.Count > 0)
            parts.Add(l.Pick($"caché ici : {string.Join(", ", hidden)}", $"hidden here: {string.Join(", ", hidden)}"));
        return parts.Count == 0 ? "" : ToDiscover(l, string.Join(l.Pick(" ; ", "; "), parts));
    }

    public static string ToDiscover(Language l, string parts) => l.Pick(
        $"Encore à découvrir dans cette scène ({parts}) : ne le révèle pas de toi-même, mais fais-le exister quand le joueur s'intéresse aux gens ou aux lieux, et offre parfois une piste vers lui dans « suggestions ».",
        $"Still to discover in this scene ({parts}): do not reveal it on your own, but make it exist when the player takes an interest in the people or the place, and sometimes offer a lead toward it in \"suggestions\".");

    /// <summary>
    /// For the reminder (<see cref="GmQuality.Medium"/>): the scene's planned fights not fought yet also break out when the foes
    /// come or attack on their own, as the notes plan it. The "fight" field is otherwise told to follow the player's attack or a
    /// failed check: Claude Haiku kept the first wave of the siege "still advancing" for eight inputs while the player waited at
    /// the gate, and the scene's fights never took place (Qwen3-14B did the same). Empty without such a fight.
    /// </summary>
    public static string FoesComing(Adventure adventure, AdventureProgress progress, IGameRules rules, Language l, WorldState? world = null) =>
        FightChoices(adventure, progress, rules, l, world) is { } fights
            ? FoesComing(l, string.Join(l.Pick(" ; ", "; "), fights.Skip(1).Select(f => l.Pick($"« {f} »", $"\"{f}\""))))
            : "";

    public static string FoesComing(Language l, string fights) => l.Pick(
        $"Combats prévus pas encore livrés : {fights}. Ils éclatent aussi quand les adversaires viennent ou attaquent d'eux-mêmes comme les notes le prévoient (une vague qui force le portail, une embuscade, une bête qui charge) : si le joueur les attend, se poste ou se prépare face à eux, ne retarde pas leur arrivée d'une réponse à l'autre, mets ce combat dans « fight ». Un adversaire que les notes laissent éviter (ruse, discrétion, négociation) n'attaque pas tant que le joueur tente de l'éviter.",
        $"Planned fights not fought yet: {fights}. They also break out when the foes come or attack on their own as the notes plan it (a wave forcing the gate, an ambush, a beast charging): if the player waits for them, takes position or prepares facing them, do not put off their arrival from one answer to the next, put that fight in \"fight\". A foe the notes let the character avoid (cunning, stealth, negotiation) does not attack while the player tries to avoid it.");

    /// <summary>
    /// For the reminder (<see cref="GmQuality.Medium"/>): the planned rewards of the scene still to earn, as its open goals, lest
    /// the GM's suggestions lead away first. Claude Haiku offered "take the south gate after Pell" before the chalice was
    /// obtained, and "go down the stairs" while Toby was still tied up: the player took them, the rewards were lost. Empty when
    /// none is left, in a final scene, or once the scene has dragged on (<see cref="StalledSceneNudge"/> brings the exits back).
    /// </summary>
    public static string OpenGoals(Adventure adventure, AdventureProgress progress, Language l, int sceneInputs)
    {
        if (progress.Completed || adventure.FindScene(progress.SceneId)!.IsFinal || sceneInputs >= StalledSceneNudge)
            return "";
        var open = AvailableRewards(adventure, progress).Select(r => r.Reward.Label[l]).ToList();
        return open.Count == 0 ? "" : OpenGoals(l, string.Join(l.Pick(" ; ", "; "), open.Select(o => l.Pick($"« {o} »", $"\"{o}\""))));
    }

    public static string OpenGoals(Language l, string goals) => l.Pick(
        $"Objectifs encore ouverts dans cette scène : {goals}. Tant que le joueur ne dit pas partir, la première de tes « suggestions » mène vers l'un d'eux (une personne à convaincre, un lieu à fouiller, un obstacle à franchir), avant toute sortie ; le joueur reste libre de partir.",
        $"Goals still open in this scene: {goals}. Until the player says they leave, the first of your \"suggestions\" leads toward one of them (someone to convince, a place to search, an obstacle to overcome), before any exit; the player stays free to leave.");

    /// <summary>The same in a scene whose task is still to do (<see cref="AdventureTasks.OpenTask"/>): the character may come back for it.</summary>
    public static string DepartureTask(Language l, string rewards) => l.Pick(
        $"Le joueur semble quitter cette scène, dont la tâche est encore à faire : {rewards}. Si le personnage part et l'a accomplie, mets sa récompense dans « rewards » ; sinon laisse-le partir : la tâche reste à faire, il pourra revenir. S'il reste, ignore ceci.",
        $"The player seems to be leaving this scene, whose task is still to do: {rewards}. If the character leaves and has done it, put its reward in \"rewards\"; otherwise let them go: the task stays to do, they may come back. If they stay, ignore this.");

    public static string DepartureRewards(Language l, string rewards) => l.Pick(
        $"Le joueur semble quitter cette scène alors que ces récompenses prévues sont encore ouvertes : {rewards}. Si le personnage part maintenant, mets dans « rewards » celles dont l'objectif a été atteint dans cette scène (franchir le passage compte quand c'est l'objectif) ; les autres seront perdues. S'il reste, ignore ceci.",
        $"The player seems to be leaving this scene while these planned rewards are still open: {rewards}. If the character leaves now, put in \"rewards\" those whose objective was reached in this scene (getting through counts when that is the objective); the others will be forgone. If they stay, ignore this.");

    /// <summary>Words of an input that leaves the place ("quitter la crypte", "head back"), in either language.</summary>
    private static readonly HashSet<string> LeaveWords = new(StringComparer.Ordinal)
    {
        "quitter", "quitte", "quittez", "partir", "pars", "repartir", "repars", "remonter", "remonte", "retourner", "retourne", "rentrer", "rentre",
        "leave", "leaves", "return", "returns", "back", "depart", "go",
    };

    /// <summary>
    /// The input without a departure put off ("examine the bones before leaving", « avant de partir, je fouille »): it says
    /// the character stays for now.
    /// </summary>
    private static string WithoutLaterDeparture(string input) =>
        System.Text.RegularExpressions.Regex.Replace(input, @"\b(?:avant\s+(?:de\s+|d['’]|que\s+)|before\s+)[^,.;:!?\n]*",
            m => Words(m.Value).Skip(1).Take(4).Any(w => LeaveWords.Contains(w) || ContinuityChecks.MotionWords.Contains(w)) ? " " : m.Value,
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// Whether an input (a suggestion) takes the character out of the current scene: it says leaving, or names one of its
    /// exits by a word of its title, place or condition that the current scene does not have.
    /// </summary>
    public static bool LeadsAway(Adventure adventure, AdventureProgress progress, string input)
    {
        return Words(WithoutLaterDeparture(input)).Any(LeaveWords.Contains) || NamesExit(adventure, progress, input);
    }

    /// <summary>Whether an input names one of the current scene's exits, by a word of its title or place that the current scene does not have.</summary>
    private static bool NamesExit(Adventure adventure, AdventureProgress progress, string input)
    {
        var current = adventure.FindScene(progress.SceneId)!;
        var words = Words(WithoutLaterDeparture(input)).ToHashSet(StringComparer.Ordinal);
        var own = Words(current).ToHashSet(StringComparer.Ordinal);
        var here = new[] { current.Goal.French, current.Goal.English, current.Notes.French, current.Notes.English }.SelectMany(Words).ToHashSet(StringComparer.Ordinal);
        return AdventureTasks.WithinReach(adventure, progress).Select(e => adventure.FindScene(e.Scene)!)
            .SelectMany(exit => Words(exit))
            .Any(w => w.Length >= 4 && !own.Contains(w) && !here.Contains(w) && !ConditionWords.Contains(w) && words.Contains(w));
    }

    /// <summary>
    /// Whether the player's input announces leaving the current scene, for the departure reminder (<see cref="DepartureRewards(Language, string)"/>):
    /// <see cref="LeadsAway"/>, or a word of motion with a word of an exit's title or place that the current scene's title and
    /// place do not have, even when its notes do ("Head out along the lake road after Pell", the market's notes telling of
    /// Pell's lake road).
    /// </summary>
    public static bool AnnouncesDeparture(Adventure adventure, AdventureProgress progress, string input)
    {
        if (LeadsAway(adventure, progress, input))
            return true;
        var words = Words(WithoutLaterDeparture(input)).ToHashSet(StringComparer.Ordinal);
        if (!words.Overlaps(ContinuityChecks.MotionWords))
            return false;
        var current = adventure.FindScene(progress.SceneId)!;
        var own = Words(current).ToHashSet(StringComparer.Ordinal);
        return AdventureTasks.WithinReach(adventure, progress).Select(e => adventure.FindScene(e.Scene)!).SelectMany(Words)
            .Any(w => w.Length >= 4 && !own.Contains(w) && !ConditionWords.Contains(w) && words.Contains(w));
    }

    /// <summary>Words that never say where the character goes (in exit conditions and titles).</summary>
    private static readonly HashSet<string> ConditionWords = new(StringComparer.Ordinal)
    {
        "personnage", "character", "characters", "their", "there", "where", "toward", "towards", "without", "after", "before",
        "avant", "apres", "quand", "lorsque", "depuis", "encore", "theirs", "heads", "goes", "leaves", "part", "repart",
        // Short words that name no place.
        "vers", "dans", "avec", "sans", "pour", "puis", "elle", "leur", "plus", "tout", "sont", "font", "fait", "etre", "avoir",
        "they", "them", "with", "into", "from", "back", "then", "once", "this", "that", "have", "been", "were", "will", "your",
    };

    private static IEnumerable<string> Words(string text) =>
        TextKeys.Words(text);

    /// <summary>Normalized words of a scene's titles and place names, in both languages.</summary>
    private static IEnumerable<string> Words(AdventureScene scene) =>
        new[] { scene.Title.French, scene.Title.English, scene.Location?.Name.French ?? "", scene.Location?.Name.English ?? "" }.SelectMany(Words);

    private static bool SameTitle(AdventureScene scene, string title) =>
        WorldState.SameName(scene.Title.French, title) || WorldState.SameName(scene.Title.English, title);

    /// <summary>The adventure section of the GM's system prompt: background, scenes, and the current scene in detail.</summary>
    /// <param name="results">How the current scene's planned checks already rolled ended (<see cref="CheckResults"/>), by their action.</param>
    public static string Prompt(Adventure adventure, AdventureProgress progress, IGameRules rules, Language l, WorldState? world = null, IReadOnlyDictionary<string, bool>? results = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine(l.Pick($"## Aventure : {adventure.Title[l]}", $"## Adventure: {adventure.Title[l]}"));
        if (progress.Completed)
        {
            sb.AppendLine(l.Pick(
                "L'aventure écrite est terminée. La partie continue librement, dans la continuité de ce qui a été joué.",
                "The written adventure is over. The game goes on freely, consistent with what was played."));
            return sb.ToString();
        }

        sb.AppendLine(l.Pick(
            """
            Tu mènes cette aventure écrite. Règles de l'aventure :
            - Suis sa trame et ses scènes, mais le joueur reste libre : s'il s'écarte, laisse-le faire et ramène-le vers l'intrigue par les PNJ et les événements, sans jamais décider à sa place.
            - La scène en cours ne contient que ce qui est écrit dans ses notes : n'invente aucune créature, aucun PNJ, aucun danger ni rebondissement qui n'y figure pas (les détails d'ambiance sont permis).
            - Quand le joueur tente une action des tests prévus, demande ce test (request_check) avec ce DD, puis raconte selon le résultat. Ces tests ne sont jamais facultatifs : ne donne pas le résultat sans le jet, et ne fais pas hésiter ou marchander indéfiniment un PNJ ou une créature pour l'éviter.
            - Ne révèle un secret ou un indice que quand le personnage le découvre (dialogue, exploration ou test réussi), et retiens-le alors avec record_fact. Un PNJ ne dit que ce qu'il sait (voir son secret), jamais le contexte secret.
            - Les notes sont pour toi seul : ne les recopie pas. Quand elles prévoient des variantes (« si… sinon… »), raconte seulement celle qui correspond à ce qui s'est passé.
            - Le champ « scene » (le premier de ta réponse) indique la scène où se trouve le personnage à la fin de ta narration : la scène en cours, ou une de ses suites dès que le joueur en remplit la condition (il annonce qu'il part, il se dirige vers le lieu suivant : n'attends pas qu'il y arrive ; même si sa phrase commence par autre chose, un repos, un achat, une conversation) : pas d'obstacle ni d'attente supplémentaire. Le moteur clôt alors la scène et te donne les notes de la suivante. Ne fais jamais partir le personnage de toi-même.
            - Les combats prévus ne sont pas obligatoires : ruse, discrétion ou négociation peuvent les éviter.
            """,
            """
            You run this written adventure. Adventure rules:
            - Follow its plot and scenes, but the player stays free: if they stray, let them, and steer them back toward the plot through NPCs and events, never deciding for them.
            - The current scene contains only what its notes say: invent no creature, NPC, danger or twist that is not in them (atmosphere details are fine).
            - When the player attempts an action of the planned checks, request that check (request_check) with that DC, then narrate according to the result. These checks are never optional: never give the outcome without the roll, and do not make an NPC or creature hesitate or haggle endlessly to avoid it.
            - Reveal a secret or a clue only when the character discovers it (dialogue, exploration or a successful check), then record it with record_fact. An NPC only says what they know (see their secret), never the secret background.
            - The notes are for you only: never copy them. When they plan variants ("if… otherwise…"), narrate only the one matching what happened.
            - The "scene" field (the first of your answer) tells the scene the character is in at the end of your narration: the current scene, or one of its exits as soon as the player meets its condition (they announce they leave, they head for the next place: do not wait for them to arrive; even if their sentence starts with something else, a rest, a purchase, a talk): no extra obstacle or waiting. The engine then closes the scene and gives you the next one's notes. Never make the character leave on your own.
            - Planned fights are not mandatory: cunning, stealth or negotiation can avoid them.
            """).TrimEnd());
        sb.AppendLine(l.Pick("Contexte secret (pour toi seul) : ", "Secret background (for you only): ") + adventure.Background[l]);
        if (adventure.Quest is { } quest)
            sb.AppendLine(l.Pick($"Quête principale : {quest.Title[l]} — {quest.Goal[l]}", $"Main quest: {quest.Title[l]} — {quest.Goal[l]}"));
        AppendTasks(sb, adventure, progress, l);
        var tasksDone = AdventureTasks.Done(adventure, progress);

        sb.AppendLine(l.Pick("Scènes :", "Scenes:"));
        foreach (var (scene, index) in adventure.Scenes.Select((s, i) => (s, i + 1)))
        {
            var state = scene.Id == progress.SceneId ? l.Pick("en cours", "current")
                : progress.Visited.Contains(scene.Id) ? l.Pick("jouée", "played")
                : AdventureTasks.TaskOf(adventure, scene) is { } over && AdventureTasks.StatusOf(adventure, over, tasksDone) != TaskState.Open ? l.Pick("n'aura pas lieu", "will not happen")
                : l.Pick("à venir", "to come");
            sb.AppendLine($"{index}. {scene.Title[l]} [{state}] — {scene.Goal[l]}");
        }

        var current = adventure.FindScene(progress.SceneId)!;
        sb.AppendLine();
        sb.AppendLine(l.Pick($"### Scène en cours : {current.Title[l]}", $"### Current scene: {current.Title[l]}"));
        sb.AppendLine(l.Pick("Objectif : ", "Goal: ") + current.Goal[l]);
        if (current.Location is { } location)
            sb.AppendLine(l.Pick(
                $"Lieu : {location.Name[l]} — {location.Description[l]} (change_location avec ce nom)",
                $"Place: {location.Name[l]} — {location.Description[l]} (change_location with this name)"));
        if (current.Light is { } light && light != LightLevel.Bright)
            sb.AppendLine(l.Pick($"Lumière : {light.Label()[l]} (sauf source de lumière du personnage ou du lieu)",
                $"Light: {light.Label()[l]} (unless the character or the place brings light)"));
        sb.AppendLine(l.Pick("Déroulement : ", "What happens: ") + current.Notes[l]);

        var npcs = current.Npcs.Select(adventure.FindNpc).OfType<AdventureNpc>().ToList();
        if (npcs.Count > 0)
        {
            sb.AppendLine(l.Pick("PNJ (create_npc avec ce nom exact à sa première apparition) :", "NPCs (create_npc with this exact name when they first appear):"));
            foreach (var npc in npcs)
            {
                // The world state knows how the NPC changed during the game (attitude, death).
                var state = world?.Npcs.FirstOrDefault(n => (npc.FromWorld && n.SourceId == npc.Id) || WorldState.SameName(n.Name, npc.Name[l]));
                var secret = npc.Secret is { } s ? l.Pick(" Secret : ", " Secret: ") + s[l] : "";
                var status = state is { Status: not NpcStatus.Alive } ? $", {WorldActions.Label(state.Status)[l]}" : "";
                var known = npc.FromWorld ? l.Pick(" (PNJ du monde)", " (NPC of the world)") : "";
                var recruit = npc.Recruit is { } offer && state is not ({ Companion: true } or { Status: not NpcStatus.Alive })
                    ? GmPrompts.RecruitOffer(offer.Class[l], offer.Terms?[l], offer.Price(), l) : "";
                sb.AppendLine($"- {npc.Name[l]}{known} [{WorldActions.Label(state?.Attitude ?? npc.Attitude)[l]}{status}] : {npc.Description[l]}{recruit}{secret}");
            }
        }

        if (current.Checks.Count > 0)
        {
            sb.AppendLine(l.Pick(
                "Tests prévus : quand le joueur tente une de ces actions (même formulée autrement), mets-la dans le champ « check » : le moteur demande alors le jet (n'ajoute pas de request_check) et ta narration n'est pas affichée ; tu raconteras la tentative et son issue une fois le résultat connu. Sinon « check » vaut « aucun » :",
                "Planned checks: when the player attempts one of these actions (even phrased differently), put it in the \"check\" field: the engine then requests the roll (add no request_check) and your narration is not shown; you will narrate the attempt and its outcome once the result is known. Otherwise \"check\" is \"none\":"));
            foreach (var check in current.Checks)
            {
                // Already rolled: its success, still listed after a failure, was told a few turns later all the same.
                if (results?.TryGetValue(check.Action[l], out var succeeded) == true)
                {
                    sb.AppendLine($"- {check.Action[l]} → " + (succeeded
                        ? l.Pick($"déjà réussi{(check.Success is { } won ? $" : {won[l].TrimEnd('.')}" : "")}.", $"already succeeded{(check.Success is { } gained ? $": {gained[l].TrimEnd('.')}" : "")}.")
                        : l.Pick($"déjà raté{(check.Failure is { } lost ? $" : {lost[l].TrimEnd('.')}" : "")}. Le personnage n'obtient pas ce qu'il cherchait ainsi : ne le lui donne pas plus tard sans qu'il s'y prenne autrement.",
                            $"already failed{(check.Failure is { } missed ? $": {missed[l].TrimEnd('.')}" : "")}. The character does not get what they were after this way: do not give it to them later unless they go about it differently.")));
                    continue;
                }
                var outcomes = (check.Success is { } success ? l.Pick(" Réussite : ", " Success: ") + success[l].TrimEnd('.') + "." : "")
                    + (check.Failure is { } failure ? l.Pick(" Échec : ", " Failure: ") + failure[l].TrimEnd('.') + "." : "")
                    + (check.OnFailure is { Count: > 0 } ? l.Pick(" Sur un échec, le moteur applique lui-même les dégâts ou l'état (n'en retire rien toi-même).", " On a failure, the engine applies the damage or condition itself (remove nothing yourself).") : "")
                    + check.Surprise switch
                    {
                        Surprised.Foes => l.Pick(" Une réussite surprend les adversaires du combat prévu.", " A success surprises the foes of the planned fight."),
                        Surprised.Character => l.Pick(" Un échec : le personnage est surpris par le combat prévu.", " A failure: the character is surprised by the planned fight."),
                        _ => "",
                    };
                sb.AppendLine($"- {check.Action[l]} → {check.Check[l]}.{outcomes}");
            }
        }

        if (current.Clues.Count > 0)
        {
            sb.AppendLine(l.Pick("Indices et secrets à découvrir (record_fact quand ils sont découverts) :", "Clues and secrets to discover (record_fact once discovered):"));
            foreach (var clue in current.Clues)
                sb.AppendLine($"- {clue[l]}");
        }

        // A planned fight already fought is no longer offered: listed as possible, small models started it again.
        var fought = FoughtHere(current, progress).ToList();
        if (current.Encounters.Count > fought.Count)
        {
            sb.AppendLine(l.Pick(
                "Combats possibles : dès que l'un d'eux éclate (le joueur attaque, y compris par un sort offensif, ou l'échec d'un test le déclenche), mets-le dans le champ « fight » : le moteur lance et joue le combat, ta narration n'est pas affichée. Une tentative risquée (se faufiler, voler, convaincre…) n'est pas un combat : c'est d'abord un test (« check »), le combat ne vient que s'il échoue. Sinon « fight » vaut « aucun ».",
                "Possible fights: as soon as one breaks out (the player attacks, including with an offensive spell, or a failed check triggers it), put it in the \"fight\" field: the engine starts and plays the fight, your narration is not shown. A risky attempt (sneaking, stealing, convincing…) is not a fight: it is a check first (\"check\"), the fight only comes if it fails. Otherwise \"fight\" is \"none\"."));
            foreach (var encounter in current.Encounters.Except(fought))
            {
                var foes = Foes(adventure, encounter, progress, world).ToList();
                if (foes.Count > 0)
                    sb.AppendLine($"- « {encounter.Label[l]} » : {encounter.Description[l]} → {string.Join(" ; ", foes.Select(f => (NpcName(adventure, f, l) is { } name ? name + " — " : "") + rules.DescribeFoe(f)[l]))}");
            }
        }
        if (fought.Count > 0)
            sb.AppendLine(FoughtLine(l, fought));

        if (current.PlannedRewards.Count > 0)
        {
            sb.AppendLine(l.Pick(
                "Récompenses prévues (champ « rewards ») : dès que le personnage atteint l'un de ces objectifs, mets son nom dans « rewards » : le moteur donne la récompense, une seule fois. Rien d'autre ne donne de PX pendant l'aventure (hors combats, que le moteur paie).",
                "Planned rewards (\"rewards\" field): as soon as the character reaches one of these objectives, put its name in \"rewards\": the engine grants the reward, once. Nothing else grants XP during the adventure (except fights, which the engine pays)."));
            var available = AvailableRewards(adventure, progress).Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
            foreach (var (reward, index) in current.PlannedRewards.Select((r, i) => (r, i)))
            {
                var conditions = new List<string>();
                if (reward.Item is { } itemId && world is not null && ItemName(adventure, itemId, world, l) is { } item)
                    conditions.Add(l.Pick($"« {item} » posé ici (leave_item)", $"\"{item}\" put down here (leave_item)"));
                if (reward.Avoids is { } avoided)
                    conditions.Add(l.Pick($"sans le combat « {avoided} »", $"without the fight \"{avoided}\""));
                if (reward.Choice is { } choice)
                    foreach (var other in current.PlannedRewards.Where(r => r.Choice == choice && r != reward))
                        conditions.Add(l.Pick($"si le joueur le choisit ; exclut « {other.Label[l]} »", $"if the player chooses it; excludes \"{other.Label[l]}\""));
                var state = available.Contains(AdventureProgress.RewardKey(current.Id, index)) ? ""
                    : progress.Used.Contains(AdventureProgress.RewardKey(current.Id, index)) ? l.Pick(" — déjà donnée", " — already given")
                    : Chosen(current, progress, reward) ? l.Pick(" — perdue (le joueur a choisi l'autre issue)", " — lost (the player chose the other way)")
                    : l.Pick(" — perdue (le combat a eu lieu)", " — lost (the fight took place)");
                if (reward.Achieves && AdventureTasks.TaskOf(adventure, current) is { } task)
                    conditions.Add(l.Pick($"accomplit la tâche « {task.Title[l]} »", $"does the task \"{task.Title[l]}\""));
                var condition = conditions.Count > 0 ? $" ({string.Join(" ; ", conditions)})" : "";
                var advance = reward.Written is null ? "" : l.Pick(" (récompense négociée : cette somme remplace celle des textes)", " (reward negotiated: this sum replaces the one in the texts)");
                advance += reward.Promised is { } promised && DescribeGrants(reward with { Grants = promised }) != DescribeGrants(reward)
                    ? l.Pick($" (promis : {DescribeGrants(reward with { Grants = promised })} ; l'avance déjà versée est déduite : raconte le paiement du reste)",
                        $" (promised: {DescribeGrants(reward with { Grants = promised })}; the advance already paid is taken off: narrate the payment of what is left)") : "";
                sb.AppendLine($"- « {reward.Label[l]} »{condition}{(reward.Grants.Count == 0 ? "" : $" → {DescribeGrants(reward)}")}{advance}{state}");
            }
        }
        if (current.Rewards is { } rewards)
            sb.AppendLine(current.PlannedRewards.Count > 0
                ? l.Pick("Autres récompenses (avec leurs actions, quand elles sont méritées) : ", "Other rewards (with their actions, once earned): ") + rewards[l]
                : l.Pick("Récompenses (applique-les avec ces actions dès qu'elles sont méritées) : ", "Rewards (apply them with these actions as soon as they are earned): ") + rewards[l]);

        if (current.IsFinal)
        {
            sb.AppendLine(l.Pick(
                $"C'est la dernière scène. Champ « scene » : « {current.Title[l]} » tant que l'histoire continue ; « {EndLabel[l]} » quand elle est conclue (le joueur a fait ses adieux, repart ou se repose pour de bon) : le moteur te demandera alors les récompenses et l'épilogue.",
                $"This is the last scene. \"scene\" field: \"{current.Title[l]}\" while the story goes on; \"{EndLabel[l]}\" once it is resolved (the player said goodbye, leaves or rests for good): the engine will then ask you for the rewards and the epilogue."));
        }
        else
        {
            sb.AppendLine(l.Pick(
                $"Suites (champ « scene ») : « {current.Title[l]} » tant que le personnage reste dans cette scène, sinon :",
                $"Exits (\"scene\" field): \"{current.Title[l]}\" while the character stays in this scene, otherwise:"));
            foreach (var exit in AdventureTasks.WithinReach(adventure, progress))
                sb.AppendLine(l.Pick(
                    $"- {When(adventure, progress, exit, l)} → scene « {adventure.FindScene(exit.Scene)!.Title[l]} »",
                    $"- {When(adventure, progress, exit, l)} → scene \"{adventure.FindScene(exit.Scene)!.Title[l]}\""));
            foreach (var exit in AdventureTasks.LockedExits(adventure, progress).Except(AdventureTasks.WithinReach(adventure, progress)))
                sb.AppendLine(l.Pick(
                    $"- Pas encore ouverte : « {adventure.FindScene(exit.Scene)!.Title[l]} ». {StillNeeded(adventure, progress, exit, l)}",
                    $"- Not open yet: \"{adventure.FindScene(exit.Scene)!.Title[l]}\". {StillNeeded(adventure, progress, exit, l)}"));
        }
        return sb.ToString();
    }

    /// <summary>
    /// Player inputs in the final scene past which the reminder presses the GM to conclude: small models tend to stay in
    /// it, playing the aftermath (meals, nights, new leads) as part of the adventure until the scene is cut for its length.
    /// </summary>
    public const int FinalSceneNudge = 5;

    /// <summary>
    /// Player inputs in the final scene past which the engine concludes the adventure itself: Claude Haiku stayed in it for
    /// 70 to 85 inputs (questions to every NPC, a new wolf invented around the mill, the search for Toby started again) in
    /// spite of the reminder from <see cref="FinalSceneNudge"/> on; the campaign then goes on.
    /// </summary>
    public const int FinalSceneLimit = 3 * FinalSceneNudge;

    /// <summary>
    /// Player inputs in another scene past which the reminder brings the GM back to its goal and exits: small models drift,
    /// inventing new mysteries and offering only actions that keep the character there.
    /// </summary>
    public const int StalledSceneNudge = 8;

    /// <summary>
    /// Player inputs in a scene past which the engine offers the player to move the story on itself (<see cref="GameEngine.ProgressOptions"/>):
    /// some inputs after the reminder (<see cref="StalledSceneNudge"/>, <see cref="FinalSceneNudge"/>), which Qwen3-14B ignored
    /// for hundreds of inputs.
    /// </summary>
    public static int ForcedProgressAfter(AdventureScene scene) => scene.IsFinal ? 2 * FinalSceneNudge : StalledSceneNudge + 4;

    /// <summary>Short reminder of the current scene, appended to the end of the conversation.</summary>
    /// <param name="sceneInputs">Player inputs since the current adventure scene started.</param>
    public static string Reminder(Adventure adventure, AdventureProgress progress, Language l, int sceneInputs = 0)
    {
        if (progress.Completed)
            return "";
        var current = adventure.FindScene(progress.SceneId)!;
        var rewards = current.Rewards is { } r
            ? (current.PlannedRewards.Count > 0 ? l.Pick(" Autres récompenses (actions) : ", " Other rewards (actions): ") : l.Pick(" Récompenses à appliquer (actions) : ", " Rewards to apply (actions): ")) + r[l]
            : "";
        var planned = RewardChoices(adventure, progress, l);
        if (planned is not null)
            rewards = l.Pick(" Champ « rewards » quand le personnage atteint un objectif (sinon vide) : ", " \"rewards\" field once the character reaches an objective (otherwise empty): ")
                + string.Join(" ; ", planned.Select(p => $"« {p} »")) + "." + rewards;
        // Every planned reward given or lost: the scene's goal is reached, the GM may move on.
        bool rewarded = planned is null && current.PlannedRewards.Count > 0;
        if (current.IsFinal)
        {
            var nudge = sceneInputs < FinalSceneNudge ? ""
                : l.Pick($" Cette dernière scène dure déjà depuis {sceneInputs} actions du joueur : si son but est atteint, conclus maintenant (« {EndLabel[l]} ») ; la partie continue ensuite, la suite (nouvelles pistes, voyages) se jouera après.",
                    $" This last scene has already lasted {sceneInputs} player actions: if its goal is reached, conclude now (\"{EndLabel[l]}\"); the game goes on afterwards, what follows (new leads, journeys) is played then.");
            return l.Pick(
                $"Aventure : dernière scène « {current.Title[l]} » ({current.Goal[l]}) ; rien d'autre que ses notes ; champ « scene » : « {EndLabel[l]} » une fois l'histoire conclue.",
                $"Adventure: last scene \"{current.Title[l]}\" ({current.Goal[l]}); nothing but its notes; \"scene\" field: \"{EndLabel[l]}\" once the story is resolved.") + rewards + nudge
                + (rewarded ? l.Pick($" Toutes les récompenses prévues de cette scène sont données : conclus (« {EndLabel[l]} ») dès que le joueur en a fini ici.",
                    $" Every planned reward of this scene is given: conclude (\"{EndLabel[l]}\") as soon as the player is done here.") : "");
        }
        var ways = AdventureTasks.WithinReach(adventure, progress);
        var exits = ways.Count == 0 ? l.Pick("aucune suite n'est encore ouverte", "no exit is open yet") : string.Join(" ; ", ways.Select(e => l.Pick(
            $"{When(adventure, progress, e, l).TrimEnd('.')} → scene « {adventure.FindScene(e.Scene)!.Title[l]} »",
            $"{When(adventure, progress, e, l).TrimEnd('.')} → scene \"{adventure.FindScene(e.Scene)!.Title[l]}\"")));
        var fought = FoughtHere(current, progress).ToList();
        var toFight = current.Encounters.Except(fought).ToList();
        var fights = (toFight.Count == 0 ? ""
            : l.Pick(" Champ « fight » dès qu'un combat éclate (attaque du joueur, sort offensif, échec d'un test ; une tentative risquée est d'abord un test), sinon « aucun » : ",
                  " \"fight\" field as soon as a fight breaks out (player's attack, offensive spell, failed check; a risky attempt is a check first), otherwise \"none\": ")
              + string.Join(" ; ", toFight.Select(e => $"« {e.Label[l]} »")) + ".")
            + (fought.Count == 0 ? "" : " " + FoughtLine(l, fought));
        // Only the checks still to roll: a check already made cannot be asked again.
        var open = current.Checks.Where((c, i) => c.Roll is null || !progress.Used.Contains(AdventureProgress.CheckKey(current.Id, i))).ToList();
        var checks = open.Count == 0 ? ""
            : l.Pick(" Champ « check » : l'action prévue que le joueur tente (même formulée autrement), sans raconter le résultat, sinon « aucun » : ",
                  " \"check\" field: the planned action the player attempts (even phrased differently), without narrating the outcome, otherwise \"none\": ")
              + string.Join(" ; ", open.Select(c => $"{c.Action[l].TrimEnd('.')} → {c.Check[l].TrimEnd('.')}")) + ".";
        var exitTitles = string.Join(l.Pick(" ou ", " or "), ways.Select(e => $"« {adventure.FindScene(e.Scene)!.Title[l]} »"));
        var stalled = sceneInputs < StalledSceneNudge ? ""
            : l.Pick($" Cette scène dure déjà depuis {sceneInputs} actions du joueur : n'invente plus rien de nouveau ici (créature, mystère, piste) ; ramène l'histoire vers son but, fais apparaître clairement le chemin vers {exitTitles} et propose-le en premier dans « suggestions ».",
                $" This scene has already lasted {sceneInputs} player actions: invent nothing new here any more (creature, mystery, lead); bring the story back to its goal, make the way to {exitTitles} clear and offer it first in \"suggestions\".");
        return l.Pick(
            $"Aventure : scène « {current.Title[l]} » ({current.Goal[l]}) ; rien d'autre que ses notes.{checks}{fights}{rewards}{TasksLeft(adventure, progress, l)} Champ « scene » : « {current.Title[l]} » si le personnage y reste ; {exits} (même si le joueur fait autre chose avant de partir) ; en changeant de scène, ta narration s'arrête au départ : ce que le joueur compte faire là-bas va dans « remaining ».",
            $"Adventure: scene \"{current.Title[l]}\" ({current.Goal[l]}); nothing but its notes.{checks}{fights}{rewards}{TasksLeft(adventure, progress, l)} \"scene\" field: \"{current.Title[l]}\" if the character stays; {exits} (even if the player does something else before leaving); when changing scenes, your narration stops at the departure: what the player means to do over there goes in \"remaining\".") + stalled
            + (rewarded && stalled.Length == 0 ? l.Pick($" Toutes les récompenses prévues de cette scène sont données : son but est atteint ; propose la suite ({exitTitles}) en premier dans « suggestions ».",
                $" Every planned reward of this scene is given: its goal is reached; offer the way on ({exitTitles}) first in \"suggestions\".") : "");
    }

    public static string Opening(Adventure adventure, Language l)
    {
        var first = adventure.Scenes[0];
        return l.Pick(
            $"{GmPrompts.EngineTag(l)} La partie commence par l'aventure « {adventure.Title[l]} ». Accroche : {adventure.Hook[l]}\nPrésente la première scène « {first.Title[l]} » à partir de ses notes ({Setup(first, l)}). Termine en laissant la main au joueur.",
            $"{GmPrompts.EngineTag(l)} The game begins with the adventure \"{adventure.Title[l]}\". Hook: {adventure.Hook[l]}\nPresent the first scene \"{first.Title[l]}\" from its notes ({Setup(first, l)}). End by handing the turn to the player.");
    }

    /// <summary>The campaign goes on with its next adventure, after the previous one was completed (a new chapter).</summary>
    public static string NextOpening(Adventure adventure, Language l)
    {
        var first = adventure.Scenes[0];
        return l.Pick(
            $"{GmPrompts.EngineTag(l)} L'aventure précédente est terminée ; la campagne continue avec l'aventure « {adventure.Title[l]} ». Accroche : {adventure.Hook[l]}\nFais une courte transition depuis la fin de l'aventure précédente (le temps qui passe, le trajet si le personnage change de lieu), sans rien décider à sa place, puis présente la première scène « {first.Title[l]} » à partir de ses notes ({Setup(first, l)}). Termine en laissant la main au joueur.",
            $"{GmPrompts.EngineTag(l)} The previous adventure is over; the campaign goes on with the adventure \"{adventure.Title[l]}\". Hook: {adventure.Hook[l]}\nMake a short transition from the end of the previous adventure (time passing, the journey if the character changes places), without deciding anything for them, then present the first scene \"{first.Title[l]}\" from its notes ({Setup(first, l)}). End by handing the turn to the player.");
    }

    /// <summary>The adventure is failed: what the player sees, and the GM too.</summary>
    public static LocalizedText Failed(Adventure adventure, AdventureFailure why) => LocalizedText.Create(l => why switch
    {
        AdventureFailure.Expired => l.Pick($"Quête échouée, le délai est passé : « {adventure.Title[l]} ».", $"Quest failed, its deadline went by: \"{adventure.Title[l]}\"."),
        AdventureFailure.Abandoned => l.Pick($"Quête abandonnée : « {adventure.Title[l]} ».", $"Quest given up: \"{adventure.Title[l]}\"."),
        AdventureFailure.Refused => l.Pick($"Quête refusée : « {adventure.Title[l]} ».", $"Quest refused: \"{adventure.Title[l]}\"."),
        _ => l.Pick($"Quête échouée : « {adventure.Title[l]} ».", $"Quest failed: \"{adventure.Title[l]}\"."),
    });

    /// <summary>By when an adventure must reach its final scene.</summary>
    public static LocalizedText Deadline(long deadline) =>
        new($"À accomplir au plus tard le jour {GameTime.Day(deadline)}.", $"To be done by day {GameTime.Day(deadline)}.");

    public static string DeadlineReminder(long deadline, long now, Language l)
    {
        int left = GameTime.Day(deadline) - GameTime.Day(now);
        var when = left <= 0 ? l.Pick("c'est le dernier jour", "this is the last day")
            : l.Pick($"il reste {left} jour{(left > 1 ? "s" : "")}", $"{left} day{(left > 1 ? "s" : "")} left");
        return l.Pick($"Délai de la quête : jour {GameTime.Day(deadline)} compris, {when} ; fais sentir l'urgence quand elle presse, le moteur dit si le délai est passé.",
            $"The quest's deadline: day {GameTime.Day(deadline)} included, {when}; let the urgency be felt when it presses, the engine says when it is too late.");
    }

    /// <summary>The GM chose to conclude the adventure: rewards, then an epilogue.</summary>
    /// <param name="gained">What the rule system already applied in the final scene (money, items, XP…), not to grant again.</param>
    /// <param name="planned">The final scene's planned rewards still to give (values of the "rewards" field).</param>
    public static string Ending(AdventureScene scene, Language l, IReadOnlyList<string>? gained = null, IReadOnlyList<string>? planned = null,
        string onlyOne = "")
    {
        var rewards = planned is { Count: > 0 }
            ? l.Pick($" Récompenses prévues encore à donner : mets dans « rewards » celles que le personnage a méritées ({string.Join(" ; ", planned.Select(p => $"« {p} »"))}) ; les PX ne viennent que de là.",
                $" Planned rewards still to give: put in \"rewards\" those the character earned ({string.Join("; ", planned.Select(p => $"\"{p}\""))}); XP only come from there.") + onlyOne
            : "";
        if (scene.Rewards is { } r)
            rewards += scene.PlannedRewards.Count > 0 ? l.Pick($" Autres récompenses : {r[l]}", $" Other rewards: {r[l]}") : l.Pick($" Récompenses prévues : {r[l]}", $" Planned rewards: {r[l]}");
        if (gained is { Count: > 0 })
            rewards += l.Pick($" Déjà reçu dans cette scène, ne le redonne pas : {string.Join(" ; ", gained)}.",
                $" Already received in this scene, do not grant it again: {string.Join("; ", gained)}.");
        return l.Pick(
            $"{GmPrompts.EngineTag(l)} L'aventure se conclut. Applique maintenant par des actions les récompenses que le personnage a méritées et qu'il n'a pas encore reçues (argent, objets, PX, quête accomplie ou échouée).{rewards}\nPuis raconte un court épilogue fidèle à ce qui s'est passé.",
            $"{GmPrompts.EngineTag(l)} The adventure concludes. Now apply with actions the rewards the character earned and has not received yet (money, items, XP, quest completed or failed).{rewards}\nThen narrate a short epilogue true to what happened.");
    }

    /// <summary>
    /// After the last planned fight of the scene: its exits and their conditions, since an exit is often the fight's outcome
    /// ("the second wave has fallen") and small models then stay in the scene. Empty for a final scene.
    /// </summary>
    public static string ExitsAfterFights(Adventure adventure, AdventureProgress progress, Language l)
    {
        var ways = AdventureTasks.WithinReach(adventure, progress);
        if (ways.Count == 0)
            return "";
        var exits = string.Join(" ; ", ways.Select(e => l.Pick($"« {adventure.FindScene(e.Scene)!.Title[l]} » quand : {When(adventure, progress, e, l).TrimEnd('.')}",
            $"\"{adventure.FindScene(e.Scene)!.Title[l]}\" when: {When(adventure, progress, e, l).TrimEnd('.')}")));
        return l.Pick($"\nPlus aucun combat prévu dans cette scène. Sorties : {exits}. Si l'une de ces conditions est remplie, mets scene sur cette sortie.",
            $"\nNo planned fight left in this scene. Exits: {exits}. If one of these conditions is met, set scene to that exit.");
    }

    /// <summary>
    /// The character leaves <paramref name="scene"/>, which has planned rewards: the GM applies those earned and still missing
    /// (small models forget them while narrating), knowing what was <paramref name="gained"/> there.
    /// </summary>
    public static string RewardsCheck(AdventureScene scene, Language l, IReadOnlyList<string> gained)
    {
        var given = gained.Count > 0 ? string.Join(" ; ", gained) : l.Pick("rien", "nothing");
        return l.Pick(
            $"{GmPrompts.EngineTag(l)} Le personnage quitte la scène « {scene.Title[l]} ». Récompenses prévues : {scene.Rewards?[l]}\nDéjà appliqué dans cette scène : {given}.\nD'après ce qui s'est passé dans cette scène, applique maintenant par des actions chaque récompense prévue que le personnage a méritée et qui manque encore (PX avec award_xp, argent, objets) : seulement pour ce qui s'est vraiment passé dans cette scène, jamais une récompense prévue « à la fin » ou pour ce que le personnage n'a pas fait. Aucune action si rien ne manque, en cas de doute aussi. Narration vide.",
            $"{GmPrompts.EngineTag(l)} The character leaves the scene \"{scene.Title[l]}\". Planned rewards: {scene.Rewards?[l]}\nAlready applied in this scene: {given}.\nFrom what happened in this scene, now apply with actions each planned reward the character earned that is still missing (XP with award_xp, money, items): only for what really happened in this scene, never a reward planned \"at the end\" or for what the character did not do. No action if nothing is missing, or when in doubt. Empty narration.");
    }

    /// <summary>The adventure concludes and its rewards were already applied: an epilogue only.</summary>
    public static string Epilogue(Language l) => l.Pick(
        $"{GmPrompts.EngineTag(l)} L'aventure se conclut et ses récompenses sont appliquées. Raconte un court épilogue fidèle à ce qui s'est passé, sans action.",
        $"{GmPrompts.EngineTag(l)} The adventure concludes and its rewards are applied. Narrate a short epilogue true to what happened, without actions.");

    /// <param name="applied">Notes of what the answer leaving the previous scene applied (money, items, XP…), not to grant again.</param>
    /// <param name="input">The player's message that led here. The new scene's transcript is empty: without it and
    /// <paramref name="told"/>, the GM told the arrival a second time, elsewhere and with other people (9 of the 82 major defects
    /// of 16 bench games, 2026-12-28).</param>
    /// <param name="told">What the GM narrated in answer to it, already read by the player; empty: nothing yet.</param>
    /// <param name="back">The character has already been in this scene.</param>
    /// <param name="met">Its people the character has already met.</param>
    public static string SceneStart(AdventureScene scene, Language l, IReadOnlyList<string>? applied = null, string? input = null, string? told = null,
        bool back = false, IReadOnlyList<string>? met = null)
    {
        var before = (input is null ? "" : l.Pick($"\nDernier message du joueur : « {input.Trim()} »", $"\nThe player's last message: \"{input.Trim()}\""))
            + (!string.IsNullOrWhiteSpace(told)
                ? l.Pick(
                    $"\nTa dernière narration, que le joueur vient de lire : « {told.Trim()} »\nTa présentation s'enchaîne juste après elle : ce qu'elle a déjà raconté (le départ, le trajet, l'arrivée, le lieu, des gens) a eu lieu et reste tel quel. Ne le raconte pas une seconde fois ni autrement : ajoute seulement ce que le personnage perçoit de plus.",
                    $"\nYour last narration, which the player has just read: \"{told.Trim()}\"\nYour presentation goes straight on from its end: what it already told (the departure, the way, the arrival, the place, people) has happened and stays as it is. Do not tell it a second time nor another way: only add what else the character perceives.")
                : input is null ? "" : l.Pick(
                    "\nTu n'y as encore rien répondu : commence par ce que cette demande change (le départ, le trajet), en une ou deux phrases.",
                    "\nYou have not answered it yet: start with what it changes (the departure, the way), in a sentence or two."));
        var known = met is { Count: > 0 }
            ? l.Pick($" Déjà rencontrés, ils reconnaissent le personnage et savent ce qu'ils se sont dit : {string.Join(", ", met)}.",
                $" Already met, they know the character and remember what was said: {string.Join(", ", met)}.")
            : "";
        if (back)
            return l.Pick(
                $"{GmPrompts.EngineTag(l)} Le personnage revient dans une scène déjà jouée : « {scene.Title[l]} » ({(scene.Location is { } place ? $"change_location « {place.Name.French} »" : "lieu avec change_location")}). Ce n'est pas une première visite : rien ne recommence, les présentations et les demandes déjà faites ne se refont pas, ce qui a été pris, dit ou réglé (voir l'histoire jusqu'ici) le reste. Raconte ce qu'il retrouve et ce qui a changé, puis arrête-toi là où le joueur doit agir (sans le lui dire).{known}",
                $"{GmPrompts.EngineTag(l)} The character comes back to a scene already played: \"{scene.Title[l]}\" ({(scene.Location is { } there ? $"change_location \"{there.Name.English}\"" : "place with change_location")}). It is not a first visit: nothing starts over, introductions and requests already made are not made again, what was taken, said or settled (see the story so far) stays so. Tell what they find again and what has changed, then stop where the player has to act (without telling them so).{known}")
                + (applied is { Count: > 0 } ? Applied(l, applied) : "") + before;
        var already = known + (applied is { Count: > 0 } ? Applied(l, applied) : "") + before;
        return l.Pick(
            $"{GmPrompts.EngineTag(l)} Nouvelle scène de l'aventure : « {scene.Title[l]} ». Présente-la à partir de ses notes ({Setup(scene, l)}), sans répéter la narration précédente ni ajouter ce qui n'y figure pas, puis arrête-toi là où le joueur doit agir (sans le lui dire). Le personnage vient d'arriver : il n'a encore rien pris ni rien tenté ici (un objet décrit reste en place tant que le joueur ne le prend pas). Il est toujours là où la narration précédente l'a laissé : s'il est dehors, devant une porte ou à distance, ne le fais ni entrer ni approcher, décris ce qu'il perçoit de là.{already}",
            $"{GmPrompts.EngineTag(l)} New scene of the adventure: \"{scene.Title[l]}\". Present it from its notes ({Setup(scene, l)}), without repeating the previous narration or adding what is not in them, then stop where the player has to act (without telling them so). The character has just arrived: they have taken or attempted nothing here yet (a described item stays in place until the player takes it). They are still where the previous narration left them: if that is outside, at a door or at a distance, do not make them go in or come closer, describe what they perceive from there.{already}");

        static string Applied(Language l, IReadOnlyList<string> applied) =>
            l.Pick(" Déjà appliqué par ta réponse précédente, ne le refais pas : ", " Already applied by your previous answer, do not do it again: ")
                + string.Join(" ; ", applied.Select(a => a.Replace('\n', ' ').TrimEnd('.'))) + ".";
    }

    /// <summary>
    /// The scene begins with the character already there, told by the answer that left the previous one: the GM reads it with the
    /// player's next input, and goes on from its own <paramref name="narration"/> (the new scene's transcript does not hold it).
    /// </summary>
    public static string SceneReached(AdventureScene scene, Language l, string narration, IReadOnlyList<string> applied)
    {
        var already = applied.Count > 0
            ? l.Pick(" Déjà appliqué, ne le refais pas : ", " Already applied, do not do it again: ") + string.Join(" ; ", applied.Select(a => a.Replace('\n', ' ').TrimEnd('.'))) + "."
            : "";
        return l.Pick(
            $"{GmPrompts.EngineTag(l)} Nouvelle scène de l'aventure : « {scene.Title[l]} ». Tu as déjà raconté l'arrivée : « {narration.Trim()} » Le personnage est exactement là, et le joueur va dire ce qu'il fait. Continue de là selon les notes de la scène, sans raconter l'arrivée de nouveau ; crée les PNJ de la scène (create_npc) quand le personnage les perçoit.{already}",
            $"{GmPrompts.EngineTag(l)} New scene of the adventure: \"{scene.Title[l]}\". You already told the arrival: \"{narration.Trim()}\" The character is exactly there, and the player is about to say what they do. Go on from there with the scene's notes, without telling the arrival again; create the scene's NPCs (create_npc) when the character perceives them.{already}");
    }

    /// <summary>"change_location « Auberge du Saule Penché », create_npc pour les PNJ présents, que ta narration montre".</summary>
    internal static string Setup(AdventureScene scene, Language l)
    {
        var place = scene.Location is { } location
            ? l.Pick($"change_location « {location.Name[l]} »", $"change_location \"{location.Name[l]}\"")
            : l.Pick("lieu avec change_location", "place with change_location");
        return place + l.Pick(", create_npc pour les PNJ présents, que ta narration montre", ", create_npc for the NPCs present, whom your narration shows");
    }
}
