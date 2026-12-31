using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.Core.Dice;
using Rpg.Game.GameMaster;
using Rpg.Game.Quests;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// The events written in the world and the campaign (<see cref="SettingEvent"/>, option <see cref="GameOptions.StoryEvents"/>), one
/// at a time. The engine begins a step at one of its moments, on dice of its own; the GM plays it and names its outcome
/// (<see cref="EngineActions.EventOutcome"/>), or the player's input chose it; the engine applies it. Events for a first companion are
/// drawn for a hero alone only, and come sooner and sooner until one does. Off, nothing is drawn and the GM knows nothing of them.
/// </summary>
internal sealed class StoryEventFamily(GameEngine engine) : ActionFamily(engine)
{
    /// <summary>Chances in 100 that a moment brings an event, and what each moment that brought none adds.</summary>
    private const int Chance = 10, ChancePerMiss = 5;

    /// <summary>The same for a hero without a companion who is new to it (<see cref="NoviceAdventures"/>): one by the fifth moment.</summary>
    private const int NoviceChance = 30, NoviceChancePerMiss = 20;

    /// <summary>What the campaign decides of the first companion; null: the default.</summary>
    private FirstCompanion? First => Session.Setting?.Campaign?.FirstCompanion;

    /// <summary>A hero is new to it until they completed this many adventures.</summary>
    private int NoviceAdventures => First is { From: FirstCompanionFrom.Events } first ? first.Within : FirstCompanion.DefaultWithin;

    /// <summary>Player inputs a step waits for its outcome.</summary>
    public const int StepLimit = 10;

    /// <summary>Times a later step is offered again after it was left without an outcome.</summary>
    private const int MaxLapses = 2;

    private readonly ResolvedSetting? _setting = engine.Session.Setting?.Resolve();

    private bool Active => Session.Options.StoryEvents && _setting is { Events.Count: > 0 };

    /// <summary>The event that began and is not over.</summary>
    private EventProgress? Current => Active && Session.Events.Begun.LastOrDefault() is { Ended: false } current && Definition(current) is not null ? current : null;

    private SettingEvent? Definition(EventProgress progress) => _setting?.Events.FirstOrDefault(e => e.Id == progress.Event);

    /// <summary>The step being played, with its event; null when none is.</summary>
    public (SettingEvent Event, SettingEventStep Step, EventProgress Progress)? Playing =>
        Current is { Open: true } progress && Definition(progress) is { } played && played.FindStep(progress.Step) is { } step ? (played, step, progress) : null;

    /// <summary>The adventure an event offered or imposed, neither completed nor failed: the player may take it in town.</summary>
    public string? OfferedQuest => Offering?.Quest;

    /// <summary>The event waiting for the quest it offered or imposed.</summary>
    public EventProgress? Offering => Current is { Open: false, Quest: { } quest } progress && !Session.CompletedAdventures.Contains(quest) && !Session.FailedAdventures.Contains(quest) ? progress : null;

    /// <summary>The imposed quest that starts now, whatever the player would rather do; null: none.</summary>
    public string? Unavoidable => Offering is { AtOnce: true, Quest: var quest } ? quest : null;

    /// <summary>Game time past which the quest <paramref name="id"/> an event imposed is failed; null: no such quest or no deadline.</summary>
    public long? DueOf(string id) => Offering is { } progress && progress.Quest == id ? progress.Due : null;

    // ---- The GM's action

    public override IEnumerable<GmActionDefinition> Definitions()
    {
        if (Playing is not { } playing)
            yield break;
        yield return new GmActionDefinition(EngineActions.EventOutcome,
            new("L'issue de l'événement en cours, dès que l'histoire l'a décidée (le joueur a choisi) : le moteur l'applique — la suite de l'événement, une quête offerte, un compagnon qui rejoint le groupe — ; n'ajoute aucune action pour cela.",
                "How the event under way came out, as soon as the story settled it (the player chose): the engine applies it — what follows, a quest offered, a companion joining the party —; add no action for that."),
            [new("outcome", GmSchema.Enum([.. playing.Step.Outcomes.Select(o => o.Label[Language])]), new("l'issue", "the outcome"))]);
    }

    public override string Offer => Playing is { } playing ? $"event:{playing.Event.Id}/{playing.Step.Id}" : "";

    public override bool Knows(string type) => type == EngineActions.EventOutcome;

