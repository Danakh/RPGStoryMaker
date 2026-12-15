using Rpg.Game.GameMaster;
using Rpg.Game.Story;
using Rpg.Localization;

namespace Rpg.Game;

/// <summary>
/// A way the engine offers to move a stalled adventure scene on (<see cref="GameEngine.ProgressOptions"/>): start one of its
/// planned fights, take one of its exits, or conclude the adventure in its final scene.
/// </summary>
/// <param name="Id">What to send back to <see cref="GameEngine.ForceProgressAsync"/>.</param>
/// <param name="Hint">What it means for the story (an exit's condition, rewards left behind), shown on demand.</param>
public sealed record ProgressOption(string Id, LocalizedText Label, LocalizedText? Hint = null);

// Forced progress: when the GM keeps the story in a scene for too long, the player may ask the engine to move it on.
public sealed partial class GameEngine
{
    /// <summary>Player inputs since the current adventure scene started (forced progress is offered past <see cref="AdventureActions.ForcedProgressAfter"/>).</summary>
    public int SceneInputs => AdventureSceneInputs();

    private const string FightOption = "fight:";
    private const string ExitOption = "exit:";
    private const string EndOption = "end";

    /// <summary>
    /// What the engine offers the player once the current adventure scene has lasted <see cref="AdventureActions.ForcedProgressAfter"/>
    /// inputs: its planned fights not fought yet, its exits (whatever their condition), or the conclusion in the final scene.
    /// Empty otherwise, and while the player may not act freely (rolls, encounter, game over).
    /// </summary>
    public IReadOnlyList<ProgressOption> ProgressOptions
    {
        get
        {
            // In the town of an open world: the quests of the board and the dungeon, whenever the player wants.
            if (InTown)
                return AwaitsPlayer && Session.IsStarted && !IsOver ? TownOptions() : [];
            if (!AwaitsPlayer || !Session.IsStarted || Adventure is null || Session.Adventure is not { Completed: false } progress)
                return [];
            var scene = Adventure.FindScene(progress.SceneId)!;
            if (AdventureSceneInputs() < AdventureActions.ForcedProgressAfter(scene))
                return [];
            var options = new List<ProgressOption>();
            var fights = AdventureActions.FightChoices(Adventure, progress, _rules, Language, Session.World)?.Skip(1) ?? [];
            foreach (var fight in fights)
            {
                int index = scene.Encounters.ToList().FindIndex(e => World.WorldState.SameName(e.Label[Language], fight));
                if (index < 0)
                    continue;
                var label = scene.Encounters[index].Label;
                options.Add(new ProgressOption(FightOption + index,
                    LocalizedText.Create(l => l.Pick($"Combat : {label[Language]}", $"Fight: {label[Language]}")),
                    new("Le combat prévu éclate maintenant.", "The planned fight breaks out now.")));
            }
            bool rewardsLeft = AdventureActions.AvailableRewards(Adventure, progress).Any();
            if (scene.IsFinal)
                options.Add(new ProgressOption(EndOption, new("Conclure l'aventure", "Conclude the adventure"),
                    new("Le moteur conclut l'aventure : le MJ donne les récompenses méritées et raconte l'épilogue.",
                        "The engine concludes the adventure: the GM gives the rewards earned and narrates the epilogue.")));
            foreach (var exit in scene.Exits)
            {
                var next = Adventure.FindScene(exit.Scene)!;
                options.Add(new ProgressOption(ExitOption + next.Id,
                    LocalizedText.Create(l => l.Pick($"Passer à : {next.Title[Language]}", $"Move on to: {next.Title[Language]}")),
                    LocalizedText.Create(l => l.Pick($"Prévu quand : {exit.When[Language]}", $"Planned when: {exit.When[Language]}")
                        + (rewardsLeft ? l.Pick(" Les récompenses prévues encore à gagner ici sont perdues.", " The planned rewards still to earn here are lost.") : ""))));
            }
            return options;
        }
    }

    /// <summary>
    /// The player asks the engine to move the story on with one of the <see cref="ProgressOptions"/>: the engine applies it as
    /// if the GM had chosen it (a planned fight starts, the character moves to the next scene and the GM presents it, or the
    /// adventure concludes). Counts as a turn of the player, not as an input of the scene.
    /// </summary>
    /// <exception cref="LocalizedException">The option is not offered (any more).</exception>
    public async Task<TurnOutcome> ForceProgressAsync(string optionId, CancellationToken cancellationToken = default)
    {
        ThrowIfOver();
        if (InTown)
            return await TakeTownOptionAsync(ProgressOptions.FirstOrDefault(o => o.Id == optionId)?.Id
                ?? throw new LocalizedException("Ce choix n'est plus proposé.", "This choice is not offered any more."), cancellationToken);
        var option = ProgressOptions.FirstOrDefault(o => o.Id == optionId)
            ?? throw new LocalizedException("Cette façon d'avancer n'est plus proposée.", "This way to move on is not offered any more.");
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

        Session.Turn++;
        Session.Remaining.Clear();
        _previousSuggestions = [.. Session.Suggestions];
        Session.Suggestions.Clear();
        var note = LocalizedText.Create(l => l.Pick($"Le moteur fait avancer l'histoire — {option.Label[l]}", $"The engine moves the story on — {option.Label[l]}"));
        Log(new ProgressForced(optionId, note));
        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, Language.Pick(
            $"{GmPrompts.EngineTag(Language)} La scène tournait en rond : à la demande du joueur, le moteur fait avancer l'histoire ; {what}",
            $"{GmPrompts.EngineTag(Language)} The scene was going round in circles: at the player's request, the engine moves the story on; {what}")));
        var outputs = new TurnOutputs(Observer);
        outputs.Add(new GameOutput(GameOutputKind.Note, note));
        await GmStepAsync(outputs, 0, cancellationToken, forced);
        if (await DiedByActionAsync(outputs, cancellationToken))
            return Finish(outputs);
        await ContinueCampaignAsync(outputs, cancellationToken);
        return Finish(outputs);
    }
}
