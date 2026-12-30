using Rpg.AI;
using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Engine;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game;

/// <summary>
/// Runs a game: builds the GM prompt from the world state and the story, sends the conversation to the model,
/// validates its structured answer (with a correction loop), applies the actions through the world and the rule system,
/// and asks the player to confirm rolls. The model never changes the state directly.
/// <para>
/// This class is what the applications see: the entry points of a turn, the game in play (character, party, encounter, adventure)
/// kept in step with the save, and what the player may do next. The work is done by its parts (<c>Engine/</c>), each a class with
/// its own state, which know each other through it.
/// </para>
/// </summary>
public sealed class GameEngine
{
    /// <summary>A game with one model for the game master and, optionally, another for the summaries (see <see cref="ModelSet"/>).</summary>
    /// <param name="summarizer">Model used for scene and chapter summaries; defaults to <paramref name="gm"/>.</param>
    public GameEngine(GameSession session, IGameRules rules, ILlmProvider gm, ILlmProvider? summarizer = null, GameEngineOptions? options = null)
        : this(session, rules, new ModelSet(gm, summarizer), options)
    {
    }

    /// <param name="models">The models of the game, by role; asked on each call.</param>
    public GameEngine(GameSession session, IGameRules rules, IModelSet models, GameEngineOptions? options = null)
    {
        if (session.SystemId != rules.SystemId)
            throw new ArgumentException($"Game {session.Id} uses system {session.SystemId}, not {rules.SystemId}.", nameof(rules));
        Session = session;
        Rules = rules;
        Models = models;
        Options = options ?? new GameEngineOptions();
        Random = SeededRandomSource.FromState(session.Random);
        Character = rules.LoadCharacter(session.Character);
        _companions = session.Companions.Select(c => new PartyMember(c.Id, rules.LoadCharacter(c.Character), c.NpcId, c.Tactics)).ToList();
        RefreshParty();
        if (session.Encounter is { } encounter)
        {
            Encounter = PartyRules.LoadEncounter(encounter, Random);
            // Lines produced before the save were already shown.
            Encounter.TakeNewLines();
        }
        if (session.Adventure is { } progress)
        {
            Adventure = (session.Setting?.FindAdventure(progress.AdventureId)
                ?? rules.Adventures.FirstOrDefault(a => a.Id == progress.AdventureId)
                ?? throw new LocalizedException(
                    $"L'aventure « {progress.AdventureId} » de cette partie n'existe plus dans le système {rules.SystemId}.",
                    $"The adventure \"{progress.AdventureId}\" of this game no longer exists in the {rules.SystemId} system."));
            Adventure = SettleReward(Adventure.Bind(SettingOf(Adventure)));
            if (Adventure.FindScene(progress.SceneId) is null)
                throw new InvalidDataException($"Game {session.Id}: unknown scene \"{progress.SceneId}\" in adventure {progress.AdventureId}.");
        }

        Dialogue = new GmDialogue(this);
        Reader = new AnswerReader(this);
        Nets = new AnswerNets(this);
        Judge = new NarrationJudge(this);
        Intents = new IntentReader(this);
        Applier = new AnswerApplier(this);
        Rolls = new RollResolver(this);
        Fights = new EncounterRunner(this);
        Fate = new HeroFate(this);
        Keeper = new StoryKeeper(this);
        Clock = new GameClock(this);
        Journeys = new Journeys(this);
        Director = new AdventureDirector(this);
        Progress = new ForcedProgress(this);
        Detours = new DetourWriter(this);
        Introduction = new IntroductionWriter(this);
        Town = new TownDirector(this);
        Quests = new QuestDirector(this);
        PersonalGoals = new PersonalGoalDirector(this);
        QuestWriter = new QuestWriter(this);
        Battlefields = new BattlefieldWriter(this);
        SoloOracle = new SoloOracle(this);
        Recruits = new Recruits(this);
        Inputs = new InputOffers(this);
        Rewriter = new NarrationRewriter(this);
        MemoryEditor = new MemoryEditor(this);
        OptionSetter = new OptionSetter(this);
        Forces = new WorldForces(this);
        Goals = new GoalDirector(this);
        Threats = new ThreatFamily(this);
        Trading = new TradeFamily(this);
        Events = new StoryEventFamily(this);
        Catalog = new ActionCatalog(this);

        Threats.SyncThreats();
        Trading.PriceShops();
        Catalog.Refresh();
        Director.FurnishScene(atCurrentPlace: false);
        Perceive();
    }