    public override LocalizedText? Validate(GmAction action, WorldState world)
    {
        if (Playing is not { } playing)
            return new("aucun événement n'est en cours.", "no event is under way.");
        var outcome = Find(playing.Step, action.GetText("outcome"));
        return outcome is null
            ? LocalizedText.Create(l => l.Pick("« outcome » : une des issues ", "\"outcome\": one of ") + string.Join(" ; ", playing.Step.Outcomes.Select(o => o.Label[l])))
            : Refusal(outcome);
    }

    private SettingEventOutcome? Find(SettingEventStep step, string? label) =>
        label is null ? null : step.Outcomes.FirstOrDefault(o => Languages.All.Any(l => WorldState.SameName(o.Label[l], label)));

    /// <summary>Why an outcome cannot be: someone would join a party that has no place left.</summary>
    private LocalizedText? Refusal(SettingEventOutcome outcome) =>
        outcome.Joins is { } id && NpcOf(id) is not { Companion: true } && Recruits.LivingCompanions >= GameSession.MaxCompanions
            ? new($"Le groupe a déjà {GameSession.MaxCompanions} compagnons : personne ne peut s'y joindre.", $"The party already has {GameSession.MaxCompanions} companions: nobody can join it.")
            : null;

    public override GmActionResult Apply(GmAction action)
    {
        if (Validate(action, Session.World) is { } error)
            return new GmActionRejected(error);
        var playing = Playing!.Value;
        return new GmActionApplied(Close(playing.Event, playing.Step, playing.Progress, Find(playing.Step, action.GetText("outcome"))!));
    }

    // ---- What the GM is told

    /// <summary>While a step is played: how it may come out, and what it is when the scene no longer says it; null otherwise.</summary>
    public string? Reminder()
    {
        if (Playing is not { } playing)
            return null;
        var outcomes = string.Join(" ; ", playing.Step.Outcomes.Select(o => Language.Pick($"« {o.Label[Language]} »", $"\"{o.Label[Language]}\"")));
        var text = playing.Step.Text[Language];
        var reminder = Language.Pick($"Événement en cours : « {playing.Event.Title[Language]} ».", $"Event under way: \"{playing.Event.Title[Language]}\".");
        if (!Scene.Transcript.Any(e => e.Role == TranscriptRole.Engine && e.Content.Contains(text, StringComparison.Ordinal)))
            reminder += " " + text;
        return reminder + " " + Language.Pick(
            $"Le joueur décide ; dès que c'est tranché, event_outcome avec l'une de ces issues : {outcomes}.",
            $"The player decides; as soon as it is settled, event_outcome with one of these outcomes: {outcomes}.");
    }

    /// <summary>An NPC who joins the party through the event under way: not recruited by hand meanwhile.</summary>
    public bool Holds(Npc npc) => Current is { } progress && npc.SourceId is { } id
        && Definition(progress)!.Steps.SelectMany(s => s.Outcomes).Any(o => o.Joins == id);

    // ---- The steps

    /// <summary>
    /// The story reached <paramref name="moment"/>: the event going on takes its next step if this is its moment, else a new event
    /// may begin. What happens is told to the GM, whose next answer plays it.
    /// </summary>
    public void Reach(EventMoment moment, TurnOutputs outputs)
    {
        if (!Active || Engine.IsOver)
            return;
        if (Current is { } progress)
        {
            if (Lost(progress))
                progress.Ended = true;
            else if (progress.Open || OfferedQuest is not null)
                return;
            else if (Definition(progress)!.FindStep(progress.Step) is { } next)
            {
                if (Fits(next, moment))
                    Begin(Definition(progress)!, next, progress, outputs);
                return;
            }
        }
        if (Draw(moment) is not { } drawn)
            return;
        var begun = new EventProgress { Event = drawn.Id, Step = drawn.Steps[0].Id, BegunAt = Session.Story.Time };
        Session.Events.Begun.Add(begun);
        Begin(drawn, drawn.Steps[0], begun, outputs);
    }

    /// <summary>The adventure being followed gives an event its moment: a floor of the open world's dungeon, else a quest.</summary>
    public EventMoment AdventureMoment =>
        Session.Adventure is { } followed && Town.OpenWorld is { } open && open.Floors.Contains(followed.AdventureId) ? EventMoment.Dungeon : EventMoment.Quest;

    private bool Fits(SettingEventStep step, EventMoment moment) => step.Moments.Contains(moment)
        && (moment is not (EventMoment.Quest or EventMoment.Dungeon) || step.Adventures.Count == 0 || step.Adventures.Contains(Session.Adventure?.AdventureId ?? ""));

