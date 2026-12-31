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
/// "scene" field, or the engine's choices), it is played like any adventure, then free play resumes. When none is what the player is
/// after, or there is none here, the GM asks for one in that same field and the author model writes it (<see cref="QuestAuthor"/>).
/// </summary>
internal sealed class QuestDirector(GameEngine engine) : EnginePart(engine)
{
    /// <summary>Quests offered at once.</summary>
    private const int MostOffers = 3;

    /// <summary>Written quests among them: one place at least is left to the frames, which are never all played.</summary>
    private const int MostWritten = 2;

    /// <summary>Turns between two quests asked of the author model: the player has time to answer the first.</summary>
    private const int TurnsBetweenBriefs = 5;

    private const string QuestOption = "quest:";

    /// <summary>The player's option that has a quest written.</summary>
    private const string AskOption = QuestOption + "?";

    /// <summary>In <see cref="QuestState.Drawn"/>, the campaign's brief a quest was made from: this, then its id.</summary>
    private const string BriefKey = "brief/";

    /// <summary>A filled quest's id: this, its frame, its number.</summary>
    private const string Prefix = "quest-";

    /// <summary>A quest the GM's answer took, started once the turn leaves the player free.</summary>
    private string? _pick;

    /// <summary>The GM's answer asked for a quest to be written, once the turn leaves the player free.</summary>
    private bool _asked;

    private QuestState State => Session.Quests;

    /// <summary>The system has quests for a free game, and this one is not lived from an open world's town, which has its own.</summary>
    private bool Has => Town.OpenWorld is null && Rules.Quests is { Frames.Count: > 0 };

    /// <summary>No adventure is being followed.</summary>
    private bool InFreePlay => Has && Session.Adventure is null;

    /// <summary>The GM is asked in which settlement the places it invents are (<see cref="WorldActions.SettlementParameter"/>): quests are offered there. Not during an adventure, whose places are written.</summary>
    public bool AsksSettlements => InFreePlay;

    /// <summary>The settlement the character is in, or null.</summary>
    private Location? Settlement => QuestFiller.SettlementOf(Session.World, Session.World.CurrentLocation);

    /// <summary>Where quests are offered: the settlement, else the place itself (a camp, a ship), which has only what is written for it.</summary>
    private Location? Here => Settlement ?? Session.World.CurrentLocation;

    /// <summary>The quests the character may take where they are; empty outside free play and away from the place offering them.</summary>
    public IReadOnlyList<Adventure> Offers => State.Offers.Count > 0 && InFreePlay && Here?.Id == State.Settlement
        ? [.. State.Offers.Select(Session.Setting!.FindAdventure).OfType<Adventure>()] : [];

    /// <summary>Quests may be written for this game now.</summary>
    public bool MayWrite => Options.WriteQuests && InFreePlay && Here is not null && Rules.Quests!.Tailored is not null;

    /// <summary>The GM may ask for a quest: the player has spoken, and the last one asked for is not a few turns old.</summary>
    private bool MayAsk => MayWrite
        && Session.Log.Any(e => e is PlayerActed) && !(State.BriefedAt is { } last && Session.Turn - last < TurnsBetweenBriefs);

    /// <summary>
    /// A free game where quests are ready or may be written: the journal only takes those, once accepted. What the GM makes up otherwise
    /// has no truth, no steps and no reward set in advance. Without any (<see cref="GameEngineOptions.WriteQuests"/> off, no settlement), the GM's own remain.
    /// </summary>
    public bool OpensQuests => InFreePlay && (Offers.Count > 0 || Options.WriteQuests && Rules.Quests!.Tailored is not null);

    /// <summary>Values of the "scene" field in free play: none taken, the title of each quest, one to be written; empty without any of them.</summary>
    public IReadOnlyList<string> SceneChoices
    {
        get
        {
            var offers = Offers;
            bool ask = MayAsk;
            return offers.Count == 0 && !ask ? []
                : [QuestPrompts.FreeLabel[Language], .. offers.Select(o => o.Title[Language]), .. ask ? [QuestPrompts.AskLabel[Language]] : Array.Empty<string>()];
        }
    }