    /// <summary><paramref name="adventure"/> with its reward as negotiated, less what was already paid of it (<see cref="QuestAdvance"/>).</summary>
    internal Adventure SettleReward(Adventure adventure) => QuestAdvance.Settle(adventure, Rules.Trade,
        Session.Quests.Advances.GetValueOrDefault(adventure.Id), Session.Quests.Agreed.GetValueOrDefault(adventure.Id));

    // The parts of the engine.
    internal GmDialogue Dialogue { get; }
    internal AnswerReader Reader { get; }
    internal AnswerNets Nets { get; }
    internal NarrationJudge Judge { get; }
    internal IntentReader Intents { get; }
    internal AnswerApplier Applier { get; }
    internal RollResolver Rolls { get; }
    internal EncounterRunner Fights { get; }
    internal HeroFate Fate { get; }
    internal StoryKeeper Keeper { get; }
    internal GameClock Clock { get; }
    internal Journeys Journeys { get; }
    internal AdventureDirector Director { get; }
    internal ForcedProgress Progress { get; }
    internal DetourWriter Detours { get; }
    internal IntroductionWriter Introduction { get; }
    internal TownDirector Town { get; }
    internal QuestDirector Quests { get; }
    internal PersonalGoalDirector PersonalGoals { get; }
    internal QuestWriter QuestWriter { get; }
    internal BattlefieldWriter Battlefields { get; }
    internal SoloOracle SoloOracle { get; }
    internal Recruits Recruits { get; }
    internal InputOffers Inputs { get; }
    internal NarrationRewriter Rewriter { get; }
    internal MemoryEditor MemoryEditor { get; }
    internal OptionSetter OptionSetter { get; }
    internal WorldForces Forces { get; }
    internal GoalDirector Goals { get; }
    internal ThreatFamily Threats { get; }
    internal TradeFamily Trading { get; }
    internal StoryEventFamily Events { get; }
    internal ActionCatalog Catalog { get; }

    // ---- The game in play

    public GameSession Session { get; }

    /// <summary>The rule system's part of the game.</summary>
    public IGameRules Rules { get; }

    internal IModelSet Models { get; }

    internal GameEngineOptions Options { get; }

    /// <summary>The game's dice: their state is saved with the game.</summary>
    internal SeededRandomSource Random { get; }

    /// <summary>Follows the turns while they are played (streamed narration, outputs as they come). Optional.</summary>
    public IGameObserver? Observer { get; set; }

    public IPlayerCharacter Character { get; }

    /// <summary>The player character's companions (<see cref="GameSession.Companions"/>), dead ones included.</summary>
    public IReadOnlyList<PartyMember> Companions => _companions;

    private readonly List<PartyMember> _companions;

    /// <summary>The hero's party: the hero, their companions and the NPCs following them (rebuilt by <see cref="RefreshParty"/>).</summary>
    public Party Party { get; private set; } = null!;

    /// <summary>The rule system's answers about <see cref="Party"/> (<see cref="IGameRules.Party"/>).</summary>
    public IPartyRules PartyRules { get; private set; } = null!;

    /// <summary>Encounter in progress (a fight): the player's inputs go to <see cref="ActAsync"/>.</summary>
    public IEncounter? Encounter { get; internal set; }

    /// <summary>
    /// The written adventure the game follows (progress in <see cref="GameSession.Adventure"/>); null for free play. In a
    /// campaign, the next adventure replaces it once it is completed.
    /// </summary>
    public Adventure? Adventure { get; internal set; }

    private Language Language => Session.Language;

    private Scene Scene => Session.Story.CurrentScene;

    /// <summary>The GM's actions as the game stands.</summary>
    public IReadOnlyList<GmActionDefinition> Actions => Catalog.Actions;

    /// <summary>The version of the GM's fixed texts of this rule system with these options (<see cref="GmPrompts.Fingerprint(IGameRules, bool, GmQuality)"/>): the same for every game.</summary>
    public string PromptFingerprint => GmPrompts.Fingerprint(Rules, Options.SuggestActions, Options.Quality);