    /// <summary>The event this moment brings, from the game's seed and the number of draws (never the game's dice); null: none.</summary>
    private SettingEvent? Draw(EventMoment moment)
    {
        int level = Character.Level ?? 1;
        bool alone = Recruits.LivingCompanions == 0;
        var state = Session.Events;
        var fitting = _setting!.Events.Where(e => MayBegin(e) && level >= e.MinLevel && level <= (e.MaxLevel ?? int.MaxValue)
            && (e.Purpose != EventPurpose.Companion || alone && First?.From != FirstCompanionFrom.Nobody) && Fits(e.Steps[0], moment)
            // Someone the hero already lost, or who already goes with them, does not come in a second time.
            && e.Cast.All(id => NpcOf(id) is null or { Status: NpcStatus.Alive, Companion: false })
            // An adventure done is not offered again.
            && !e.Quests.Any(q => Session.CompletedAdventures.Contains(q) || Session.FailedAdventures.Contains(q))
            && !(e.Imposes && Resting) && e.GenericQuests.All(Quests.CanGive) && Forces.Hold(e.When)).ToList();
        // What the state of the world calls for happens, in the content's order: no die decides.
        if (fitting.FirstOrDefault(e => e.Due) is { } due)
            return due;
        if (fitting.Count == 0)
            return null;
        var companions = fitting.Where(e => e.Purpose == EventPurpose.Companion).ToList();
        bool novice = companions.Count > 0 && Session.CompletedAdventures.Count < NoviceAdventures;
        if (novice)
            fitting = companions;
        var random = new SeededRandomSource(Session.Seed ^ (0xD1B54A32D192ED03UL * (ulong)(state.Draws + 1)));
        state.Draws++;
        int chance = novice ? NoviceChance + NoviceChancePerMiss * state.Misses : Chance + ChancePerMiss * state.Misses;
        // The campaign promised one by then.
        if (novice && First is { From: FirstCompanionFrom.Events } && Session.CompletedAdventures.Count >= NoviceAdventures - 1)
            chance = 100;
        if (random.NextInt(1, 100) > chance)
        {
            state.Misses++;
            return null;
        }
        state.Misses = 0;
        int pick = random.NextInt(1, fitting.Sum(e => e.Weight));
        return fitting.First(e => (pick -= e.Weight) <= 0);
    }

    /// <summary>An imposed quest was over too lately for another one.</summary>
    private bool Resting => Session.Events.ImposedOverAt is { } over
        && Session.Story.Time - over < (long)(Town.OpenWorld?.Respite ?? OpenWorldDefinition.DefaultRespite) * GameTime.MinutesPerDay;

    /// <summary>It never began, or it repeats and enough days went by.</summary>
    private bool MayBegin(SettingEvent written) => Session.Events.Begun.LastOrDefault(b => b.Event == written.Id) is not { } last
        || written.RepeatDays is { } days && Session.Story.Time - last.BegunAt >= (long)days * GameTime.MinutesPerDay;

    /// <summary>Someone the event cannot do without is dead or gone, or joined the party another way.</summary>
    private bool Lost(EventProgress progress) => Definition(progress)!.Steps.SelectMany(s => s.Outcomes).Select(o => o.Joins).OfType<string>()
        .Any(id => NpcOf(id) is { } npc && (npc.Status != NpcStatus.Alive || npc.Companion));

    private Npc? NpcOf(string id) => Session.World.Npcs.FirstOrDefault(n => n.SourceId == id);

    private void Begin(SettingEvent begun, SettingEventStep step, EventProgress progress, TurnOutputs outputs)
    {
        progress.Open = true;
        progress.Failed = false;
        progress.Chosen = null;
        progress.Quest = null;
        progress.Escort = null;
        progress.Imposed = progress.AtOnce = progress.Last = false;
        progress.Due = null;
        foreach (var id in step.Npcs)
            Enter(id);
        var note = LocalizedText.Create(l => l.Pick($"Événement : « {begun.Title[l]} »", $"Event: \"{begun.Title[l]}\""));
        outputs.Note(note);
        Log(new StoryEventBegun(begun.Id, step.Id, note));
        TellGm(Language.Pick(
            $"{GmPrompts.EngineTag(Language)} Un événement survient maintenant, en plus de ce qui se passe (notes pour toi, à ne pas réciter) : {step.Text[Language]} Fais-le arriver dans ta prochaine narration, à l'endroit où est le personnage, sans décider à sa place.",
            $"{GmPrompts.EngineTag(Language)} An event happens now, on top of what is going on (notes for you, not to be recited): {step.Text[Language]} Bring it about in your next narration, where the character is, without deciding for them.") + (step.Outcomes.Any(o => o.Generic is { Brief: null }) ? " " + UnwrittenQuest : "")
            + string.Concat(step.Outcomes.Select(o => o.Generic?.Brief).OfType<CampaignBrief>().DistinctBy(b => b.Id).Select(b => " " + BriefedQuest(b))));
        Sync();
    }

