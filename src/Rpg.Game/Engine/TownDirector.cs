using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// Open-world campaigns (<see cref="OpenWorldDefinition"/>): between two adventures the character lives in town, a slice-of-life
/// scene the GM plays freely, and the player takes a quest of the guild's board or the next floor of the dungeon (the "scene"
/// field, or the engine's choices through <see cref="ForcedProgress"/>).
/// </summary>
internal sealed class TownDirector(GameEngine engine) : EnginePart(engine)
{
    public OpenWorldDefinition? OpenWorld => Session.Setting?.Campaign?.OpenWorld;

    /// <summary>The place the character comes back to: the campaign's, until its content moves it (<see cref="WorldEffect.Hub"/>).</summary>
    public string? HubId => Session.Hub ?? OpenWorld?.Hub;

    /// <summary>The new headquarters, when they are not the campaign's first.</summary>
    private OtherHub? Moved => Session.Hub is { } id && id != OpenWorld?.Hub ? OpenWorld?.OtherHubs?.FirstOrDefault(h => h.Place == id) : null;

    /// <summary>The place of the town where quests are taken; null: anywhere.</summary>
    public string? GuildId => Moved is { } moved ? moved.Guild : OpenWorld?.Guild;

    private LocalizedText? Life => Moved is { } moved ? moved.Life : OpenWorld?.Life;

    /// <summary>An adventure the GM's answer took in town ("scene" field), started once the turn leaves the player free.</summary>
    private Adventure? _townPick;

    /// <summary>The GM's answer in town had the hero refuse the quest someone asked of them or forced on them.</summary>
    private bool _refused;

    /// <summary>What an event asks of the hero or forces on them, first of the <see cref="TownChoices"/>.</summary>
    private TownChoice? Asked => Events.Offering is { Quest: { } id } offering && Session.Setting?.FindAdventure(id) is { } asked
        ? new TownChoice(asked, null, Asked: true, offering.Imposed, offering.Due) : null;

    /// <summary>The character is in the town of an open-world campaign, between two adventures (no adventure followed).</summary>
    public bool InTown => OpenWorld is not null && Session.Adventure is null;

    /// <summary>
    /// What the player may take next while <see cref="InTown"/>: the next floor of the dungeon first when the hero has its level,
    /// then the quests of the board, then the floor when it is above the hero's level. Empty outside the town.
    /// </summary>
    public IReadOnlyList<TownChoice> TownChoices
    {
        get
        {
            if (!InTown || OpenWorld is not { } open || Session.Setting is not { } setting)
                return [];
            int level = Character.Level ?? 1;
            TownChoice[] asked = Asked is { } first ? [first] : [];
            // What the campaign leads to comes before the board, unless the party would die of it.
            var goals = Goals.Offers.Select(a => new TownChoice(a, null, Goal: true)).ToLookup(c => PartyRules.ChallengeOf(c.Adventure) != Challenge.Deadly);
            asked = [.. asked, .. goals[true]];
            var quests = asked.Concat(Session.Board.Select(setting.FindAdventure).OfType<Adventure>().Select(a => new TownChoice(a, null))).Concat(goals[false]).ToList();
            if (open.NextFloor(setting, Session.CompletedAdventures) is not { } floor)
                return quests;
            var delve = new TownChoice(floor, open.FloorNumber(floor.Id));
            return asked.Length == 0 && floor.Level <= level && PartyRules.ChallengeOf(floor) != Challenge.Deadly ? [delve, .. quests] : [.. quests, delve];
        }
    }

    /// <summary>
    /// The open world is done: its final goal is settled and the epilogue told, or without one the last floor of the dungeon is
    /// delved, and the character is back in town (the game goes on in town, with the quests left). False outside an open world.
    /// </summary>
    public bool OpenWorldDone => InTown && (Goals.HasFinal ? Goals.Over : OpenWorld is { Floors.Count: > 0 } open && open.NextFloor(Session.Setting!, Session.CompletedAdventures) is null)
        || InTown && TownChoices.Count == 0;