    /// <summary>
    /// The game is over: the player character died and the party cannot bring them back (<see cref="IPartyRules.IsOver"/>). No
    /// more inputs are accepted. A dead hero the party can still bring back leaves the game going (see <see cref="Character"/>.IsDead).
    /// </summary>
    public bool IsOver => PartyRules.IsOver;

    /// <summary>The player is free to act (no pending roll, no encounter, alive): what was left for later is offered then.</summary>
    public bool AwaitsPlayer => Session.PendingRolls.Count == 0 && Encounter is null && !IsOver;

    /// <summary>
    /// Adult content is on (<see cref="GameOptions.Adult"/>, the player attested their majority) and the game master's model is declared
    /// fit for it (<see cref="ILlmProvider.AllowsAdultContent"/>): only then is the GM told it may; the absolute prohibitions
    /// always hold, and the judge checks them in such games.
    /// </summary>
    public bool AdultContentActive => Session.Options.Adult && Models.For(ModelRole.GameMaster).AllowsAdultContent;

    /// <summary>
    /// The world a game without a copied setting (created without the library) resolves its adventure's references in:
    /// the system's world the adventure is written for.
    /// </summary>
    internal ResolvedSetting? WorldOf(string adventureId) =>
        Rules.Adventures.FirstOrDefault(a => a.Id == adventureId)?.World is { } id && Rules.Worlds.FirstOrDefault(w => w.Id == id) is { } world
            ? new ResolvedSetting(world, null)
            : null;

    /// <summary>What <paramref name="adventure"/> refers to: the game's copy of the content; for a quest the engine filled, the places the GM invented too.</summary>
    internal ResolvedSetting? SettingOf(Adventure adventure) =>
        QuestDirector.FrameOf(adventure.Id) is not null ? PlayedWorld.Of(Session) : Session.Setting?.Resolve() ?? WorldOf(adventure.Id);

    // ---- The player's turn