    /// <summary>
    /// Told with an event that brings a generic quest, filled only once the hero agrees: Claude Haiku named someone lost in the
    /// labyrinth, then the quest was about someone else, on another road.
    /// </summary>
    private string UnwrittenQuest => Language.Pick(
        "La quête dont il s'agit n'est pas encore écrite : le moteur en donnera les noms, les lieux et les détails quand le personnage l'aura prise. D'ici là, ceux qui parlent n'en disent pas plus que ces notes : n'invente ni le nom de la personne, de l'objet ou du lieu en cause, ni circonstance ; si le joueur demande, ils répondent qu'on lui dira tout s'il accepte.",
        "The quest this is about is not written yet: the engine will give its names, places and details once the character has taken it. Until then, whoever speaks says no more than these notes: invent neither the name of the person, object or place concerned, nor any circumstance; if the player asks, they answer that everything will be told if they agree.");

    /// <summary>Told with an event that brings one of the campaign's own quests: what is announced of it, and that the rest comes later.</summary>
    private string BriefedQuest(CampaignBrief brief) => Language.Pick(
        $"La quête dont il s'agit est « {brief.Title[Language]} » : {brief.Summary[Language]} Ceux qui parlent peuvent dire cela, et rien de plus : le moteur donnera le reste quand le personnage l'aura prise. N'invente ni autre nom, ni autre lieu, ni circonstance, ni somme ; si le joueur demande, ils répondent qu'on lui dira tout s'il accepte.",
        $"The quest this is about is \"{brief.Title[Language]}\": {brief.Summary[Language]} Whoever speaks may say this, and nothing more: the engine will give the rest once the character has taken it. Invent no other name, place, circumstance nor sum; if the player asks, they answer that everything will be told if they agree.");

    /// <summary>An NPC of the event is where the hero is: in the world from now on, met.</summary>
    private void Enter(string id)
    {
        var npc = NpcOf(id);
        if (npc is null && _setting!.FindNpc(id) is { } written)
        {
            npc = WorldState.NpcOf(written, Language);
            // They join through the outcome alone: not offered as a recruit meanwhile.
            npc.RecruitClass = npc.RecruitTerms = null;
            npc.RecruitCost = null;
            npc.RecruitOptions = null;
            Session.World.Npcs.Add(npc);
        }
        if (npc is null)
            return;
        npc.Met = true;
        npc.LocationId = Session.World.CurrentLocationId;
    }

