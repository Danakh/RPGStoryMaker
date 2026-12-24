using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Quests;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// The quests of a free game in a world: filled from the rule system's frames (<see cref="QuestFiller"/>) for the settlement the
/// character is in and the party as it stands, before the GM speaks of them. The GM offers them, the player accepts one (the
/// "scene" field, or the engine's choices), it is played like any adventure, then free play resumes.
/// </summary>
internal sealed class QuestDirector(GameEngine engine) : EnginePart(engine)
{
    /// <summary>Quests offered at once.</summary>
    private const int MostOffers = 3;

    private const string QuestOption = "quest:";

    /// <summary>A quest the GM's answer took, started once the turn leaves the player free.</summary>
    private string? _pick;

    private QuestState State => Session.Quests;

    /// <summary>A free game in a world, no adventure being followed.</summary>
    private bool InFreePlay => Session.Adventure is null && Session.Setting?.World is not null && Town.OpenWorld is null && Rules.Quests is { Frames.Count: > 0 };

    /// <summary>The settlement the character is in, or null.</summary>
    private Location? Settlement => QuestFiller.SettlementOf(Session.World, Session.World.CurrentLocation);

    /// <summary>The quests the character may take where they are; empty outside free play and away from the settlement offering them.</summary>
    public IReadOnlyList<Adventure> Offers => State.Offers.Count > 0 && InFreePlay && Settlement?.Id == State.Settlement
        ? [.. State.Offers.Select(Session.Setting!.FindAdventure).OfType<Adventure>()] : [];

    /// <summary>Values of the "scene" field in free play: none taken, then the title of each quest; empty without any.</summary>
    public IReadOnlyList<string> SceneChoices => Offers is { Count: > 0 } offers ? [QuestPrompts.FreeLabel[Language], .. offers.Select(o => o.Title[Language])] : [];

    public string? Reminder() => Offers is { Count: > 0 } offers ? QuestPrompts.Reminder(Language, Settlement!.Name, offers) : null;

    /// <summary>At the end of a turn: the offers are filled again when the character reached another settlement or the party changed.</summary>
    public void Refresh(TurnOutputs outputs)
    {
        if (!InFreePlay || !AwaitsPlayer || IsOver || Settlement is not { } here || Session.Setting!.Resolve() is not { } setting || setting.FindLocation(here.Id) is null)
            return;
        var party = string.Join(",", Party.Living.Select(m => $"{m.Id}:{m.Character.Level}"));
        if (State.Settlement == here.Id && State.Party == party)
            return;
        // The offers nobody took leave their place in the setting to the new ones: only what was played stays in the save.
        var free = new Queue<string>(State.Offers);
        State.Offers.Clear();
        State.Settlement = here.Id;
        State.Party = party;
        IReadOnlyList<int> levels = [.. Party.Living.Select(m => m.Character.Level ?? 1)];
        var random = new SeededRandomSource(Session.Seed ^ (0x9E3779B97F4A7C15UL * (ulong)(State.Filled + 1)));
        var frames = Rules.Quests!.Frames.ToList();
        var played = State.Taken.SelectMany(t => State.Drawn.GetValueOrDefault(t) ?? []).ToHashSet(StringComparer.Ordinal);
        // The frames least played first, so that two escorts do not follow each other while something else is left.
        foreach (var frame in frames.OrderBy(f => State.Taken.Count(t => t.StartsWith($"quest-{f.Id}-", StringComparison.Ordinal)))
            .ThenBy(_ => random.NextInt(0, 1_000_000)).ToList())
        {
            if (State.Offers.Count == MostOffers)
                break;
            var id = $"quest-{frame.Id}-{State.Filled + 1}";
            if (QuestFiller.Fill(frame, Rules, new QuestRequest(setting, Session.World, here.Id, levels, (ulong)random.NextInt(1, int.MaxValue), id, played)) is not { } quest)
                continue;
            State.Filled++;
            State.Offers.Add(id);
            State.Drawn[id] = quest.Drawn;
            var adventures = Session.Setting.Adventures;
            if (free.TryDequeue(out var old) && adventures.FindIndex(a => a.Id == old) is >= 0 and var index)
            {
                State.Drawn.Remove(old);
                adventures[index] = quest.Adventure;
            }
            else
                adventures.Add(quest.Adventure);
        }
        while (free.TryDequeue(out var gone))
            State.Drawn.Remove(gone);
    }

    /// <summary>The GM's answer named a quest in its "scene" field: it starts once the turn leaves the player free.</summary>
    public void TakePick(GmResponse response)
    {
        if (response.Scene is { } scene && Offers.FirstOrDefault(o => WorldState.SameName(o.Title[Language], scene)) is { } quest)
            _pick = quest.Id;
    }

    public IReadOnlyList<ProgressOption> TakeOptions() => [.. Offers.Select(o => new ProgressOption(QuestOption + o.Id, o.Title, o.Summary))];

    /// <summary>After a turn: a quest just completed gives way to free play, one just accepted starts. True when it did something.</summary>
    public async Task<bool> ContinueAsync(TurnOutputs outputs, CancellationToken cancellationToken)
    {
        if (!AwaitsPlayer)
            return false;
        if (Session.Adventure is { Completed: true } progress && State.Taken.Contains(progress.AdventureId) && Adventure is { } quest)
        {
            await Keeper.EndChapterAsync(outputs, quest.Title[Language], cancellationToken);
            Director.LeaveAdventureCompanions(outputs);
            Session.Adventure = null;
            Engine.Adventure = null;
            // Filled again wherever the character is; those nobody took give their place to the new ones.
            State.Settlement = null;
            TellGm(QuestPrompts.Over(quest, Language));
            return true;
        }
        if (_pick is not { } pick)
            return false;
        _pick = null;
        if (Offers.FirstOrDefault(o => o.Id == pick) is not { } taken)
            return false;
        await BeginAsync(outputs, taken, cancellationToken);
        return true;
    }

    private async Task BeginAsync(TurnOutputs outputs, Adventure quest, CancellationToken cancellationToken)
    {
        Events.Settle(outputs, leaving: true);
        var recent = Engine.QuestWriter.Recent();
        await Keeper.EndChapterAsync(outputs, Settlement?.Name, cancellationToken);
        State.Offers.Remove(quest.Id);
        State.Taken.Add(quest.Id);
        quest = await Engine.QuestWriter.RewriteAsync(outputs, quest, recent, cancellationToken);
        Director.BeginAdventure(outputs, quest);
        TellGm(QuestPrompts.Departure(Adventure!, Language));
        await Applier.GmStepAsync(outputs, new GmCall(Opening: Opening.NextAdventure), cancellationToken);
    }

    /// <summary>The player takes a quest through the engine (id <c>quest:&lt;adventure&gt;</c>) instead of telling the GM.</summary>
    public async Task<TurnOutcome> TakeOptionAsync(ProgressOption option, CancellationToken cancellationToken)
    {
        var quest = Offers.First(o => QuestOption + o.Id == option.Id);
        Engine.OpenTurn();
        var note = LocalizedText.Create(l => l.Pick($"Le personnage accepte la quête « {quest.Title[l]} »", $"The character accepts the quest \"{quest.Title[l]}\""));
        Log(new ProgressForced(option.Id, note));
        var outputs = new TurnOutputs(Observer);
        outputs.Note(note);
        await BeginAsync(outputs, quest, cancellationToken);
        return Engine.Finish(outputs);
    }
}