    /// <summary>Player inputs since the character came back to town (or since the game started there).</summary>
    public int TownInputs => Session.Log.SinceTown().Count(e => e is PlayerActed);

    /// <summary>Values of the "scene" field in town: staying, then the title of each choice.</summary>
    public IReadOnlyList<string> TownSceneChoices => [TownPrompts.StayLabel[Language], .. TownChoices.Select(c => c.Adventure.Title[Language]),
        .. InTown && Asked is { } asked ? [TownPrompts.RefuseLabel(asked.Adventure)[Language]] : Array.Empty<string>()];

    public string TownName => Session.World.LocationById(HubId) is { } hub ? hub.Name
        : Session.World.CurrentLocation?.Name ?? Language.Pick("la ville", "town");

    private IReadOnlyList<string> TownChoiceTexts() => [.. TownChoices.Select(c => TownPrompts.Choice(c.Adventure, c.Floor, Language, PartyRules.ChallengeOf(c.Adventure), c.Asked, c.Imposed, c.Due, c.Goal))];

    /// <summary>The living party as a key (members and levels): the board is drawn again when it changes in town.</summary>
    private string PartyKey => string.Join(",", Party.Living.Select(m => $"{m.Id}:{m.Character.Level}"));

    /// <summary>The engine message opening the town scene (<paramref name="first"/>: the game starts there).</summary>
    /// <param name="failed">How the previous adventure was failed; null: it was not.</param>
    public string TownOpening(bool first, string? recovered = null, string? failed = null) =>
        TownPrompts.Opening(Language, TownName, TownChoiceTexts(), Life?[Language], first, recovered, failed);

    /// <summary>The reminder in town, or null outside it.</summary>
    public string? TownReminder() => InTown ? TownPrompts.Reminder(Language, TownName, TownChoiceTexts()) + (Asked is { } asked ? " " + TownPrompts.RefusalReminder(asked, Language) : "") : null;

    /// <summary>The engine's suggestion in town (<see cref="TownPrompts.LookAtBoard"/>).</summary>
    private string BoardInput => TownPrompts.LookAtBoard[Language];

    /// <summary>The player looked at the board's quests since the character came back to town (or since the game started there).</summary>
    private bool BoardLooked => Session.Log.SinceTown().OfType<PlayerActed>().Any(p => WorldState.SameName(p.Text, BoardInput));

    /// <summary>
    /// In town, models seldom suggest setting off (Claude Haiku ignored a reminder asking for it): while the guild's board has
    /// quests, looking at them is suggested first until the player does; then accepting the first choice
    /// (<see cref="TownChoices"/>: the floor of the hero's level, else the board's best quest), which the GM takes through the
    /// "scene" field.
    /// </summary>
    public void SuggestBoard()
    {
        if (!InTown || !TownChoices.Any(c => c.Floor is null))
            return;
        var input = BoardLooked || TownChoices[0].Asked || TownChoices[0].Goal ? TownPrompts.Accept(TownChoices[0].Adventure, TownChoices[0].Floor, Language) : BoardInput;
        Session.Suggestions.RemoveAll(s => WorldState.SameName(s, input));
        Session.Suggestions.Insert(0, input);
    }

    /// <summary>The way to take a choice in town as a <see cref="ProgressOption"/>.</summary>
    private const string TownOption = "town:";

    /// <summary>The way to refuse what is <see cref="Asked"/>.</summary>
    private const string RefuseOption = "refuse:";