    /// <summary>The outcome happens. The step is closed first: what it brings may look at the event.</summary>
    private LocalizedText Close(SettingEvent played, SettingEventStep step, EventProgress progress, SettingEventOutcome outcome)
    {
        progress.Open = false;
        progress.Chosen = null;
        progress.Lapses = 0;
        var quest = outcome.Generic is { } generic ? Quests.Give(generic) : outcome.Quest;
        // A quest offered keeps the event going until it is over, even when nothing follows it.
        progress.Ended = outcome.Next is null && quest is null;
        progress.Last = outcome.Next is null;
        if (outcome.Next is { } next)
            progress.Step = next;
        progress.Quest = quest;
        progress.Imposed = quest is not null && outcome.Imposed is not null;
        progress.AtOnce = quest is not null && outcome.Imposed is { AtOnce: true };
        progress.Due = quest is not null && outcome.Imposed?.Days is { } days ? GameTime.EndOfDay(Session.Story.Time, days) : null;
        progress.Escort = quest is null ? null : outcome.Follows;
        Log(new StoryEventClosed(played.Id, step.Id, outcome.Label));

        var notes = new List<LocalizedText>();
        if (quest is not null && Session.Setting?.FindAdventure(quest) is { } offered)
            notes.Add(outcome.Imposed is { AtOnce: true }
                ? LocalizedText.Create(l => l.Pick($"Impossible d'y échapper : « {offered.Title[l]} »", $"There is no way out of it: \"{offered.Title[l]}\""))
                : progress.Due is { } due
                ? LocalizedText.Create(l => l.Pick($"Quête imposée, à prendre à {Town.TownName} : « {offered.Title[l]} ». {AdventureActions.Deadline(due)[l]} La refuser aura des conséquences.",
                    $"Quest forced on you, to be taken in {Town.TownName}: \"{offered.Title[l]}\". {AdventureActions.Deadline(due)[l]} Refusing it will have consequences."))
                : LocalizedText.Create(l => l.Pick($"Nouvelle quête à entreprendre depuis {Town.TownName} : « {offered.Title[l]} »", $"New quest to take up from {Town.TownName}: \"{offered.Title[l]}\"")));
        else if (outcome.Follows is { } follower)
            Follow(follower, notes);
        if (outcome.Joins is { } joining && Join(joining) is { } joined)
            notes.Add(joined);
        notes.AddRange(Forces.Apply(outcome.Effects ?? []));
        if (progress.Ended)
            notes.AddRange(Release(played, outcome.Follows));
        // Nothing to tell the player of an outcome that changes nothing yet.
        return notes.Count == 0 ? LocalizedText.Empty : LocalizedText.Create(l => string.Join("\n", notes.Select(n => n[l])));
    }

    /// <summary>The event is over: its people who followed the hero leave, but <paramref name="kept"/>.</summary>
    private List<LocalizedText> Release(SettingEvent played, string? kept = null)
    {
        var notes = new List<LocalizedText>();
        foreach (var npc in played.Cast.Select(NpcOf).OfType<Npc>().Where(n => n.Following && !n.Companion && n.SourceId != kept))
        {
            npc.Following = false;
            notes.Add(LocalizedText.Create(l => l.Pick($"{npc.Name} quitte le personnage", $"{npc.Name} leaves the character")));
        }
        return notes;
    }

    private void Follow(string id, List<LocalizedText> notes)
    {
        if (NpcOf(id) is not { Status: NpcStatus.Alive, Companion: false, Following: false } npc)
            return;
        npc.Following = true;
        npc.Attitude = NpcAttitude.Friendly;
        npc.LocationId = Session.World.CurrentLocationId;
        notes.Add(LocalizedText.Create(l => l.Pick($"{npc.Name} accompagne le personnage", $"{npc.Name} goes along with the character")));
    }

    /// <summary>The NPC joins the party for good, as recruit_companion does, with what the content says of them.</summary>
    private LocalizedText? Join(string id, bool free = false)
    {
        Enter(id);
        if (NpcOf(id) is not { Companion: false } npc || _setting!.FindNpc(id)?.Recruit is not { } recruit)
            return null;
        npc.TakeRecruit(recruit, Language);
        if (free)
            npc.RecruitCost = null;
        if (npc.Attitude == NpcAttitude.Hostile)
            npc.Attitude = NpcAttitude.Friendly;
        var hire = new GmAction(EngineActions.RecruitCompanion, JsonSerializer.SerializeToElement(new JsonObject { ["type"] = EngineActions.RecruitCompanion, ["name"] = npc.Name }));
        return Catalog.Apply(hire) switch
        {
            GmActionApplied applied => applied.Note,
            GmActionRejected rejected => rejected.Reason,
            _ => null,
        };
    }

    /// <summary>The game starts: whoever the campaign has go with the hero from the start joins them, for nothing (<see cref="FirstCompanionFrom.Start"/>).</summary>
    public void StartTogether(TurnOutputs outputs)
    {
        if (First is not { From: FirstCompanionFrom.Start, Npc: { } id } || NpcOf(id) is { Companion: true } || Recruits.LivingCompanions >= GameSession.MaxCompanions)
            return;
        if (Join(id, free: true) is not { } note)
            return;
        outputs.Note(note);
        Log(new ActionApplied(EngineActions.RecruitCompanion, note));
        TellGm(GmPrompts.EngineTag(Language) + " " + Language.Pick($"Dès le début de la partie, avec le personnage et depuis un certain temps déjà : {note[Language]}", $"From the start of the game, with the character and for some time already: {note[Language]}"));
        Sync();
    }

    // ---- What the player says, and time that passes

