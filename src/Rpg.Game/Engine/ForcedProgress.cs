using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// Forced progress: when the GM keeps the story in a scene for too long, the player may ask the engine to move it on.
/// </summary>
internal sealed class ForcedProgress(GameEngine engine) : EnginePart(engine)
{
    /// <summary>Player inputs since the current adventure scene started (forced progress is offered past <see cref="AdventureActions.ForcedProgressAfter"/>).</summary>
    public int SceneInputs => Director.AdventureSceneInputs();

    private const string FightOption = "fight:";
    private const string ExitOption = "exit:";
    private const string TaskOption = "task";
    private const string EndOption = "end";
    private const string AbandonOption = "abandon";

    /// <summary>
    /// In an open world, a quest may be given up at any time: the character goes back to town and it is failed. Not a floor of the dungeon,
    /// which would be delved again from its first scene, rewards included.
    /// </summary>
    private IReadOnlyList<ProgressOption> GiveUp => Director.MayGiveUp
        ? [new(AbandonOption, new("Renoncer à la quête", "Give the quest up"),
            LocalizedText.Create(l => l.Pick($"Le personnage rentre à {Town.TownName} : la quête est échouée, avec ses conséquences, et ne sera plus proposée.",
                $"The character goes back to {Town.TownName}: the quest is failed, with its consequences, and will not be offered again.")
                + (Goals.Decides(Session.Adventure!.AdventureId) ? l.Pick(" Un but de la campagne sera perdu.", " A goal of the campaign will be lost.") : "")), GivesUp: true)]
        : [];

    /// <summary>
    /// What the engine offers the player once the current adventure scene has lasted <see cref="AdventureActions.ForcedProgressAfter"/>
    /// inputs: its planned fights not fought yet, its task (so that a GM who never names its reward cannot hold the quest up), its exits (whatever their
    /// condition, but not those the tasks close), or the conclusion in the final scene.
    /// Empty otherwise, and while the player may not act freely (rolls, encounter, game over).
    /// </summary>
    public IReadOnlyList<ProgressOption> ProgressOptions
    {
        get
        {
            // In the town of an open world: the quests of the board and the dungeon, whenever the player wants.
            if (Town.InTown)
                return AwaitsPlayer && Session.IsStarted && !IsOver ? Town.TownOptions() : [];
            // Free play: the goal the player is to confirm, the quests written for where the character is.
            if (PersonalGoals.Answers().Concat(Quests.TakeOptions()).ToList() is { Count: > 0 } quests)
                return AwaitsPlayer && Session.IsStarted && !IsOver ? quests : [];
            if (!AwaitsPlayer || !Session.IsStarted || Adventure is null || Session.Adventure is not { Completed: false } progress)
                return [];
            var scene = Adventure.FindScene(progress.SceneId)!;
            if (Director.AdventureSceneInputs() < AdventureActions.ForcedProgressAfter(scene))
                return GiveUp;
            var options = new List<ProgressOption>();
            var fights = AdventureActions.FightChoices(Adventure, progress, Rules, Language, Session.World)?.Skip(1) ?? [];
            foreach (var fight in fights)
            {
                int index = scene.Encounters.ToList().FindIndex(e => WorldState.SameName(e.Label[Language], fight));
                if (index < 0)
                    continue;
                var label = scene.Encounters[index].Label;
                options.Add(new ProgressOption(FightOption + index,
                    LocalizedText.Create(l => l.Pick($"Combat : {label[Language]}", $"Fight: {label[Language]}")),
                    new("Le combat prévu éclate maintenant.", "The planned fight breaks out now.")));
            }
            bool rewardsLeft = AdventureActions.AvailableRewards(Adventure, progress).Any() && AdventureTasks.OpenTask(Adventure, progress, scene) is null;
            if (scene.IsFinal)
                options.Add(new ProgressOption(EndOption, new("Conclure l'aventure", "Conclude the adventure"),
                    new("Le moteur conclut l'aventure : le MJ donne les récompenses méritées et raconte l'épilogue.",
                        "The engine concludes the adventure: the GM gives the rewards earned and narrates the epilogue.")));
            if (AdventureTasks.OpenTask(Adventure, progress, scene) is { } task && Achieving(progress) is not null)
                options.Add(new ProgressOption(TaskOption, LocalizedText.Create(l => l.Pick($"Tâche accomplie : {task.Title[Language]}", $"Task done: {task.Title[Language]}")),
                    new("Le moteur compte la tâche de cette scène comme faite.", "The engine counts this scene's task as done.")));
            foreach (var exit in AdventureTasks.OpenExits(Adventure, progress))
            {
                var next = Adventure.FindScene(exit.Scene)!;
                options.Add(new ProgressOption(ExitOption + next.Id,
                    LocalizedText.Create(l => l.Pick($"Passer à : {next.Title[Language]}", $"Move on to: {next.Title[Language]}")),
                    LocalizedText.Create(l => l.Pick($"Prévu quand : {exit.When[Language]}", $"Planned when: {exit.When[Language]}")
                        + (rewardsLeft ? l.Pick(" Les récompenses prévues encore à gagner ici sont perdues.", " The planned rewards still to earn here are lost.") : ""))));
            }
            return [.. options, .. GiveUp];
        }
    }