    public IReadOnlyList<ProgressOption> TownOptions()
    {
        int level = Character.Level ?? 1;
        var guild = GuildId is { } id ? Session.World.LocationById(id)?.Name : null;
        ProgressOption[] refusal = Asked is { } asked
            ? [new(RefuseOption + asked.Adventure.Id, LocalizedText.Create(l => l.Pick($"Refuser : {asked.Adventure.Title[l]}", $"Refuse: {asked.Adventure.Title[l]}")),
                asked.Imposed ? new("La refuser aura des conséquences ; elle ne sera plus proposée.", "Refusing it will have consequences; it will not be offered again.")
                    : new("Elle ne sera plus proposée.", "It will not be offered again."), GivesUp: true)]
            : [];
        return [.. TownChoices.Select(c =>
        {
            var title = c.Adventure.Title;
            var summary = c.Adventure.Summary;
            int recommended = c.Adventure.Level;
            var challenge = PartyRules.ChallengeOf(c.Adventure);
            var label = c.Floor is { } floor
                ? LocalizedText.Create(l => l.Pick($"Donjon, niveau {floor} : {title[l]}", $"Dungeon, floor {floor}: {title[l]}"))
                : c.Imposed ? LocalizedText.Create(l => l.Pick($"Quête imposée : {title[l]}", $"Forced quest: {title[l]}"))
                : c.Asked ? LocalizedText.Create(l => l.Pick($"Appel à l'aide : {title[l]}", $"Call for help: {title[l]}"))
                : c.Goal ? LocalizedText.Create(l => l.Pick($"But de la campagne : {title[l]}", $"Goal of the campaign: {title[l]}"))
                : LocalizedText.Create(l => (guild ?? l.Pick("Guilde", "Guild")) + l.Pick(" : ", ": ") + title[l]);
            var hint = LocalizedText.Create(l => $"{summary[l]} " + l.Pick($"Niveau conseillé : {recommended}.", $"Recommended level: {recommended}.")
                + (challenge is { } fit ? l.Pick($" Difficulté pour le groupe : {fit.Name()[l]}.", $" Challenge for the party: {fit.Name()[l]}.")
                    : recommended > level ? l.Pick(" Plus dangereux que le niveau du personnage.", " More dangerous than the character's level.") : "")
                + (c.Goal ? l.Pick(" Un échec serait définitif.", " A failure would be final.") : "")
                + (c.Due is { } due ? " " + AdventureActions.Deadline(due)[l] : ""));
            return new ProgressOption(TownOption + c.Adventure.Id, label, hint);
        }), .. refusal];
    }

    /// <summary>
    /// The GM's answer in town named a choice in its "scene" field: it starts once the turn leaves the player free. So does a
    /// quest whose "scene" stayed in town although the player accepted it in the engine's own words (one only opened in the journal is
    /// asked about: <see cref="QuestNotTaken"/>).
    /// </summary>
    public void TakeTownPick(GmResponse response)
    {
        if (!InTown)
            return;
        if (response.Scene is not { } scene || WorldState.SameName(scene, TownPrompts.StayLabel[Language]))
        {
            _townPick = AcceptedInWords ?? _townPick;
            return;
        }
        _refused = Asked is { } asked && Languages.All.Any(l => WorldState.SameName(scene, TownPrompts.RefuseLabel(asked.Adventure)[l]));
        _townPick = TownChoices.FirstOrDefault(c => WorldState.SameName(c.Adventure.Title[Language], scene))?.Adventure;
    }

    /// <summary>The choice the player's latest words accept as the engine suggests it (<see cref="TownPrompts.Accept"/>).</summary>
    private Adventure? AcceptedInWords => Session.Log.SinceTown().OfType<PlayerActed>().LastOrDefault()?.Text is { } said
        ? TownChoices.FirstOrDefault(c => WorldState.SameName(said, TownPrompts.Accept(c.Adventure, c.Floor, Language)))?.Adventure : null;