    /// <summary>What the player may say to settle the step, not said yet.</summary>
    public IReadOnlyList<string> Suggested => Playing is { } playing && (playing.Progress.Chosen is null || playing.Progress.Failed)
        ? [.. playing.Step.Outcomes.Where(o => o.Input is not null && Refusal(o) is null).Select(o => o.Input![Language])]
        : [];

    /// <summary>The player's input is one of <see cref="Suggested"/>: the outcome is theirs, whatever the GM's answer forgets.</summary>
    public void Hear(string text)
    {
        if (Playing is { } playing && playing.Step.Outcomes.FirstOrDefault(o => o.Input is { } input && WorldState.SameName(input[Language], text)) is { } outcome)
        {
            playing.Progress.Chosen = outcome.Label.English;
            playing.Progress.Failed = false;
        }
    }

    /// <summary>
    /// The turn ends, or (<paramref name="leaving"/>) the character leaves where the step is played: the outcome the player chose is
    /// applied when the GM did not name it; a step that waited too long is left behind.
    /// </summary>
    public void Settle(TurnOutputs outputs, bool leaving = false)
    {
        if (Playing is not { } playing || !AwaitsPlayer)
            return;
        var (played, step, progress) = playing;
        // The GM may have moved the character while presenting the step: its people are with them.
        if (!leaving && Session.Log.SinceInput().OfType<StoryEventBegun>().Any())
            foreach (var npc in step.Npcs.Select(NpcOf).OfType<Npc>())
                npc.LocationId = Session.World.CurrentLocationId;
        // The dice have their say: an attempt that failed settles nothing, the next success does.
        if (progress.Chosen is not null && Session.Log.SinceInput().OfType<RollResolved>().LastOrDefault(r => r.Success is not null) is { } roll)
            progress.Failed = roll.Success == false;
        // Someone made to follow by hand is someone the hero took along: the outcome the event is written for.
        var outcome = progress is { Chosen: { } chosen, Failed: false } ? Find(step, chosen)
            : leaving && step.Npcs.Select(NpcOf).Any(n => n is { Following: true, Companion: false }) ? step.Outcomes[0]
            : null;
        bool late = Session.Log.Since(e => e is StoryEventBegun).Count(e => e is PlayerActed) >= StepLimit;
        // What is forced on the hero does not go away for being ignored.
        if (outcome is null && (leaving || late))
            outcome = step.Outcomes.FirstOrDefault(o => o.Imposed is not null);
        if (outcome is not null && Refusal(outcome) is null)
        {
            var note = Close(played, step, progress, outcome);
            if (note != LocalizedText.Empty)
                outputs.Note(note);
            Log(new ActionApplied(EngineActions.EventOutcome, note));
            TellGm(GmPrompts.Results(Language, [Language.Pick($"Événement « {played.Title[Language]} » : {outcome.Label[Language]}.", $"Event \"{played.Title[Language]}\": {outcome.Label[Language]}.")
                + (note == LocalizedText.Empty ? "" : " " + note[Language])]));
            Sync();
            return;
        }
        if (!leaving && !late)
            return;
        progress.Open = false;
        progress.Chosen = null;
        progress.Lapses++;
        // The first step was the hero's chance; a later one comes back at its next moment.
        progress.Ended = step == played.Steps[0] || progress.Lapses >= MaxLapses;
        Log(new StoryEventClosed(played.Id, step.Id, null));
    }

    /// <summary>The adventure <paramref name="id"/> is over: the event that offered it goes on when it was completed and something follows, else ends.</summary>
    public void QuestOver(string id, bool failed)
    {
        if (!Active || Session.Events.Begun.LastOrDefault() is not { Ended: false } progress || progress.Quest != id)
            return;
        if (progress.Imposed)
            Session.Events.ImposedOverAt = Session.Story.Time;
        if (!failed && !progress.Last)
            return;
        progress.Ended = true;
        if (Definition(progress) is { } played)
            foreach (var note in Release(played))
                Log(new ActionApplied(WorldActions.NpcFollow, note));
        Sync();
    }

    /// <summary>The adventure <paramref name="id"/> begins: whoever asked for the hero's help in it goes along.</summary>
    public void QuestBegins(string id, TurnOutputs outputs)
    {
        if (Current is not { Quest: { } quest, Escort: { } escort } || quest != id)
            return;
        var notes = new List<LocalizedText>();
        Follow(escort, notes);
        foreach (var note in notes)
        {
            outputs.Note(note);
            Log(new ActionApplied(WorldActions.NpcFollow, note));
        }
        Sync();
    }
}
