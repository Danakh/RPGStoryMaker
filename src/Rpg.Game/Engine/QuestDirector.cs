using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Quests;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// The quests of a free game, from its start or once its written adventures are over: those written for the open worlds of the
/// rule system that begin in the settlement the character is in (<see cref="WrittenQuests"/>), the others filled from its frames (<see cref="QuestFiller"/>) for that place and the
/// party as it stands, before the GM speaks of them. The GM offers them, the player accepts one (the
/// "scene" field, or the engine's choices), it is played like any adventure, then free play resumes.
/// </summary>
internal sealed class QuestDirector(GameEngine engine) : EnginePart(engine)
{
    /// <summary>Quests offered at once.</summary>
    private const int MostOffers = 3;

    /// <summary>Written quests among them: one place at least is left to the frames, which are never all played.</summary>
    private const int MostWritten = 2;

    private const string QuestOption = "quest:";

    /// <summary>A filled quest's id: this, its frame, its number.</summary>
    private const string Prefix = "quest-";

    /// <summary>A quest the GM's answer took, started once the turn leaves the player free.</summary>
    private string? _pick;

    private QuestState State => Session.Quests;

    /// <summary>The system has quests for a free game, and this one is not lived from an open world's town, which has its own.</summary>
    private bool Has => Town.OpenWorld is null && Rules.Quests is { Frames.Count: > 0 };

    /// <summary>No adventure is being followed.</summary>
    private bool InFreePlay => Has && Session.Adventure is null;