    /// <summary>
    /// One-shot net: the answer opens in the journal a quest offered here, and stays in town. Claude Haiku did so both for a quest the player
    /// had just accepted, which did not start, and for one they wanted to think about: only the GM can tell.
    /// </summary>
    public string? QuestNotTaken(GmResponse response)
    {
        if (!InTown || response.Scene is { } scene && !WorldState.SameName(scene, TownPrompts.StayLabel[Language]) || AcceptedInWords is not null)
            return null;
        var opened = TownChoices.FirstOrDefault(c => response.Actions.Any(a => WorldActions.OpensQuest(a, c.Adventure.Title[Language])
            || c.Adventure.Quest is { } quest && WorldActions.OpensQuest(a, quest.Title[Language])))?.Adventure;
        return opened is null ? null : TownPrompts.TakenOrNot(opened, TownPrompts.StayLabel, Language);
    }

    /// <summary>
    /// After a turn of an open-world campaign: an adventure just completed sends the character back to town (a slice-of-life
    /// scene, the board drawn again); in town, the adventure the GM's answer took starts.
    /// </summary>
    public async Task ContinueOpenWorldAsync(TurnOutputs outputs, CancellationToken cancellationToken)
    {
        if (!AwaitsPlayer)
            return;
        // What the player just settled counts now: it may force a quest on them.
        if (InTown)
            Events.Settle(outputs);
        if (_refused && Asked is { } refused)
            Refuse(refused, outputs);
        _refused = false;
        // An imposed quest nobody took in time.
        if (Asked is { Due: { } due } waiting && Session.Adventure?.AdventureId != waiting.Adventure.Id && Session.Story.Time > due)
            Director.FailQuest(outputs, waiting.Adventure, AdventureFailure.Expired);
        bool back = Session.Adventure is { Completed: true };
        // Coming back, the chapter of the adventure ends first.
        if (!back)
            Goals.Check(outputs);
        if (back)
            await ReturnToTownAsync(outputs, cancellationToken);
        if (InTown && AwaitsPlayer && Events.Unavoidable is not null && Asked is { } forced)
        {
            _townPick = null;
            await LeaveTownAsync(outputs, forced, cancellationToken);
            return;
        }
        if (back)
            return;
        if (_townPick is { } pick)
        {
            _townPick = null;
            if (TownChoices.FirstOrDefault(c => c.Adventure.Id == pick.Id) is { } choice)
            {
                await LeaveTownAsync(outputs, choice, cancellationToken);
                return;
            }
        }
        if (InTown && Goals.EpilogueDue)
            await Goals.TellEpilogueAsync(outputs, cancellationToken);
        // Days spent in town bring what a scene's end would: resting for weeks, a hunted hero met nobody.
        if (InTown && !Goals.EpilogueDue && Session.Log.OfType<PlayerActed>().LastOrDefault() is { } acted && acted.Turn == Session.Turn
            && Session.Story.Time - acted.Time >= GameTime.MinutesPerDay && !Session.Log.SinceInput().Any(e => e is SceneEnded or StoryEventBegun or StoryEventClosed))
            Events.Reach(EventMoment.Town, outputs);
        if (InTown && Session.BoardParty is { } drawnFor && drawnFor != PartyKey)
        {
            // A recruit joined, a companion fell or a level was gained in town: the guild's board suits the party as it now stands.
            DrawBoard();
            if (drawnFor != JustMoved)
                outputs.Note(new LocalizedText("Le groupe a changé : le tableau de la guilde est refait pour lui.",
                "The party has changed: the guild's board is drawn again for it."));
            AnnounceBoard(outputs);
        }
    }

    /// <summary><see cref="GameSession.BoardParty"/> once the hub moved: the board waits to be drawn there.</summary>
    private const string JustMoved = "moved";

    /// <summary>The hero's base is now <paramref name="place"/>: they are there at once when they were in the former one. Returns what the player sees; null when nothing changed.</summary>
    public LocalizedText? MoveHub(string place)
    {
        if (OpenWorld is null || place == HubId || Session.World.LocationById(place) is not { } hub)
            return null;
        Session.Hub = place;
        if (InTown)
        {
            Settle(hub);
            // Drawn at the end of the turn: a quest of the old board may be starting.
            Session.BoardParty = JustMoved;
        }
        return LocalizedText.Create(l => l.Pick($"Nouveau port d'attache : {hub.Name}.", $"New home base: {hub.Name}."));
    }