    public string? Reminder()
    {
        // Just written: it alone is to be offered now; afterwards it goes before the others.
        var written = Offers.FirstOrDefault(o => State.Briefs.ContainsKey(o.Id));
        var offers = Offers.Count == 0 ? null
            : QuestPrompts.Reminder(Language, Here!.Name, written is not null && State.BriefedAt == Session.Turn ? [written] : Offers, written, written is null ? null : GiverElsewhere(State.Briefs[written.Id]));
        return !MayAsk ? offers : offers is null ? QuestPrompts.AskReminder(Language) : offers + " " + QuestPrompts.OtherReminder(Language);
    }

    /// <summary>Name of the place where whoever asks for a written quest is, when it is not the town the character is in (<see cref="QuestAuthorRequest.Told"/>); else null.</summary>
    private string? GiverElsewhere(QuestBrief brief) => brief.GiverPlace != brief.Start && Session.World.LocationById(brief.GiverPlace) is { } at
        && (QuestFiller.SettlementOf(Session.World, at) ?? at).Id != Here?.Id ? at.Name : null;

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
        // The party changed under the board: what it already read there stays, as far as it still suits it; what was written for it always does.
        IReadOnlyList<string> standing = State.Settlement == here.Id ? [.. State.Offers] : [];
        var tailored = standing.Where(State.Briefs.ContainsKey).ToList();
        List<string> taken = [.. Session.CompletedAdventures, .. Session.FailedAdventures, .. Session.Setting.Adventures.Select(a => a.Id).Except(State.Offers)];
        var written = WrittenQuests.Suiting(Rules, setting, Session.World, here.Id, Character.Level ?? 1, taken, standing, PartyRules.ChallengeOf, FillRandom())
            .Take(MostWritten).ToList();
        State.Settlement = here.Id;
        State.Party = party;
        Fill(setting, here.Id, Rules.Quests!.Frames, MostOffers - written.Count, keep: tailored);
        State.Offers.InsertRange(0, written.Select(q => q.Id));
        Session.Setting.Adventures.AddRange(written);
    }

    /// <summary>
    /// Fills up to <paramref name="most"/> quests of <paramref name="frames"/> for the settlement <paramref name="settlement"/> and the party as it stands,
    /// in place of those nobody took: they are <see cref="QuestState.Offers"/>.
    /// </summary>
    /// <param name="background">What the campaign adds to the background of a frame's quests.</param>
    /// <param name="keep">Offers that stay, besides those.</param>
    /// <param name="briefs">The campaign's own quests, which come first, in order, those already taken left out.</param>
    /// <param name="forFrames">Places they leave to the frames.</param>
    public void Fill(ResolvedSetting setting, string settlement, IReadOnlyList<QuestFrame> frames, int most, Func<QuestFrame, LocalizedText?>? background = null, IReadOnlyList<string>? keep = null,
        IReadOnlyList<GenericQuestRule>? briefs = null, int forFrames = 0)
    {
        var adventures = Session.Setting!.Adventures;
        Withdraw([.. State.Offers.Except(keep ?? [])]);
        most += State.Offers.Count;
        var random = FillRandom();
        var played = Played();
        // One of the campaign's quests per person: with somebody giving two, the GM takes one for the other.
        var givers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in briefs ?? [])
        {
            if (State.Offers.Count >= Math.Max(1, most - forFrames) || State.Offers.Count >= most)
                break;
            if (played.Contains(BriefKey + rule.Brief!.Id) || MakeOwn(rule, setting, settlement) is not { } own || !givers.Add(TextKeys.Normalize(own.Brief.Giver)))
                continue;
            State.Offers.Add(own.Quest.Id);
            Keep(own.Quest, own.Brief, rule);
        }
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

    /// <summary>The offers nobody took leave the setting: only what was played stays in the save.</summary>
    private void Withdraw(IReadOnlyList<string> offers)
    {
        Session.Setting!.Adventures.RemoveAll(a => offers.Contains(a.Id));
        foreach (var gone in offers)
        {
            State.Offers.Remove(gone);
            State.Drawn.Remove(gone);
            State.Briefs.Remove(gone);
            State.Given.Remove(gone);
        }
    }

    /// <summary>The seed of the next quest written for this game.</summary>
    public ulong NextSeed() => (ulong)FillRandom().NextInt(1, int.MaxValue);

    /// <summary>Titles of the quests on offer and of those taken: a new one has another.</summary>
    public IReadOnlyList<string> Known() =>
        [.. Offers.Select(o => o.Title[Language]), .. State.Taken.Select(t => Session.Setting?.FindAdventure(t)).OfType<Adventure>().Select(a => a.Title[Language])];

    private SeededRandomSource FillRandom() => new(Session.Seed ^ (0x9E3779B97F4A7C15UL * (ulong)(State.Filled + 1)));

    /// <summary>The variants of the frames already played.</summary>
    private HashSet<string> Played() => State.Taken.SelectMany(t => State.Drawn.GetValueOrDefault(t) ?? []).ToHashSet(StringComparer.Ordinal);

    /// <summary>The next quest filled, of <paramref name="frame"/>, not kept yet; null when it does not suit the place or the party.</summary>
    private FilledQuest? Make(QuestFrame frame, ResolvedSetting setting, string settlement, SeededRandomSource random, IReadOnlyCollection<string> played, LocalizedText? background)
    {
        IReadOnlyList<int> levels = [.. Party.Living.Select(m => m.Character.Level ?? 1)];
        var request = new QuestRequest(setting, Session.World, settlement, levels, (ulong)random.NextInt(1, int.MaxValue), IdOf(frame.Id, State.Filled + 1), played);
        return QuestFiller.Fill(frame, Rules, request) is not { } quest ? null : background is null ? quest
            : quest with { Adventure = quest.Adventure with { Background = LocalizedText.Create(l => quest.Adventure.Background[l] + " " + background[l]) } };
    }

    /// <summary>One of the campaign's own quests as its brief alone gives it, not kept yet; null when whoever asks cannot now.</summary>
    private (Adventure Quest, QuestBrief Brief)? MakeOwn(GenericQuestRule rule, ResolvedSetting setting, string settlement, bool byEvent = false) =>
        rule.Brief!.For(Language, setting, Session.World, settlement, Town.GuildId, [.. Party.Living.Select(m => m.Character.Level ?? 1)], NextSeed(), rule.Background, byEvent) is { } brief
        && QuestAuthor.Outline(IdOf(TailoredQuest.Frame, State.Filled + 1), brief, Rules, setting, Session.World, Language) is { } quest ? (quest, brief) : null;

    private void Keep(Adventure quest, QuestBrief brief, GenericQuestRule rule)
    {
        State.Filled++;
        State.Drawn[quest.Id] = [BriefKey + rule.Brief!.Id];
        State.Briefs[quest.Id] = brief;
        State.Given[quest.Id] = rule;
        Session.Setting!.Adventures.Add(quest);
    }

    /// <summary>The id of the campaign's brief (<see cref="CampaignBrief"/>) the quest <paramref name="id"/> was made from; null for any other.</summary>
    public string? BriefOf(string id) => State.Drawn.GetValueOrDefault(id)?.FirstOrDefault(d => d.StartsWith(BriefKey, StringComparison.Ordinal))?[BriefKey.Length..];

    /// <summary>The same for one of the campaign's own quests, written as a brief.</summary>
    private (Adventure Quest, QuestBrief Brief)? MakeOwnGiven(GenericQuestRule given) =>
        Town is { OpenWorld: not null, HubId: { } hub } && Session.Setting?.Resolve() is { } setting && !State.Drawn.Keys.Any(id => BriefOf(id) == given.Brief!.Id)
            ? MakeOwn(given, setting, hub, byEvent: true) : null;

    /// <summary>The generic quest an event's outcome gives now, from the hub of the open world; null when none suits the party.</summary>
    private FilledQuest? MakeGiven(GenericQuestRule given) =>
        Town is { OpenWorld: not null, HubId: { } hub } && Session.Setting?.Resolve() is { } setting && Rules.Quests?.Frames.FirstOrDefault(f => f.Id == given.Frame) is { } frame
            ? Make(frame, setting, hub, FillRandom(), Played(), given.Background) : null;

    /// <summary>An event may give <paramref name="given"/> to the party as it stands.</summary>
    public bool CanGive(GenericQuestRule given) => given.Brief is null ? MakeGiven(given) is not null : MakeOwnGiven(given) is not null;

    /// <summary>
    /// An event gives the hero a generic quest, a new one each time, or one of the campaign's own: it is not one of the <see cref="QuestState.Offers"/>, which the
    /// next board replaces. Returns its id; null when none suits the party.
    /// </summary>
    public string? Give(GenericQuestRule given)
    {
        if (given.Brief is not null)
        {
            if (MakeOwnGiven(given) is not { } own)
                return null;
            Keep(own.Quest, own.Brief, given);
            return own.Quest.Id;
        }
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

    /// <summary>The id of the quest <paramref name="number"/> filled in this game.</summary>
    public static string IdOf(string frame, int number) => $"{Prefix}{frame}-{number}";

    /// <summary>The frame a filled quest comes from; null for any other adventure.</summary>
    public static string? FrameOf(string id) => id.StartsWith(Prefix, StringComparison.Ordinal) && id.LastIndexOf('-') is var end && end > Prefix.Length ? id[Prefix.Length..end] : null;

    /// <summary>A quest offered is taken: no longer on offer, written in full when it was only a brief, its texts fitted to the game when they are a frame's; a written quest has its own.</summary>
    /// <param name="recent">The latest exchanges, read before the scene ended.</param>
    public async Task<Adventure> TakeAsync(TurnOutputs outputs, Adventure quest, IReadOnlyList<string> recent, CancellationToken cancellationToken)
    {
        State.Offers.Remove(quest.Id);
        State.Taken.Add(quest.Id);
        if (State.Briefs.Remove(quest.Id, out var brief))
            // A campaign's own quest is played from its brief alone when no quest is written.
            return Options.WriteQuests ? await Engine.QuestWriter.WriteWholeAsync(outputs, quest, brief, recent, cancellationToken) : quest;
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
        if (BountyByHand(action) is { } bounty)
            return bounty;
        if (action.GetText(QuestAdvance.Parameter) is not { } title || Rules.Trade is not { } trade || trade.MoneyGained(action) is not (> 0 and var money)
            || PaidInAdvance.FirstOrDefault(q => WorldState.SameName(q.Title[Language], title)) is not { } quest)
            return null;
        // An advance the scene's own text plans is counted there already ("the rest of the promise is the final reward").
        if (Adventure is not null && Adventure.FindScene(Session.Adventure!.SceneId)?.Rewards is { } text && action.GetInt("amount") is { } amount
            && System.Text.RegularExpressions.Regex.IsMatch(text[Language], $@"(?<!\d){amount}(?!\d)"))
            return null;
        return (quest, money, money + State.Advances.GetValueOrDefault(quest.Id) >= QuestAdvance.Promised(quest, trade));
    }

    /// <summary>
    /// What was asked is done, the end not reached yet, and the GM pays the very sum the quest still owes: it is that reward, said or not.
    /// Qwen4 35B, asked to leave it to the engine, sent its answer back unchanged, and the last scene paid the 20 GP again (2026-12-30).
    /// </summary>
    private (Adventure Quest, long Money, bool Whole)? BountyByHand(GmAction action) =>
        Adventure is { Tasks.Count: > 0 } quest && Session.Adventure is { Completed: false } progress && quest.FindScene(progress.SceneId) is { IsFinal: false }
        && AdventureTasks.Enough(quest, AdventureTasks.Done(quest, progress)) && Rules.Trade is { } trade && trade.MoneyGained(action) is > 0 and var money
        && money == QuestAdvance.Promised(quest, trade) - State.Advances.GetValueOrDefault(quest.Id) ? (quest, money, true) : null;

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
        else if (MayAsk && response.Scene is { } asked && WorldState.SameName(asked, QuestPrompts.AskLabel[Language]))
            _asked = true;
    }

    /// <summary>The <c>update_quest</c> actions of an answer about a quest the journal does not have.</summary>
    private IReadOnlyList<GmAction> Opened(GmResponse response) => !OpensQuests ? []
        : [.. response.Actions.Where(a => a.Type == WorldActions.UpdateQuest && a.GetText("title") is { } title && Session.World.FindQuest(title) is null)];

    /// <summary>The quest on offer an action names, by its title or the journal's.</summary>
    private Adventure? OfferOf(GmAction action) => action.GetText("title") is not { } title ? null
        : Offers.FirstOrDefault(o => WorldState.SameName(o.Title[Language], title) || o.Quest is { } own && WorldState.SameName(own.Title[Language], title));

    /// <summary>The answer's "scene" field takes a quest, or asks for one: what it writes in the journal says the same thing.</summary>
    private bool Decides(GmResponse response) => response.Scene is { } scene && !WorldState.SameName(scene, QuestPrompts.FreeLabel[Language])
        && SceneChoices.Any(c => WorldState.SameName(c, scene));

    /// <summary>One-shot net: the answer opens in the journal a quest on offer, and "scene" takes none. Accepted, or only heard of? (Qwen4, 2026-12-29.)</summary>
    public string? NotTaken(GmResponse response) => !Decides(response) && Opened(response).Select(OfferOf).OfType<Adventure>().FirstOrDefault() is { } quest
        ? TownPrompts.TakenOrNot(quest, QuestPrompts.FreeLabel, Language) : null;

    /// <summary>One-shot net: the answer opens in the journal a quest nobody wrote.</summary>
    public string? Unwritten(GmResponse response) => !Decides(response) && Opened(response).FirstOrDefault(a => OfferOf(a) is null)?.GetText("title") is { } title
        ? QuestPrompts.Unwritten(title, Offers, MayAsk, Language) : null;

    /// <summary>
    /// The answer without the quests it opens in the journal: the engine writes there those the player takes. One of the GM's own, kept
    /// after the net, is a story it holds to: the author model writes it, as if the GM had asked.
    /// </summary>
    public GmResponse KeepJournal(GmResponse response)
    {
        var opened = Opened(response);
        if (opened.Count == 0)
            return response;
        if (_pick is null && MayAsk && opened.Any(a => OfferOf(a) is null && WorldActions.OpensQuest(a, a.GetText("title")!)))
            _asked = true;
        Log(new ActionRejected(WorldActions.UpdateQuest, new("Quête hors de celles qui sont écrites : pas inscrite au journal.", "Quest outside the written ones: not entered in the journal.")));
        return response with { Actions = [.. response.Actions.Except(opened)] };
    }

    /// <summary>What the player may do through the engine: take a quest, or have one written, which a small GM model does not always ask for (Qwen4, 2026-12-29).</summary>
    public IReadOnlyList<ProgressOption> TakeOptions() =>
    [
        .. Offers.Select(o => new ProgressOption(QuestOption + o.Id, o.Title, o.Summary)),
        .. MayAsk ? [new ProgressOption(AskOption, new("Autre chose : écrire une quête pour moi", "Something else: write a quest for me"),
            new("Une quête s'écrit d'après ce que vous venez de dire et de chercher ; elle vous est proposée, sans engagement.",
                "A quest is written from what you just said and looked for; it is offered to you, with no commitment."))] : Array.Empty<ProgressOption>(),
    ];

    /// <summary>An option of <see cref="TakeOptions"/>.</summary>
    public static bool Owns(ProgressOption option) => option.Id.StartsWith(QuestOption, StringComparison.Ordinal);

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
        if (_asked)
        {
            _asked = false;
            return await OfferWrittenAsync(outputs, cancellationToken);
        }
        if (_pick is not { } pick)
            return false;
        _pick = null;
        if (Offers.FirstOrDefault(o => o.Id == pick) is not { } picked)
            return false;
        await BeginAsync(outputs, picked, cancellationToken);
        return true;
    }

    /// <summary>
    /// The author model writes the brief of the quest the player is after, and the GM offers it at once; it takes the place of the last
    /// one nobody took. False when there is none: the GM's narration stands as it is.
    /// </summary>
    private async Task<bool> OfferWrittenAsync(TurnOutputs outputs, CancellationToken cancellationToken)
    {
        if (!MayAsk || Here is not { } here)
            return false;
        State.BriefedAt = Session.Turn;
        Session.Setting ??= new GameSetting();
        // A place without a settlement has no offers of its own: those of the last one are filled again once back there.
        if (State.Settlement != here.Id)
        {
            Withdraw([.. State.Offers]);
            (State.Settlement, State.Party) = (here.Id, null);
        }
        IReadOnlyList<string> busy = [.. Offers.Where(o => !State.Briefs.ContainsKey(o.Id)).SelectMany(o => o.Npcs).Select(n => n.Name[Language])];
        var id = IdOf(TailoredQuest.Frame, State.Filled + 1);
        var writing = await Engine.QuestWriter.WriteBriefAsync(outputs, id, Known(), busy, NextSeed(), cancellationToken);
        if (writing is { Personal: true })
            await PersonalGoals.HearAsync(outputs, cancellationToken);
        if (writing is not { Quest: { } quest, Brief: { } brief })
            return false;
        Withdraw([.. State.Offers.Where(State.Briefs.ContainsKey)]);
        State.Filled++;
        State.Offers.Insert(0, id);
        State.Briefs[id] = brief;
        Session.Setting.Adventures.Add(quest);
        TellGm(QuestPrompts.OfferWritten(quest, Session.World.CurrentLocation!.Name, Language, GiverElsewhere(brief)));
        await Applier.GmStepAsync(outputs, new GmCall(), cancellationToken);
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

    /// <summary>The chapter ends here and <paramref name="quest"/> begins: written in full when it was only a brief, then presented by the GM.</summary>
    public async Task BeginAsync(TurnOutputs outputs, Adventure quest, CancellationToken cancellationToken)
    {
        Events.Settle(outputs, leaving: true);
        var recent = Engine.QuestWriter.Recent();
        var last = LastExchange();
        await Keeper.EndChapterAsync(outputs, Here?.Name, cancellationToken);
        quest = await TakeAsync(outputs, quest, recent, cancellationToken);
        Director.BeginAdventure(outputs, quest);
        await PresentAsync(outputs, last, QuestPrompts.Departure(Adventure!, Language), cancellationToken);
    }

    private async Task<TurnOutcome> AskAsync(ProgressOption option, CancellationToken cancellationToken)
    {
        Engine.OpenTurn();
        Log(new ProgressForced(option.Id, option.Label));
        var outputs = new TurnOutputs(Observer);
        if (!await OfferWrittenAsync(outputs, cancellationToken))
            // The player asked, and may ask again at once.
            State.BriefedAt = null;
        return Engine.Finish(outputs);
    }

    /// <summary>The player takes a quest through the engine (id <c>quest:&lt;adventure&gt;</c>) instead of telling the GM.</summary>
    public async Task<TurnOutcome> TakeOptionAsync(ProgressOption option, CancellationToken cancellationToken)
    {
        if (option.Id == AskOption)
            return await AskAsync(option, cancellationToken);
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