    /// <summary>The GM narrates the opening scene. Only once, on a new game.</summary>
    public async Task<TurnOutcome> StartAsync(CancellationToken cancellationToken = default)
    {
        if (Session.IsStarted)
            throw new InvalidOperationException("The game has already started.");
        var outputs = new TurnOutputs(Observer);
        Events.StartTogether(outputs);
        if (InTown)
        {
            // An open world starts in town: the board drawn again for the party as it starts (companions included).
            Town.DrawBoard();
            Town.AnnounceBoard(outputs);
            TellGm(Town.TownOpening(first: true));
        }
        else
            Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine,
                Adventure is not null ? AdventureActions.Opening(Adventure, Language) : GmPrompts.Opening(Session)));
        Director.SetDeadline(outputs);
        await Introduction.WriteAsync(outputs, cancellationToken);
        if (Character.Origin is { FromOurWorld: true } origin)
            TellGm(SessionZero.IsekaiOpening(Language, Character.Name, origin));
        if (Session.Options.Adult && !AdultContentActive)
            outputs.Warn(SessionZero.AdultModelMissing);
        await Applier.GmStepAsync(outputs, new GmCall(Opening: Opening.NewGame), cancellationToken);
        return Finish(outputs);
    }

    /// <summary>The player acts or speaks; the GM answers.</summary>
    public Task<TurnOutcome> PlayAsync(string text, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("The player's input is empty.", nameof(text));
        ThrowUnlessFree();
        return PlayAsync(text, null, cancellationToken);
    }

    /// <summary>
    /// The player sets out on one of the <see cref="JourneyOffers"/>, from their map: a turn like any other, the GM being told
    /// which travel action to give unless something holds the character back. The engine counts the journey and draws what the
    /// way holds, as for any travel action.
    /// </summary>
    /// <exception cref="LocalizedException">The journey is not offered (any more).</exception>
    public async Task<TurnOutcome> TravelAsync(string offerId, CancellationToken cancellationToken = default)
    {
        ThrowUnlessFree();
        var (input, forGm) = Journeys.Ask(offerId);
        try
        {
            return await PlayAsync(input, forGm, cancellationToken);
        }
        finally
        {
            Journeys.Forget();
        }
    }

    /// <summary>The journeys the player may set out on from their map now: the places they know that a known way leads to, at each pace.</summary>
    public IReadOnlyList<JourneyOffer> JourneyOffers => Journeys.Offers();

    private void ThrowUnlessFree()
    {
        if (Session.PendingRolls.Count > 0)
            throw new InvalidOperationException("Rolls are pending: call RollAsync first.");
        if (Encounter is not null)
            throw new InvalidOperationException("An encounter is in progress: call ActAsync.");
        Fate.ThrowIfOver();
    }

    /// <param name="forGm">What the engine tells the GM of this input, before it; null: nothing.</param>
    private async Task<TurnOutcome> PlayAsync(string text, string? forGm, CancellationToken cancellationToken)
    {
        OpenTurn();
        text = text.Trim();
        Log(new PlayerActed(text));
        if (forGm is not null)
            TellGm(forGm);
        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Player, text));
        // The player acts in the scene: its items are where the character is, if no move put them elsewhere already.
        Director.FurnishScene(atCurrentPlace: true);
        Events.Hear(text);
        var outputs = new TurnOutputs(Observer);
        OracleQuestion? question = Session.Options.Oracle && Oracle.TryParse(text, out var parsed) ? parsed : null;
        bool asked = question is not null;
        if (asked)
            await SoloOracle.AnswerOracleAsync(question!, outputs, cancellationToken);
        var found = !asked && Session.World.CurrentLocation is { } here ? ContinuityChecks.Searched(text, here) : [];
        if (found.Count > 0)
            TellGm(Director.Reveal(found, Language.Pick(
                "En fouillant, le personnage découvre : {0}. Décris cette trouvaille ; il ne l'a pas encore en main (pick_up_item quand le joueur la prend).",
                "Searching, the character finds: {0}. Describe this find; they do not hold it yet (pick_up_item when the player takes it).")));

        await Applier.GmStepAsync(outputs, new GmCall(), cancellationToken);
        if (found.Count > 0)
            outputs.Note(AdventureDirector.FoundNote(found));
        if (await Fate.DiedByActionAsync(outputs, cancellationToken))
            return Finish(outputs);
        await Director.ConcludeLongFinalSceneAsync(outputs, cancellationToken);
        await Director.ContinueCampaignAsync(outputs, cancellationToken);
        return Finish(outputs);
    }

    /// <summary>Rolls every pending roll (the player confirmed), then the GM narrates the outcome.</summary>
    public Task<TurnOutcome> RollAsync(CancellationToken cancellationToken = default) => Rolls.RollAsync(cancellationToken);

    /// <summary>
    /// A command of the player during an encounter, resolved by the rule system without the GM.
    /// When the encounter ends, its report is sent to the GM, who narrates the outcome.
    /// Invalid commands give a warning and change nothing.
    /// </summary>
    public Task<TurnOutcome> ActAsync(string command, CancellationToken cancellationToken = default) => Fights.ActAsync(command, cancellationToken);

    /// <summary>
    /// The player asks the engine to move the story on with one of the <see cref="ProgressOptions"/>: the engine applies it as
    /// if the GM had chosen it (a planned fight starts, the character moves to the next scene and the GM presents it, or the
    /// adventure concludes). Counts as a turn of the player, not as an input of the scene.
    /// </summary>
    /// <exception cref="LocalizedException">The option is not offered (any more).</exception>
    public Task<TurnOutcome> ForceProgressAsync(string optionId, CancellationToken cancellationToken = default) => Progress.ForceProgressAsync(optionId, cancellationToken);

    /// <summary>
    /// Tells the GM's last narration of the scene again (its actions stay applied, nothing is undone): because the player struck it
    /// with the X card (<paramref name="xCard"/>, option <see cref="GameOptions.XCard"/>), or only wants another telling of the same
    /// moment (refused in iron mode).
    /// </summary>
    /// <exception cref="LocalizedException">Option off, iron mode, nothing to rewrite, or not the player's turn.</exception>
    public Task<TurnOutcome> RewriteNarrationAsync(bool xCard, CancellationToken cancellationToken = default) => Rewriter.RewriteNarrationAsync(xCard, cancellationToken);

    /// <summary>
    /// The player answers the character's pending choices (<see cref="IPlayerCharacter.PendingChoices"/>, e.g. after gaining
    /// a level). No GM call: the character changes and the new state is saved with the game. Invalid answers throw
    /// <see cref="LocalizedException"/> and change nothing.
    /// </summary>
    public TurnOutcome Choose(IReadOnlyList<IReadOnlyList<string>> answers)
    {
        Fate.ThrowIfOver();
        var choices = Character.PendingChoices
            ?? throw new LocalizedException("Aucun choix à faire pour ce personnage.", "This character has no choice to make.");
        if (choices.Optional && Encounter is not null)
            throw new LocalizedException("Pas pendant une rencontre.", "Not during an encounter.");
        var note = choices.Apply(answers);
        Sync();
        Log(new ChoicesMade([.. answers.Select(a => (IReadOnlyList<string>)[.. a])], note));
        var outputs = new TurnOutputs(Observer);
        outputs.Note(note);
        return Finish(outputs);
    }

    /// <summary>
    /// A command of the player on their character (<see cref="IPlayerCharacter.Command(string, IRandomSource)"/>: equip an item…), outside
    /// encounters (their commands go through <see cref="ActAsync"/>). No GM call: the character changes and is saved with
    /// the game; the GM sees it on the sheet. Invalid commands throw <see cref="LocalizedException"/> and change nothing.
    /// </summary>
    public TurnOutcome CharacterCommand(string command)
    {
        Fate.ThrowIfOver();
        if (Encounter is not null)
            throw new LocalizedException("Pendant une rencontre, les commandes passent par la rencontre.", "During an encounter, commands go through the encounter.");
        command = command.Trim();
        var note = Character.Command(command, Random);
        Sync();
        Log(new CharacterCommanded(command, note));
        var outputs = new TurnOutputs(Observer);
        outputs.Note(note);
        return Finish(outputs);
    }

    /// <summary>
    /// Before the opening, for a game that starts further on (a bench case at a higher level…): rule-system actions applied to
    /// the hero as if the GM had emitted them (the SRD's award_xp), each logged as a character command so the player and the
    /// judge see it. Only actions applied at once: one needing a roll or a fight is refused, like an invalid one.
    /// </summary>
    /// <exception cref="LocalizedException">An action is invalid or not applied at once; the actions before it stay applied.</exception>
    public void Prepare(IReadOnlyList<GmAction> actions)
    {
        if (Session.IsStarted)
            throw new InvalidOperationException("The game has already started.");
        foreach (var action in actions)
        {
            if (Character.Validate(action) is { } error)
                throw new LocalizedException(LocalizedText.Create(l => $"{action.Type} : {error[l]}"));
            if (Character.Apply(action) is not GmActionApplied applied)
                throw new LocalizedException($"{action.Type} : cette action ne s'applique pas d'emblée (jet ou combat).",
                    $"{action.Type}: this action is not applied at once (roll or fight).");
            Sync();
            Log(new CharacterCommanded(PrepareCommand, applied.Note));
        }
    }

    /// <summary>The command logged for an action of <see cref="Prepare"/>.</summary>
    public const string PrepareCommand = "@setup";

    /// <summary>
    /// Changes how a companion fights (a preset of <see cref="IGameRules.CompanionTactics"/> or the system's own format):
    /// no GM call; a fight going on keeps the tactics it started with.
    /// </summary>
    public void SetCompanionTactics(string companionId, string tactics)
    {
        int index = _companions.FindIndex(c => c.Id == companionId);
        if (index < 0)
            throw new LocalizedException($"Compagnon inconnu : « {companionId} ».", $"Unknown companion: \"{companionId}\".");
        if (Rules.ValidateTactics(tactics) is { } error)
            throw new LocalizedException(error);
        _companions[index] = _companions[index] with { Tactics = tactics };
        Session.Companions.First(c => c.Id == companionId).Tactics = tactics;
        RefreshParty();
    }

    /// <summary>
    /// Sets an option of the game (<paramref name="value"/>: "on"/"off" for a toggle — also true/false, oui/non —, a choice's id,
    /// a text), no GM call. Logged and shown when it changes; the same value again changes nothing. Returns what the player sees
    /// (empty when nothing changed).
    /// </summary>
    /// <param name="attested">The player attested what the option asks (<see cref="GameOptionDefinition.RequiresAttestation"/>).</param>
    /// <exception cref="LocalizedException">Unknown option or value, a missing attestation, or a one-way option turned off.</exception>
    public LocalizedText SetOption(string id, string value, bool attested = false) => OptionSetter.SetOption(id, value, attested);

    /// <summary>Turns a toggle on or off (<see cref="SetOption(string, string, bool)"/>).</summary>
    public LocalizedText SetOption(string id, bool enabled, bool attested = false) => SetOption(id, enabled ? GameOptions.On : GameOptions.Off, attested);

    /// <summary>What the GM remembers, in a stable order: facts, notes, then the story from the chronicle to the latest scene.</summary>
    /// <exception cref="LocalizedException">The option (<see cref="GameOptions.MemoryEditing"/>) is off.</exception>
    public IReadOnlyList<MemoryEntry> Memory() => MemoryEditor.Memory();

    /// <summary>
    /// Corrects what the GM remembers: <paramref name="text"/> replaces the entry <paramref name="id"/> (<see cref="Memory"/>);
    /// empty, a fact or a note is forgotten (a summary must keep a text). Logged and shown; the GM takes it as the truth.
    /// </summary>
    /// <exception cref="LocalizedException">Option off, unknown entry, empty summary, or text too long.</exception>
    public LocalizedText CorrectMemory(string id, string? text) => MemoryEditor.CorrectMemory(id, text);

    // ---- What the player may do next

    /// <summary>Player inputs since the current adventure scene started (forced progress is offered past <see cref="AdventureActions.ForcedProgressAfter"/>).</summary>
    public int SceneInputs => Director.AdventureSceneInputs();

    /// <summary>
    /// What the engine offers the player once the current adventure scene has lasted <see cref="AdventureActions.ForcedProgressAfter"/>
    /// inputs: its planned fights not fought yet, its exits (whatever their condition), or the conclusion in the final scene; in
    /// town, the <see cref="TownChoices"/>. Empty otherwise, and while the player may not act freely (rolls, encounter, game over).
    /// </summary>
    public IReadOnlyList<ProgressOption> ProgressOptions => Progress.ProgressOptions;

    /// <summary>The character is in the town of an open-world campaign, between two adventures (no adventure followed).</summary>
    public bool InTown => Town.InTown;

    /// <summary>
    /// What the player may take next while <see cref="InTown"/>: the next floor of the dungeon first when the hero has its level,
    /// then the quests of the board, then the floor when it is above the hero's level. Empty outside the town.
    /// </summary>
    public IReadOnlyList<TownChoice> TownChoices => Town.TownChoices;

    /// <summary>Values of the "scene" field in town: staying, then the title of each choice.</summary>
    public IReadOnlyList<string> TownSceneChoices => Town.TownSceneChoices;

    /// <summary>Player inputs since the character came back to town (or since the game started there).</summary>
    public int TownInputs => Town.TownInputs;

    /// <summary>
    /// The open world is done: its final goal is settled and the epilogue told, or without one the last floor of the dungeon is
    /// delved, and the character is back in town (the game goes on in town, with the quests left). False outside an open world.
    /// </summary>
    public bool OpenWorldDone => Town.OpenWorldDone;

    /// <summary>The quests written in advance the character may take where they are, in a free game (no adventure followed); empty otherwise.</summary>
    public IReadOnlyList<Adventure> QuestOffers => Quests.Offers;

    /// <summary>
    /// In a free game, the player sets their character a goal of their own (<see cref="Quests.PersonalGoal"/>), or says what to change in
    /// the one they were shown: the author model writes its brief, then <see cref="PersonalGoal"/> waits for their answer, one of the
    /// <see cref="ProgressOptions"/>. The GM is not called.
    /// </summary>
    /// <exception cref="LocalizedException">No goal can be set now (<see cref="MaySetGoal"/>).</exception>
    public Task<TurnOutcome> SetGoalAsync(string text, CancellationToken cancellationToken = default) => PersonalGoals.SetAsync(text, cancellationToken);

    /// <summary>The <see cref="ProgressOptions"/> that answer <see cref="PersonalGoal"/>.</summary>
    public const string ConfirmGoal = PersonalGoalDirector.ConfirmOption, DropGoal = PersonalGoalDirector.DropOption;

    /// <summary>Longest goal or correction the player may write (characters).</summary>
    public const int LongestGoal = PersonalGoalDirector.LongestText;

    /// <summary><see cref="SetGoalAsync"/> is possible now.</summary>
    public bool MaySetGoal => PersonalGoals.MaySet;

    /// <summary>The brief of the goal the player is to confirm, correct or drop; null when none waits.</summary>
    public Rpg.Game.Quests.QuestBrief? PersonalGoal => PersonalGoals.Pending;

    /// <summary>Quests of a free game completed so far.</summary>
    public int QuestsCompleted => Session.Quests.Taken.Count(Session.CompletedAdventures.Contains);

    /// <summary>The merchants the character can trade with now: alive, not hostile, here or with them, keeping a shop.</summary>
    public IReadOnlyList<Npc> MerchantsHere() => Trading.MerchantsHere();

    /// <summary>Whether the last narration may be told again now: a narration in the current scene, the player's turn, not in iron mode.</summary>
    public bool CanRewriteNarration => Rewriter.CanRewriteNarration;

    /// <summary>Whether the X card may strike the last narration now (option <see cref="GameOptions.XCard"/>, even in iron mode).</summary>
    public bool CanStrikeNarration => Rewriter.CanStrikeNarration;

    /// <summary>
    /// The model declined to answer this input (<see cref="LlmFailure.Refused"/>): remember it so that it is never
    /// offered again, here and in the games to come, since the same model declines the same text again. Called on a game
    /// freshly loaded from its save — the failed turn itself changed nothing — and the caller saves afterwards.
    /// </summary>
    public void RecordRefusedInput(string text) => Inputs.RecordRefusedInput(text);

    /// <summary>The model declined this input before: offering it again would only fail again.</summary>
    public bool IsRefusedInput(string text) => Inputs.IsRefusedInput(text);

    // ---- Keeping the game in play and its save in step

    /// <summary>A new turn of the player begins: what was offered before it is no longer.</summary>
    /// <param name="outOfStory">The GM does not answer: what they offered last still stands.</param>
    internal void OpenTurn(bool outOfStory = false)
    {
        Session.Turn++;
        if (!outOfStory)
            Inputs.Close();
    }

    /// <summary>The turn's outcome, once what the rules have to tell and what the player may do next are known.</summary>
    internal TurnOutcome Finish(TurnOutputs outputs)
    {
        Events.Settle(outputs);
        Keeper.TraceScene();
        // What the rules have to tell the player themselves; a fight in progress keeps its news for its end.
        if (Encounter is null && !IsOver && PartyRules.TakeNews() is var news && news != LocalizedText.Empty)
        {
            Log(new NewsTold(news));
            outputs.Note(news);
            Sync();
        }
        if (Encounter is null && !IsOver)
            Forces.WatchStates(outputs);
        Quests.Refresh(outputs);
        Inputs.Complete(outputs);
        return new(outputs, [.. Session.PendingRolls], Encounter is not null, AwaitsPlayer ? [.. Session.Remaining] : [],
            AwaitsPlayer ? [.. Session.Suggestions] : []);
    }

    /// <summary>An engine message of the current scene's transcript: what the GM is told, at its next answer.</summary>
    internal void TellGm(string text) => Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, text));

    internal void Log(GameEvent gameEvent) => Session.Log.Add(gameEvent with { Turn = Session.Turn, Time = Session.Story.Time });

    /// <summary>
    /// Builds the party again from the companions and the world's followers (alive, following, not companions), and has the
    /// rule system answer for it: after loading, and whenever the state is synchronized (an NPC may have joined or left).
    /// </summary>
    internal void RefreshParty()
    {
        var followers = Session.World.Party.Where(n => !n.Companion).Select(n => new Follower(n));
        Party = new Party(Character, _companions, followers);
        PartyRules = Rules.Party(Party);
        PartyRules.Configure(Session.Options);
        PartyRules.Survey([.. Session.World.Locations.Where(l => l.Rules is not null).Select(l => new RuledPlace(l.Id, l.Name, l.Rules!.Value))]);
    }

    /// <summary>A companion joins, in play and in the save. The party is built again once their NPC is one (<see cref="RefreshParty"/>).</summary>
    internal void AddCompanion(string id, IPlayerCharacter character, string npcId)
    {
        Session.Party.Add(new MemberState { Id = id, NpcId = npcId, Character = character.Save() });
        _companions.Add(new PartyMember(id, character, npcId));
    }

    /// <summary>A companion leaves, in play and in the save (then <see cref="RefreshParty"/>).</summary>
    internal void RemoveCompanion(string id)
    {
        _companions.RemoveAll(c => c.Id == id);
        Session.Party.RemoveAll(m => m.Id == id);
    }

    /// <summary>
    /// A creature summoned to follow the party (<see cref="GmActionApplied.Summons"/>): an NPC following the hero with its creature,
    /// here and met; the one summoned before by the same key is gone.
    /// </summary>
    internal void Summon(SummonedFollower summoned)
    {
        var world = Session.World;
        var source = "summon:" + summoned.Key;
        foreach (var previous in world.Npcs.Where(n => n.SourceId == source && n.Status == NpcStatus.Alive))
        {
            previous.Status = NpcStatus.Missing;
            previous.Following = false;
            previous.Light = null;
        }
        world.Npcs.Add(new Npc
        {
            Id = WorldState.NewId(summoned.Name[Language], world.Npcs.Select(n => n.Id)),
            Name = summoned.Name[Language],
            Description = summoned.Description[Language],
            Attitude = NpcAttitude.Friendly,
            Following = true,
            Met = true,
            LocationId = world.CurrentLocationId,
            Creature = summoned.Creature,
            SourceId = source,
        });
        RefreshParty();
    }

    /// <summary>
    /// The light where the character is: the current adventure scene's own light (<see cref="AdventureScene.Light"/>) until it
    /// is given to the place reached in the scene, else the current place's (bright when no place is set).
    /// </summary>
    public LightLevel CurrentLight =>
        Adventure is not null && Session.Adventure is { Completed: false } progress && progress.LitScene != progress.SceneId
            && Adventure.FindScene(progress.SceneId)?.Light is { } sceneLight
            ? sceneLight
            : Session.World.CurrentLocation is { } place ? UnderTheSky(place) ? LightLevels.Darker(place.Light, Rules.AmbientLight(Session.Story.Time)) : place.Light
            : LightLevel.Bright;

    /// <summary>A place whose own terrain is outdoors: the hour of the day lights it (<see cref="IGameRules.AmbientLight"/>).</summary>
    private bool UnderTheSky(Location place) => place.Terrain is { } terrain && Rules.Terrains.FirstOrDefault(t => t.Id == terrain) is { Outdoors: true };

    /// <summary>Tells the party where it is and how lit it is (<see cref="IPartyRules.Perceive"/>).</summary>
    internal LocalizedText Perceive()
    {
        var light = CurrentLight;
        bool sunlight = light == LightLevel.Bright && Session.World.CurrentLocation is { } place && UnderTheSky(place)
            && Rules.AmbientLight(Session.Story.Time) == LightLevel.Bright;
        var land = Session.World.TerrainOf(Session.World.CurrentLocation);
        var surroundings = new Surroundings(Session.World.CurrentLocationId, light, sunlight, Session.Story.Time, land,
            Session.World.AreaOf(Session.World.CurrentLocation)?.Id, Session.World.CurrentLocation?.Kind ?? default);
        Session.World.CurrentLight = surroundings.Light;
        Session.World.CurrentTerrain = Rules.Terrains.FirstOrDefault(t => t.Id == land);
        return PartyRules.Perceive(surroundings);
    }

    /// <summary>Copies the mutable runtime state (character, dice) back into the session before it is saved.</summary>
    internal void Sync()
    {
        RefreshParty();
        Perceive();
        Session.Character = Character.Save();
        SyncCompanions();
        Session.Encounter = Encounter?.Save();
        Session.Random = Random.GetState();
    }

    /// <summary>
    /// Saves the companions and keeps their NPCs up to date: summary (hit points…), and death when the rules killed them (the
    /// NPC dies and leaves the party; the GM learns it from the encounter's report), and life again when the rules brought them back.
    /// </summary>
    private void SyncCompanions()
    {
        foreach (var companion in Companions)
        {
            var state = Session.Companions.First(c => c.Id == companion.Id);
            state.Character = companion.Character.Save();
            if (Session.World.Npcs.FirstOrDefault(n => n.Id == state.NpcId) is not { } npc)
                continue;
            npc.Description = companion.Character.Summary[Language];
            if (companion.Character.IsDead && npc.Status == NpcStatus.Alive)
            {
                npc.Status = NpcStatus.Dead;
                npc.Following = false;
            }
            // Brought back to life (reversible death): the companion lives and follows again.
            else if (!companion.Character.IsDead && npc.Status == NpcStatus.Dead)
            {
                npc.Status = NpcStatus.Alive;
                npc.Following = true;
            }
        }
    }
}