    /// <summary>The party is at its base.</summary>
    private void Settle(Location hub)
    {
        hub.Visited = true;
        Session.World.CurrentLocationId = hub.Id;
        foreach (var npc in Session.World.Party)
            npc.LocationId = hub.Id;
    }

    private void Refuse(TownChoice choice, TurnOutputs outputs) => Director.FailQuest(outputs, choice.Adventure, AdventureFailure.Refused, free: !choice.Imposed);

    /// <summary>The adventure is over: its chapter ends, the party goes back to town, rests a few days, and the GM opens the town scene.</summary>
    private async Task ReturnToTownAsync(TurnOutputs outputs, CancellationToken cancellationToken)
    {
        Events.Settle(outputs, leaving: true);
        await Keeper.EndChapterAsync(outputs, Adventure?.Title[Language], cancellationToken);
        Director.LeaveAdventureCompanions(outputs, home: true);
        var failed = Session.Adventure?.Failure is { } why && Adventure is { } lost ? AdventureActions.Failed(lost, why)[Language] : null;
        Session.Adventure = null;
        Engine.Adventure = null;
        Session.Remaining.Clear();
        Session.Suggestions.Clear();
        if (Session.World.LocationById(HubId) is { } hub)
            Settle(hub);
        Clock.PassTime(GameTime.MinutesPerDay, inScene: false);
        string? recovered = null;
        if (PartyRules.Downtime() is { } downtime && downtime[Language].Length > 0)
        {
            Sync();
            outputs.Note(downtime);
            Log(new ActionApplied(EngineActions.Downtime, downtime));
            recovered = downtime[Language];
        }
        // The days gone by may have settled a goal too; what one brings (a new base) is where the board is drawn.
        Goals.Check(outputs);
        DrawBoard();
        AnnounceBoard(outputs);
        if (Goals.EpilogueDue)
        {
            await Goals.TellEpilogueAsync(outputs, cancellationToken);
            return;
        }
        TellGm(TownOpening(first: false, recovered, failed));
        Events.Reach(EventMoment.Town, outputs);
        await Applier.GmStepAsync(outputs, new GmCall(Opening: Opening.NextAdventure), cancellationToken);
    }

    /// <summary>The quests of the board are drawn for the hero's level (<see cref="OpenWorldDefinition.DrawBoard"/>) and told to the player.</summary>
    public void DrawBoard()
    {
        if (OpenWorld is not { } open || Session.Setting is not { } setting)
            return;
        Session.Board.Clear();
        List<string> over = [.. Session.CompletedAdventures, .. Session.FailedAdventures];
        Session.Board.AddRange(open.DrawBoard(setting, Character.Level ?? 1, over, OpenWorldDefinition.BoardRandom(Session.Seed, over.Count),
            PartyRules.ChallengeOf, id => setting.Campaign?.RuleOf(id) is not { } rule || Forces.Hold(rule.When)).Select(a => a.Id));
        if (open.Generic is { } generic && Rules.Quests is { } quests && setting.Resolve() is { } resolved)
        {
            var frames = quests.Frames.Where(f => generic.Frames.Count == 0 || generic.Frames.Any(g => g.Frame == f.Id && Forces.Hold(g.When))).ToList();
            Quests.Fill(resolved, HubId!, frames, open.Board - Session.Board.Count, f => generic.Frames.FirstOrDefault(g => g.Frame == f.Id)?.Background,
                briefs: [.. generic.Briefs.Where(b => Forces.Hold(b.When))], forFrames: generic.Frames.Count > 0 ? 1 : 0);
            Session.Board.AddRange(Session.Quests.Offers);
        }
        Session.BoardParty = PartyKey;
        Log(new TownStarted([.. Session.Board]));
    }

