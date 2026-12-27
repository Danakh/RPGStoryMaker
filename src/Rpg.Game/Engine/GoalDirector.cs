using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Settings;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// The goals of an open-world campaign (<see cref="CampaignGoal"/>): reached or lost as the state of the world says, their finale offered in
/// town, and the epilogue that ends the campaign with the final one. The game goes on afterwards.
/// </summary>
internal sealed class GoalDirector(GameEngine engine) : EnginePart(engine)
{
    private IReadOnlyList<CampaignGoal> Written => Session.Setting?.Campaign is { OpenWorld: not null } campaign ? campaign.Goals : [];

    private GoalState State => Session.Goals;

    private CampaignGoal? Final => Written.FirstOrDefault(g => g.Final);

    private bool Open(CampaignGoal goal) => !State.Reached.Contains(goal.Id) && !State.Lost.Contains(goal.Id);

    /// <summary>The campaign has an end of its own.</summary>
    public bool HasFinal => Final is not null;

    /// <summary>The final goal is reached or lost.</summary>
    private bool FinalOver => Final is { } final && !Open(final);

    /// <summary>The campaign's end is still to be told.</summary>
    public bool EpilogueDue => FinalOver && !State.Told;

    /// <summary>The campaign ended and its epilogue was told: the game goes on freely.</summary>
    public bool Over => FinalOver && State.Told;

    private static string SetbackKey(CampaignGoal goal, int index) => $"{goal.Id}/{index}";

    private IEnumerable<GoalSetback> Suffered(CampaignGoal goal) => goal.Setbacks.Where((_, i) => State.Setbacks.Contains(SetbackKey(goal, i)));

    /// <summary>The adventure that reaches the goal as things stand: the last setback's, else its own.</summary>
    private string? QuestOf(CampaignGoal goal) => Suffered(goal).LastOrDefault(s => s.Quest is not null)?.Quest ?? goal.Quest;

    private bool Ready(CampaignGoal goal) => Forces.Hold(goal.When) && Suffered(goal).All(s => Forces.Hold(s.Require));

    /// <summary>The adventures of the goals the hero may take now.</summary>
    public IReadOnlyList<Adventure> Offers => [.. Written.Where(g => Open(g) && Ready(g)).Select(QuestOf).OfType<string>()
        .Where(q => !Session.CompletedAdventures.Contains(q) && !Session.FailedAdventures.Contains(q)).Select(Session.Setting!.FindAdventure).OfType<Adventure>()];

    /// <summary>Failing the adventure <paramref name="id"/> loses a goal.</summary>
    public bool Decides(string id) => Written.Any(g => Open(g) && QuestOf(g) == id);

    /// <summary>
    /// What the state of the world makes of the goals now: set back, lost, reached (which may reach others). A goal whose quest is under way waits for its end.
    /// </summary>
    public void Check(TurnOutputs outputs)
    {
        while (Written.Where(Open).Any(goal => Advance(goal, outputs)))
        {
        }
    }

    /// <summary>True when the goal's state changed.</summary>
    private bool Advance(CampaignGoal goal, TurnOutputs outputs)
    {
        var quest = QuestOf(goal);
        if (quest is not null && Session.Adventure is { Completed: false } followed && followed.AdventureId == quest)
            return false;
        if (quest is null ? Ready(goal) : Session.CompletedAdventures.Contains(quest))
        {
            State.Reached.Add(goal.Id);
            Tell(LocalizedText.Create(l => goal.Final ? l.Pick($"But de la campagne atteint : « {goal.Title[l]} »", $"Goal of the campaign reached: \"{goal.Title[l]}\"")
                : l.Pick($"Étape de la campagne atteinte : « {goal.Title[l]} »", $"Milestone of the campaign reached: \"{goal.Title[l]}\"")), outputs);
            Forces.Show(Forces.Apply(goal.OnReached), outputs);
            return true;
        }
        if (quest is not null && Session.FailedAdventures.Contains(quest))
        {
            Lose(goal, null, outputs);
            return true;
        }
        foreach (var (index, setback) in goal.Setbacks.Index())
        {
            if (State.Setbacks.Contains(SetbackKey(goal, index)) || !Forces.Hold(setback.When))
                continue;
            State.Setbacks.Add(SetbackKey(goal, index));
            if (setback.Lost)
                Lose(goal, setback.Text, outputs);
            // The player learns nothing of a goal they do not know of.
            else if (goal.Hidden)
                TellGm(GmPrompts.EngineTag(Language) + " " + setback.Text[Language]);
            else
                Tell(LocalizedText.Create(l => l.Pick($"{setback.Text[l]} Le but « {goal.Title[l]} » devient plus difficile.", $"{setback.Text[l]} The goal \"{goal.Title[l]}\" becomes harder.")), outputs);
            return true;
        }
        return false;
    }

    private void Lose(CampaignGoal goal, LocalizedText? why, TurnOutputs outputs)
    {
        State.Lost.Add(goal.Id);
        var cause = why ?? LocalizedText.Empty;
        if (goal.Hidden && !goal.Final)
            return;
        Tell(LocalizedText.Create(l => (cause == LocalizedText.Empty ? "" : cause[l] + " ") + l.Pick($"But hors d'atteinte désormais : « {goal.Title[l]} »", $"Goal now out of reach: \"{goal.Title[l]}\"")), outputs);
    }

    private void Tell(LocalizedText note, TurnOutputs outputs)
    {
        outputs.Note(note);
        Log(new ActionApplied(EngineActions.CampaignGoal, note));
        TellGm(GmPrompts.EngineTag(Language) + " " + note[Language]);
    }

    /// <summary>The GM tells the end of the campaign, in town; the game then goes on freely.</summary>
    public async Task TellEpilogueAsync(TurnOutputs outputs, CancellationToken cancellationToken)
    {
        var final = Final!;
        var failed = QuestOf(final) is { } quest ? Session.Log.OfType<AdventureFailed>().LastOrDefault(f => f.AdventureId == quest)?.Note[Language] : null;
        await Dialogue.NarrateOnlyAsync(outputs, TownPrompts.Epilogue(final, State.Reached.Contains(final.Id), Town.TownName, Language, failed), GmTurnKind.Ending, cancellationToken);
        State.Told = true;
        var note = LocalizedText.Create(l => l.Pick($"La campagne est terminée. La partie peut continuer librement depuis {Town.TownName}.", $"The campaign is over. The game may go on freely from {Town.TownName}."));
        outputs.Note(note);
        Log(new ActionApplied(EngineActions.CampaignGoal, note));
    }
}