    /// <summary>The reward that does the current scene's task, one that needs nothing more if there is one.</summary>
    private AdventureReward? Achieving(AdventureProgress progress) => AdventureActions.AvailableRewards(Adventure!, progress).Select(r => r.Reward)
        .Where(r => r.Achieves && r.Item is null).OrderBy(r => r.Avoids is null ? 0 : 1).FirstOrDefault();

    /// <summary>The player gives up the quest being followed.</summary>
    private async Task<TurnOutcome> GiveUpAsync(ProgressOption option, CancellationToken cancellationToken)
    {
        Engine.OpenTurn();
        Log(new ProgressForced(option.Id, option.Label));
        var outputs = new TurnOutputs(Observer);
        Director.FailAdventure(outputs, AdventureFailure.Abandoned);
        await Director.ContinueCampaignAsync(outputs, cancellationToken);
        return Engine.Finish(outputs);
    }

    /// <summary>
    /// The player asks the engine to move the story on with one of the <see cref="ProgressOptions"/>: the engine applies it as
    /// if the GM had chosen it (a planned fight starts, the character moves to the next scene and the GM presents it, or the
    /// adventure concludes). Counts as a turn of the player, not as an input of the scene.
    /// </summary>
    /// <exception cref="LocalizedException">The option is not offered (any more).</exception>
    public async Task<TurnOutcome> ForceProgressAsync(string optionId, CancellationToken cancellationToken = default)
    {
        Fate.ThrowIfOver();
        if (Town.InTown)
            return await Town.TakeTownOptionAsync(ProgressOptions.FirstOrDefault(o => o.Id == optionId)?.Id
                ?? throw new LocalizedException("Ce choix n'est plus proposé.", "This choice is not offered any more."), cancellationToken);
        var option = ProgressOptions.FirstOrDefault(o => o.Id == optionId)
            ?? throw new LocalizedException("Cette façon d'avancer n'est plus proposée.", "This way to move on is not offered any more.");
        if (PersonalGoalDirector.Owns(option))
            return await PersonalGoals.TakeOptionAsync(option, cancellationToken);
        if (QuestDirector.Owns(option))
            return await Quests.TakeOptionAsync(option, cancellationToken);
        if (option.GivesUp)
            return await GiveUpAsync(option, cancellationToken);
        var scene = Adventure!.FindScene(Session.Adventure!.SceneId)!;
        var none = AdventureActions.NoCheck[Language];
        GmResponse forced;
        string what;
        if (optionId.StartsWith(FightOption, StringComparison.Ordinal))
        {
            var label = scene.Encounters[int.Parse(optionId[FightOption.Length..])].Label[Language];
            forced = new GmResponse("", [], Scene: scene.Title[Language], Check: none, Fight: label);
            what = Language.Pick($"le combat « {label} » éclate maintenant.", $"the fight \"{label}\" breaks out now.");
        }
        else if (optionId == TaskOption)
        {
            var reward = Achieving(Session.Adventure!)!.Label[Language];
            forced = new GmResponse("", [], Scene: scene.Title[Language], Check: none, Fight: none, Rewards: [reward]);
            what = Language.Pick($"la tâche de cette scène est accomplie (« {reward} ») ; raconte brièvement comment.", $"this scene's task is done (\"{reward}\"); tell briefly how.");
        }
        else if (optionId == EndOption)
        {
            forced = new GmResponse("", [], Scene: AdventureActions.EndLabel[Language], Check: none, Fight: none);
            what = Language.Pick("l'aventure se conclut maintenant.", "the adventure concludes now.");
        }
        else
        {
            var next = Adventure.FindScene(optionId[ExitOption.Length..])!;
            forced = new GmResponse("", [], Scene: next.Title[Language], Check: none, Fight: none);
            what = Language.Pick($"le personnage quitte cette scène pour « {next.Title[Language]} ».",
                $"the character leaves this scene for \"{next.Title[Language]}\".");
        }

        Engine.OpenTurn();
        var note = LocalizedText.Create(l => l.Pick($"Le moteur fait avancer l'histoire — {option.Label[l]}", $"The engine moves the story on — {option.Label[l]}"));
        Log(new ProgressForced(optionId, note));
        TellGm(Language.Pick(
            $"{GmPrompts.EngineTag(Language)} La scène tournait en rond : à la demande du joueur, le moteur fait avancer l'histoire ; {what}",
            $"{GmPrompts.EngineTag(Language)} The scene was going round in circles: at the player's request, the engine moves the story on; {what}"));
        var outputs = new TurnOutputs(Observer);
        outputs.Note(note);
        await Applier.GmStepAsync(outputs, new GmCall(), cancellationToken, forced);
        if (await Fate.DiedByActionAsync(outputs, cancellationToken))
            return Engine.Finish(outputs);
        await Director.ContinueCampaignAsync(outputs, cancellationToken);
        return Engine.Finish(outputs);
    }
}