    /// <summary>Note for the player: what the town offers now.</summary>
    private LocalizedText BoardNote()
    {
        var choices = TownChoices;
        return LocalizedText.Create(l => l.Pick("En ville — à faire ensuite : ", "In town — what to do next: ")
            + (choices.Count == 0 ? l.Pick("rien pour l'instant", "nothing for now")
                : string.Join(l.Pick(" ; ", "; "), choices.Select(c => c.Floor is { } floor
                    ? l.Pick($"donjon, niveau {floor} : « {c.Adventure.Title[l]} »", $"dungeon, floor {floor}: \"{c.Adventure.Title[l]}\"")
                    : l.Pick($"quête « {c.Adventure.Title[l]} » (niveau {c.Adventure.Level}", $"quest \"{c.Adventure.Title[l]}\" (level {c.Adventure.Level}")
                        + (PartyRules.ChallengeOf(c.Adventure) is { } fit ? l.Pick($", {fit.Name()[l]} pour le groupe)", $", {fit.Name()[l]} for the party)") : ")")))));
    }

    public void AnnounceBoard(TurnOutputs outputs) => outputs.Note(BoardNote());

    /// <summary>The player takes <paramref name="choice"/>: the town's chapter ends and the adventure starts, presented by the GM.</summary>
    private async Task LeaveTownAsync(TurnOutputs outputs, TownChoice choice, CancellationToken cancellationToken)
    {
        Events.Settle(outputs, leaving: true);
        // Leaving did not get the character out of it.
        if (Events.Unavoidable is not null && Asked is { } forced)
            choice = forced;
        var recent = Engine.QuestWriter.Recent();
        var last = Quests.LastExchange();
        await Keeper.EndChapterAsync(outputs, TownName, cancellationToken);
        Session.Board.Clear();
        var adventure = Quests.Untouched(choice.Adventure.Id) ? await Quests.TakeAsync(outputs, choice.Adventure, recent, cancellationToken) : choice.Adventure;
        Director.BeginAdventure(outputs, adventure);
        bool imposed = Events.Unavoidable == adventure.Id;
        var departure = TownPrompts.Departure(adventure, choice.Floor, Language, forced: imposed);
        if (choice.Floor is null && !imposed)
        {
            await Quests.PresentAsync(outputs, last, departure, cancellationToken);
            return;
        }
        TellGm(departure);
        await Applier.GmStepAsync(outputs, new GmCall(Opening: Opening.NextAdventure), cancellationToken);
    }

    /// <summary>
    /// The player takes a choice of the town through the engine (<see cref="ForcedProgress.ProgressOptions"/>, id <c>town:&lt;adventure&gt;</c>)
    /// instead of telling the GM: the adventure starts at once.
    /// </summary>
    public async Task<TurnOutcome> TakeTownOptionAsync(string optionId, CancellationToken cancellationToken)
    {
        if (Asked is { } asked && optionId == RefuseOption + asked.Adventure.Id)
        {
            Engine.OpenTurn();
            Log(new ProgressForced(optionId, TownOptions().First(o => o.Id == optionId).Label));
            var refusal = new TurnOutputs(Observer);
            Refuse(asked, refusal);
            return Engine.Finish(refusal);
        }
        var choice = optionId.StartsWith(TownOption, StringComparison.Ordinal)
            ? TownChoices.FirstOrDefault(c => c.Adventure.Id == optionId[TownOption.Length..])
            : null;
        if (choice is null)
            throw new LocalizedException("Ce choix n'est plus proposé.", "This choice is not offered any more.");
        Engine.OpenTurn();
        var label = TownOptions().First(o => o.Id == optionId).Label;
        var note = LocalizedText.Create(l => l.Pick($"Le personnage quitte la ville — {label[l]}", $"The character leaves town — {label[l]}"));
        Log(new ProgressForced(optionId, note));
        var outputs = new TurnOutputs(Observer);
        outputs.Note(note);
        await LeaveTownAsync(outputs, choice, cancellationToken);
        return Engine.Finish(outputs);
    }
}