    /// <summary>The GM is asked in which settlement the places it invents are (<see cref="WorldActions.SettlementParameter"/>): quests are offered there. Not during an adventure, whose places are written.</summary>
    public bool AsksSettlements => InFreePlay;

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
        if (!InFreePlay || !AwaitsPlayer || IsOver || Settlement is not { } here)
            return;
        var party = string.Join(",", Party.Living.Select(m => $"{m.Id}:{m.Character.Level}"));
        if (State.Settlement == here.Id && State.Party == party)
            return;
        // A game without any content has quests of its own from now on.
        Session.Setting ??= new GameSetting();
        var setting = PlayedWorld.Of(Session);
        // The party changed under the board: what it already read there stays, as far as it still suits it.
        IReadOnlyList<string> standing = State.Settlement == here.Id ? [.. State.Offers] : [];
        List<string> taken = [.. Session.CompletedAdventures, .. Session.FailedAdventures, .. Session.Setting.Adventures.Select(a => a.Id).Except(State.Offers)];
        var written = WrittenQuests.Suiting(Rules, setting, Session.World, here.Id, Character.Level ?? 1, taken, standing, PartyRules.ChallengeOf, FillRandom())
            .Take(MostWritten).ToList();
        State.Settlement = here.Id;
        State.Party = party;
        Fill(setting, here.Id, Rules.Quests!.Frames, MostOffers - written.Count);
        State.Offers.InsertRange(0, written.Select(q => q.Id));
        Session.Setting.Adventures.AddRange(written);
    }

    /// <summary>
    /// Fills up to <paramref name="most"/> quests of <paramref name="frames"/> for the settlement <paramref name="settlement"/> and the party as it stands,
    /// in place of those nobody took: they are <see cref="QuestState.Offers"/>.
    /// </summary>
    /// <param name="background">What the campaign adds to the background of a frame's quests.</param>
    public void Fill(ResolvedSetting setting, string settlement, IReadOnlyList<QuestFrame> frames, int most, Func<QuestFrame, LocalizedText?>? background = null)
    {
        // The offers nobody took leave the setting: only what was played stays in the save.
        var adventures = Session.Setting!.Adventures;
        adventures.RemoveAll(a => State.Offers.Contains(a.Id));
        foreach (var gone in State.Offers)
            State.Drawn.Remove(gone);
        State.Offers.Clear();
        var random = FillRandom();
        var played = Played();
        // The frames least played first, so that two escorts do not follow each other while something else is left.
        foreach (var frame in frames.OrderBy(f => State.Taken.Count(t => FrameOf(t) == f.Id))
            .ThenBy(_ => random.NextInt(0, 1_000_000)).ToList())
        {
            if (State.Offers.Count == most)
                break;
            if (Make(frame, setting, settlement, random, played, background?.Invoke(frame)) is not { } quest)
                continue;
            State.Filled++;
            State.Offers.Add(quest.Adventure.Id);
            State.Drawn[quest.Adventure.Id] = quest.Drawn;
            adventures.Add(quest.Adventure);
        }
    }

    private SeededRandomSource FillRandom() => new(Session.Seed ^ (0x9E3779B97F4A7C15UL * (ulong)(State.Filled + 1)));

    /// <summary>The variants of the frames already played.</summary>
    private HashSet<string> Played() => State.Taken.SelectMany(t => State.Drawn.GetValueOrDefault(t) ?? []).ToHashSet(StringComparer.Ordinal);

    /// <summary>The next quest filled, of <paramref name="frame"/>, not kept yet; null when it does not suit the place or the party.</summary>
    private FilledQuest? Make(QuestFrame frame, ResolvedSetting setting, string settlement, SeededRandomSource random, IReadOnlyCollection<string> played, LocalizedText? background)
    {
        IReadOnlyList<int> levels = [.. Party.Living.Select(m => m.Character.Level ?? 1)];
        var request = new QuestRequest(setting, Session.World, settlement, levels, (ulong)random.NextInt(1, int.MaxValue), $"{Prefix}{frame.Id}-{State.Filled + 1}", played);
        return QuestFiller.Fill(frame, Rules, request) is not { } quest ? null : background is null ? quest
            : quest with { Adventure = quest.Adventure with { Background = LocalizedText.Create(l => quest.Adventure.Background[l] + " " + background[l]) } };
    }

    /// <summary>The generic quest an event's outcome gives now, from the hub of the open world; null when none suits the party.</summary>
    private FilledQuest? MakeGiven(GenericQuestRule given) =>
        Town is { OpenWorld: not null, HubId: { } hub } && Session.Setting?.Resolve() is { } setting && Rules.Quests?.Frames.FirstOrDefault(f => f.Id == given.Frame) is { } frame
            ? Make(frame, setting, hub, FillRandom(), Played(), given.Background) : null;

    /// <summary>An event may give <paramref name="given"/> to the party as it stands.</summary>
    public bool CanGive(GenericQuestRule given) => MakeGiven(given) is not null;

    /// <summary>
    /// An event gives the hero a generic quest, a new one each time: it is not one of the <see cref="QuestState.Offers"/>, which the
    /// next board replaces. Returns its id; null when none suits the party.
    /// </summary>
    public string? Give(GenericQuestRule given)
    {
        if (MakeGiven(given) is not { } quest)
            return null;
        var id = quest.Adventure.Id;
        State.Filled++;
        State.Drawn[id] = quest.Drawn;
        State.Given[id] = given;
        Session.Setting!.Adventures.Add(quest.Adventure);
        return id;
    }

    /// <summary>The quest <paramref name="id"/> was filled for this game and not taken yet: its texts are still the frame's.</summary>
    public bool Untouched(string id) => State.Drawn.ContainsKey(id) && !State.Taken.Contains(id);

    /// <summary>The frame a filled quest comes from; null for any other adventure.</summary>
    public static string? FrameOf(string id) => id.StartsWith(Prefix, StringComparison.Ordinal) && id.LastIndexOf('-') is var end && end > Prefix.Length ? id[Prefix.Length..end] : null;

    /// <summary>A quest offered is taken: no longer on offer, its texts fitted to the game when they are a frame's; a written quest has its own.</summary>
    /// <param name="recent">The latest exchanges, read before the scene ended.</param>
    public async Task<Adventure> TakeAsync(TurnOutputs outputs, Adventure quest, IReadOnlyList<string> recent, CancellationToken cancellationToken)
    {
        State.Offers.Remove(quest.Id);
        State.Taken.Add(quest.Id);
        return FrameOf(quest.Id) is null ? quest : await Engine.QuestWriter.RewriteAsync(outputs, quest, recent, cancellationToken);
    }

    /// <summary>The quests whose money may be paid in advance now: the one being played until its reward is given, else those the player may take.</summary>
    public IReadOnlyList<Adventure> PaidInAdvance => Rules.Trade is not { } trade ? []
        : [.. (Adventure is { } current ? Session.Adventure is { Completed: false } ? [current] : Array.Empty<Adventure>()
            : Town.InTown ? Town.TownChoices.Where(c => c.Floor is null).Select(c => c.Adventure) : Offers).Select(Engine.SettleReward).Where(q => QuestAdvance.Promised(q, trade) > 0)];

    /// <summary>The quests whose reward the player may haggle over now: once each, unless their texts fix it.</summary>
    public IReadOnlyList<Adventure> Negotiable => [.. PaidInAdvance.Where(q => !q.FixedReward && !State.Agreed.ContainsKey(q.Id))];

    /// <summary>The check of a negotiation was rolled: the reward it leaves, told to the player and the GM.</summary>
    public LocalizedText? SettleBargain(RewardBargain bargain, bool success)
    {
        if (Rules.Trade is not { } trade || Negotiable.FirstOrDefault(q => q.Id == bargain.Quest) is not { } quest)
            return null;
        long promised = QuestAdvance.Promised(quest, trade);
        long agreed = State.Agreed[quest.Id] = success ? Math.Max(promised, Math.Min(bargain.Total, Trade.WithBonus(promised, Trade.MaxHagglePercent))) : promised;
        if (Adventure is { } current && current.Id == quest.Id)
            Engine.Adventure = Engine.SettleReward(current);
        if (!success)
            return LocalizedText.Create(l => l.Pick($"Négociation manquée : la récompense de « {quest.Title[l]} » reste de {trade.DescribeMoney(promised)[l]}.",
                $"Haggling failed: the reward of \"{quest.Title[l]}\" stays at {trade.DescribeMoney(promised)[l]}."));
        NoteAgreed(quest);
        var left = State.Advances.GetValueOrDefault(quest.Id) is > 0 and var paid
            ? LocalizedText.Create(l => l.Pick($", dont {trade.DescribeMoney(Math.Max(0, agreed - paid))[l]} à toucher à la fin", $", {trade.DescribeMoney(Math.Max(0, agreed - paid))[l]} of it to collect at the end")) : LocalizedText.Empty;
        return LocalizedText.Create(l => l.Pick($"Récompense de « {quest.Title[l]} » négociée : {trade.DescribeMoney(agreed)[l]} au lieu de {trade.DescribeMoney(promised)[l]}{left[l]}.",
            $"Reward of \"{quest.Title[l]}\" negotiated: {trade.DescribeMoney(agreed)[l]} instead of {trade.DescribeMoney(promised)[l]}{left[l]}."));
    }

    /// <summary>The journal's quest, whose goal says the first sum, keeps the one agreed.</summary>
    public void NoteAgreed(Adventure adventure)
    {
        if (AgreedOn(adventure) is { } agreed && adventure.Quest is { } own && Session.World.Quests.FirstOrDefault(q => WorldState.SameName(q.Title, own.Title[Language])) is { } quest
            && !quest.Notes.Contains(agreed[Language]))
            quest.Notes.Add(agreed[Language]);
    }

    /// <summary>For the GM while no quest is played: the rewards agreed on, which the quests' texts do not say.</summary>
    public string? AgreedReminder() => Adventure is not null || State.Agreed.Count == 0 ? null
        : string.Join(" ", PaidInAdvance.Select(q => AgreedOn(q) is { } agreed ? $"{Language.Pick($"« {q.Title[Language]} »", $"\"{q.Title[Language]}\"")} : {agreed[Language]}" : null).OfType<string>()) is { Length: > 0 } text ? text : null;

    private LocalizedText? AgreedOn(Adventure adventure)
    {
        if (Rules.Trade is not { } trade)
            return null;
        var settled = Engine.SettleReward(adventure);
        return !settled.Scenes.Any(s => s.PlannedRewards.Any(r => r.Written is not null)) ? null
            : LocalizedText.Create(l => l.Pick($"Récompense négociée : {trade.DescribeMoney(QuestAdvance.Promised(settled, trade))[l]}, au lieu de la somme annoncée d'abord.",
                $"Reward negotiated: {trade.DescribeMoney(QuestAdvance.Promised(settled, trade))[l]}, instead of the sum first announced."));
    }

    /// <summary>The quest <paramref name="action"/> pays an advance on, the sum, and whether it is the whole reward; null when it is no advance.</summary>
    public (Adventure Quest, long Money, bool Whole)? AdvanceOf(GmAction action)
    {
        if (action.GetText(QuestAdvance.Parameter) is not { } title || Rules.Trade is not { } trade || trade.MoneyGained(action) is not (> 0 and var money)
            || PaidInAdvance.FirstOrDefault(q => WorldState.SameName(q.Title[Language], title)) is not { } quest)
            return null;
        // An advance the scene's own text plans is counted there already ("the rest of the promise is the final reward").
        if (Adventure is not null && Adventure.FindScene(Session.Adventure!.SceneId)?.Rewards is { } text && action.GetInt("amount") is { } amount
            && System.Text.RegularExpressions.Regex.IsMatch(text[Language], $@"(?<!\d){amount}(?!\d)"))
            return null;
        return (quest, money, money + State.Advances.GetValueOrDefault(quest.Id) >= QuestAdvance.Promised(quest, trade));
    }

    /// <summary>Keeps the advance an action just paid; what the player and the GM are told of it, null when it was none.</summary>
    /// <param name="advance">What <see cref="AdvanceOf"/> read of the action.</param>
    public LocalizedText? KeepAdvance((Adventure Quest, long Money, bool Whole)? advance)
    {
        if (advance is not { } paid)
            return null;
        var trade = Rules.Trade!;
        long total = State.Advances[paid.Quest.Id] = State.Advances.GetValueOrDefault(paid.Quest.Id) + paid.Money;
        if (Adventure is { } current && current.Id == paid.Quest.Id)
            Engine.Adventure = Engine.SettleReward(current);
        var left = trade.DescribeMoney(Math.Max(0, QuestAdvance.Promised(paid.Quest, trade) - total));
        return LocalizedText.Create(l => l.Pick($"Avance sur « {paid.Quest.Title[l]} » : il restera {left[l]} à toucher à la fin.",
            $"Advance on \"{paid.Quest.Title[l]}\": {left[l]} will be left to collect at the end."));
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
        // A quest, or the game's written adventure (its campaign's last one): what was a story of its own becomes a free game.
        if (Has && Session.Adventure is { Completed: true } progress && Adventure is { } quest && Session.Setting?.NextAdventure(progress.AdventureId, Session.CompletedAdventures) is null)
        {
            bool taken = State.Taken.Contains(quest.Id);
            await Keeper.EndChapterAsync(outputs, quest.Title[Language], cancellationToken);
            Director.LeaveAdventureCompanions(outputs);
            Session.Adventure = null;
            Engine.Adventure = null;
            // Filled again wherever the character is; those nobody took give their place to the new ones.
            State.Settlement = null;
            TellGm(progress.Failure is { } why ? GmPrompts.EngineTag(Language) + " " + AdventureActions.Failed(quest, why)[Language] : QuestPrompts.Over(quest, Language, taken));
            return true;
        }
        if (_pick is not { } pick)
            return false;
        _pick = null;
        if (Offers.FirstOrDefault(o => o.Id == pick) is not { } picked)
            return false;
        await BeginAsync(outputs, picked, cancellationToken);
        return true;
    }

    /// <summary>The latest input of the player and the narration that answered it, read before the chapter ends; null when there is none.</summary>
    public string? LastExchange()
    {
        var entries = Scene.Transcript;
        int input = entries.FindLastIndex(e => e.Role == TranscriptRole.Player);
        var lines = new List<string>();
        if (input >= 0)
            lines.Add(Language.Pick("Joueur : ", "Player: ") + entries[input].Content);
        foreach (var entry in entries.Skip(input + 1).Where(e => e.Role == TranscriptRole.GameMaster))
            if (GmResponse.TryParse(entry.Content, out var answer, out _) && answer.Narration.Length > 0)
                lines.Add(Language.Pick("MJ : ", "GM: ") + answer.Narration);
        return lines.Count == 0 ? null : string.Join("\n", lines);
    }

    /// <summary>How the adventure just begun starts when its first scene happens in the settlement the character is in; null when it is elsewhere.</summary>
    private QuestStart? StartsHere(string? lastExchange)
    {
        var world = Session.World;
        var first = Adventure!.Scenes[0];
        if (world.CurrentLocation is not { } here || first.Place is not { } id || world.LocationById(id) is not { } place
            || place.Id != here.Id && (QuestFiller.SettlementOf(world, here) is not { } settlement || QuestFiller.SettlementOf(world, place)?.Id != settlement.Id))
            return null;
        var present = first.Npcs.Select(Adventure.FindNpc).OfType<AdventureNpc>()
            .Select(n => world.Npcs.FirstOrDefault(o => o.SourceId == n.Id || WorldState.SameName(o.Name, n.Name[Language])))
            .OfType<Npc>().Where(n => n is { Met: true, Status: NpcStatus.Alive } && (n.Following || n.LocationId == here.Id)).Select(n => n.Name).Distinct().ToList();
        return new QuestStart(here.Name, present, lastExchange);
    }

    /// <summary>
    /// The GM presents the first scene of the quest just begun: straight on from the present moment when it happens here (a moment
    /// of the day chosen by the GM would put the clock on to the next day), else after <paramref name="departure"/>.
    /// </summary>
    public async Task PresentAsync(TurnOutputs outputs, string? lastExchange, string departure, CancellationToken cancellationToken)
    {
        var start = StartsHere(lastExchange);
        TellGm(start is null ? departure : QuestPrompts.DepartureHere(Adventure!, start, Language));
        await Applier.GmStepAsync(outputs, new GmCall(Opening: start is null ? Opening.NextAdventure : start.Present.Count > 0 ? Opening.None : Opening.Scene), cancellationToken);
    }

    private async Task BeginAsync(TurnOutputs outputs, Adventure quest, CancellationToken cancellationToken)
    {
        Events.Settle(outputs, leaving: true);
        var recent = Engine.QuestWriter.Recent();
        var last = LastExchange();
        await Keeper.EndChapterAsync(outputs, Settlement?.Name, cancellationToken);
        quest = await TakeAsync(outputs, quest, recent, cancellationToken);
        Director.BeginAdventure(outputs, quest);
        await PresentAsync(outputs, last, QuestPrompts.Departure(Adventure!, Language), cancellationToken);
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
