using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using Rpg.AI;
using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game;

// Encounters (fights): the player's commands, decisive moments narrated by the GM, the end and its consequences.
public sealed partial class GameEngine
{
    /// <summary>
    /// A command of the player during an encounter, resolved by the rule system without the GM.
    /// When the encounter ends, its report is sent to the GM, who narrates the outcome.
    /// Invalid commands give a warning and change nothing.
    /// </summary>
    public async Task<TurnOutcome> ActAsync(string command, CancellationToken cancellationToken = default)
    {
        if (Encounter is null)
            throw new InvalidOperationException("No encounter in progress.");
        if (string.IsNullOrWhiteSpace(command))
            throw new ArgumentException("The command is empty.", nameof(command));

        var outputs = new TurnOutputs(Observer);
        command = command.Trim();
        try
        {
            if (!Encounter.Act(command))
            {
                outputs.Add(new GameOutput(GameOutputKind.Note, Encounter.Help));
                return Finish(outputs);
            }
        }
        catch (LocalizedException ex)
        {
            outputs.Add(new GameOutput(GameOutputKind.Warning, ex.Text));
            return Finish(outputs);
        }

        Session.Turn++;
        var lines = Encounter.TakeNewLines();
        outputs.AddRange(lines.Select(line => new GameOutput(GameOutputKind.Encounter, line.Text)));
        Log(new EncounterActed(command, [.. lines.Select(line => line.Text)]));
        await AfterEncounterLinesAsync(outputs, lines, cancellationToken);
        await ContinueCampaignAsync(outputs, cancellationToken);
        return Finish(outputs);
    }

    /// <summary>Ends the encounter when it is over, else has the GM narrate its decisive moments (if enabled).</summary>
    private async Task AfterEncounterLinesAsync(TurnOutputs outputs, IReadOnlyList<EncounterLine> lines, CancellationToken cancellationToken)
    {
        var highlights = lines.Where(line => line.Highlight is not null).Select(line => line.Highlight![Language]).ToList();
        if (Encounter!.IsOver)
        {
            await EndEncounterAsync(outputs, _options.NarrateEncounterHighlights ? highlights : [], cancellationToken);
            return;
        }
        Sync();
        if (_options.NarrateEncounterHighlights && highlights.Count > 0)
        {
            Observer?.EncounterUpdated(Encounter, Character);
            await NarrateHighlightsAsync(outputs, highlights, cancellationToken);
        }
    }

    /// <summary>A short narration of decisive moments, without actions: the encounter goes on.</summary>
    private Task NarrateHighlightsAsync(TurnOutputs outputs, IReadOnlyList<string> highlights, CancellationToken cancellationToken) =>
        NarrateOnlyAsync(outputs, GmPrompts.EncounterHighlights(Language, highlights), cancellationToken);

    private async Task EndEncounterAsync(TurnOutputs outputs, IReadOnlyList<string> highlights, CancellationToken cancellationToken)
    {
        var ended = Encounter!;
        var report = ended.Report;
        RecordDeaths(ended.Defeated);
        foreach (var name in ended.FallenFollowers)
            if (Session.World.FindNpc(name) is { Status: World.NpcStatus.Alive, Companion: false } fallen)
            {
                fallen.Status = World.NpcStatus.Dead;
                fallen.Following = false;
                fallen.Light = null;
            }
        foreach (var summoned in ended.Summoned)
            Summon(summoned);
        var survivors = ended.Survivors;
        Encounter = null;
        Log(new EncounterEnded(report));
        Sync();
        // The display shows the fight's last state (the last foe down) while the GM narrates the outcome.
        Observer?.EncounterUpdated(ended, Character);
        Session.LostEncounter = survivors is { } standing && !Character.IsDead
            ? new LostEncounter(Session.Story.CurrentChapter.Number, Scene.Number, Session.World.CurrentLocationId, standing)
            : null;
        if (Character.IsDead)
        {
            await NarrateDeathAsync(outputs, report[Language], cancellationToken);
            return;
        }
        var over = GmPrompts.EncounterOver(Language, report[Language], highlights);
        if (Adventure is not null && Session.Adventure is { Completed: false } progress
            && AdventureActions.FightChoices(Adventure, progress, _rules, Language, Session.World) is null)
            over += AdventureActions.ExitsAfterFights(Adventure, progress, Language);
        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, over));
        await GmStepAsync(outputs, 0, cancellationToken);
    }

    /// <summary>The NPCs the encounter killed (foes of a planned fight that are NPCs) are dead in the world.</summary>
    private void RecordDeaths(IReadOnlyList<string> names)
    {
        foreach (var name in names)
        {
            var npc = Adventure is not null ? AdventureActions.NpcState(Adventure, Session.World, name) : Session.World.FindNpc(name);
            if (npc is null || npc.Status == World.NpcStatus.Dead)
                continue;
            npc.Status = World.NpcStatus.Dead;
            npc.Met = true;
        }
    }
}
