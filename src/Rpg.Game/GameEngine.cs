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

public enum GameOutputKind
{
    /// <summary>The GM's narration (written in the game's language).</summary>
    Narration,
    /// <summary>An effect applied by the engine (item gained, new place…).</summary>
    Note,
    /// <summary>A resolved roll, with dice and modifiers.</summary>
    Roll,
    /// <summary>Something went wrong but the game goes on (rejected action, GM answer not understood…).</summary>
    Warning,
    /// <summary>What happens in an encounter (attacks, damage…), resolved by the rule system.</summary>
    Encounter,
    /// <summary>The player's own input (only in <see cref="GameHistory"/>: the engine never outputs it).</summary>
    Player,
}

public sealed record GameOutput(GameOutputKind Kind, LocalizedText Text);

/// <summary>
/// What happened during one engine call. When <see cref="PendingRolls"/> is not empty, the player must confirm the rolls
/// (<see cref="GameEngine.RollAsync"/>) before acting again; when <see cref="InEncounter"/>, the player's inputs are
/// encounter commands (<see cref="GameEngine.ActAsync"/>).
/// </summary>
/// <param name="Remaining">What the GM left for later in the player's input, to offer again (empty while rolls are pending,
/// during an encounter or once the game is over).</param>
/// <param name="Suggestions">Short actions the GM suggests to the player (<see cref="GameEngineOptions.SuggestActions"/>), not
/// repeating <paramref name="Remaining"/>; empty when the player may not act freely.</param>
public sealed record TurnOutcome(IReadOnlyList<GameOutput> Outputs, IReadOnlyList<PendingRoll> PendingRolls, bool InEncounter = false,
    IReadOnlyList<string>? Remaining = null, IReadOnlyList<string>? Suggestions = null)
{
    /// <summary>What the player may pick next: what was left for later first, then the GM's suggestions.</summary>
    public IReadOnlyList<string> Choices => [.. Remaining ?? [], .. Suggestions ?? []];
}

public sealed record GameEngineOptions
{
    /// <summary>Correction attempts after an invalid GM answer, before falling back.</summary>
    public int MaxCorrections { get; init; } = 2;
    /// <summary>A scene is closed and summarized automatically past this many transcript entries.</summary>
    public int MaxSceneEntries { get; init; } = 40;
    /// <summary>Consecutive GM answers the engine may request without player input (actions needing a follow-up).</summary>
    public int MaxFollowUps { get; init; } = 2;
    public double GmTemperature { get; init; } = 0.8;
    public int GmMaxTokens { get; init; } = 2048;
    public double SummaryTemperature { get; init; } = 0.3;
    public int SummaryMaxTokens { get; init; } = 600;
    /// <summary>
    /// The GM narrates the decisive moments of an encounter (<see cref="EncounterLine.Highlight"/>) while it goes on,
    /// in a short answer without actions. One more model call per player command with a decisive moment.
    /// When false, only the outcome is narrated.
    /// </summary>
    public bool NarrateEncounterHighlights { get; init; } = true;
    /// <summary>
    /// The GM's answers end with 2 or 3 short actions the player could take next ("suggestions" field), offered as shortcuts.
    /// Costs a few output tokens per answer.
    /// </summary>
    public bool SuggestActions { get; init; } = true;
    /// <summary>
    /// When the character leaves a written adventure scene with planned rewards, a short extra call has the GM apply the
    /// rewards earned there and forgotten (small models narrate a success without its XP). Off by default: Qwen3-14B
    /// granted more unearned rewards this way than forgotten ones (2026-11-06 campaign test).
    /// </summary>
    public bool CheckSceneRewards { get; init; }
    /// <summary>
    /// Read-only MCP servers over the game's world (e.g. <c>rpg mcp world &lt;game&gt;</c>) offered to the GM when its provider
    /// supports tools (Claude Code); the GM prompt then tells it how to use them. Empty: none.
    /// </summary>
    public IReadOnlyList<McpServerSpec> WorldTools { get; init; } = [];
    /// <summary>
    /// During a written adventure, the "scene" field also offers "out of the frame": when the player heads somewhere the
    /// adventure did not plan, the author model (<see cref="ModelRole.Author"/>) writes a scene for it
    /// (<see cref="Settings.SceneGenerator"/>), added to the game's copy of the adventure with its way back. On by default
    /// (one more, longer call when the player leaves the frame; tried per model with the bench's <c>offscript-*</c> cases).
    /// </summary>
    public bool GenerateScenes { get; init; } = true;
    /// <summary>Scenes written that way per adventure, at most.</summary>
    public int MaxGeneratedScenes { get; init; } = 3;
    /// <summary>
    /// How much the engine asks of the GM model (<see cref="GmQuality"/>): low by default (the small local models), medium for
    /// hosted ones (<see cref="GmQualities.Default"/>).
    /// </summary>
    public GmQuality Quality { get; init; } = GmQuality.Low;
    /// <summary>
    /// Tokens the GM model's context holds: its prompt is kept within it (<see cref="PromptBudget"/>). Null: asked of the model
    /// (<see cref="ILlmProvider.ContextTokensAsync"/>: set in its options, or found on LM Studio), else unknown.
    /// </summary>
    public int? ContextTokens { get; init; }
}

/// <summary>
/// Runs a game: builds the GM prompt from the world state and the story, sends the conversation to the model,
/// validates its structured answer (with a correction loop), applies the actions through the world and the rule system,
/// and asks the player to confirm rolls. The model never changes the state directly.
/// </summary>
public sealed partial class GameEngine
{
    private readonly IGameRules _rules;
    private readonly IModelSet _models;
    private readonly GameEngineOptions _options;
    private readonly SeededRandomSource _random;
    private IReadOnlyList<GmActionDefinition> _actions;
    private readonly IReadOnlyList<GmDecision> _decisions;
    /// <summary>The system's travel paces (<see cref="IGameRules.TravelPaces"/>), the first being the default.</summary>
    private readonly IReadOnlyList<TravelPace> _paces;
    /// <summary>Action types the adventure uses for its planned checks and fights (e.g. request_check, start_combat).</summary>
    private IReadOnlySet<string> _plannedTypes;
    private LlmJsonSchema _schema;
    /// <summary>A GM answer set <see cref="GameSession.Remaining"/> during this call: shown once the turn hands over to the player.</summary>
    private bool _remainingChanged;
    /// <summary>The engine asks the GM for the rewards of the adventure it is concluding: the final scene's planned rewards are offered.</summary>
    private bool _concluding;
    /// <summary>While the GM narrates roll results: the scene change it asked for along with the rolls, applied afterwards.</summary>
    private AdventureScene? _pendingScene;
    /// <summary>The GM is asked for an opening (a new game, the campaign's next adventure): its answer carries the opening conditions.</summary>
    private Opening _opening;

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
        _rules = rules;
        _models = models;
        _options = options ?? new GameEngineOptions();
        _random = SeededRandomSource.FromState(session.Random);
        Character = rules.LoadCharacter(session.Character);
        _companions = session.Companions.Select(c => new PartyMember(c.Id, rules.LoadCharacter(c.Character), c.NpcId, c.Tactics)).ToList();
        RefreshParty();
        if (session.Encounter is { } encounter)
        {
            Encounter = PartyRules.LoadEncounter(encounter, _random);
            // Lines produced before the save were already shown.
            Encounter.TakeNewLines();
        }
        if (session.Adventure is { } progress)
        {
            Adventure = (session.Setting?.FindAdventure(progress.AdventureId)
                ?? rules.Adventures.FirstOrDefault(a => a.Id == progress.AdventureId)
                ?? throw new LocalizedException(
                    $"L'aventure « {progress.AdventureId} » de cette partie n'existe plus dans le système {rules.SystemId}.",
                    $"The adventure \"{progress.AdventureId}\" of this game no longer exists in the {rules.SystemId} system."))
                .Bind(session.Setting?.Resolve() ?? WorldOf(progress.AdventureId));
            if (Adventure.FindScene(progress.SceneId) is null)
                throw new InvalidDataException($"Game {session.Id}: unknown scene \"{progress.SceneId}\" in adventure {progress.AdventureId}.");
        }
        _paces = [.. rules.TravelPaces.Count > 0 ? rules.TravelPaces : [TravelPace.Normal], .. PartyRules.TravelPaces];
        SyncThreats();
        PriceShops();
        _context = CatalogContext();
        _actions = BuildActions();
        var types = _actions.Select(a => a.Type).ToList();
        if (types.Distinct(StringComparer.Ordinal).Count() != types.Count)
            throw new InvalidOperationException($"Duplicate GM action types in system {rules.SystemId}.");
        _decisions = rules.Decisions(session.Language);
        _plannedTypes = PlannedTypes(Adventure);
        if (_decisions.Select(d => d.Name).Distinct(StringComparer.Ordinal).Count() != _decisions.Count
            || _decisions.Any(d => GmResponse.ReservedNames.Contains(d.Name)))
            throw new InvalidOperationException($"Duplicate or reserved decision field names in system {rules.SystemId}.");
        _schema = GmResponse.Schema(_actions, decisions: _decisions, suggestions: _options.SuggestActions, rolls: GmResponse.RollChoices(Language));
        FurnishScene(atCurrentPlace: false);
        Perceive();
    }

    /// <summary>
    /// The GM's actions: the world's and the system's (with "by" in a game with companions), then the engine's about the party.
    /// Built again when a companion joins (<see cref="RecruitCompanion"/>).
    /// </summary>
    private IReadOnlyList<GmActionDefinition> BuildActions() =>
        [.. WorldActions.Definitions(Session.Language, _paces, _rules.Terrains).Select(WithFightRole).Select(WithActor), .. _rules.Actions(Session.Language, _context).Select(WithActor),
            .. PartyActions(), .. ThreatActions(), .. TradeActions()];

    /// <summary>What the system's catalog is narrowed to now (<see cref="GmContext"/>): the party's levels, the creatures the content in play names.</summary>
    private GmContext _context;

    private GmContext CatalogContext()
    {
        var creatures = new HashSet<string>(StringComparer.Ordinal);
        foreach (var npc in Session.World.Npcs)
            if (npc.Creature is { } creature)
                creatures.Add(creature);
        if (Adventure is { } adventure)
        {
            foreach (var foe in adventure.Scenes.SelectMany(s => s.Encounters).SelectMany(e => e.Foes))
                creatures.Add(foe.Creature);
            foreach (var npc in adventure.Npcs)
                if (npc.Creature is { } creature)
                    creatures.Add(creature);
        }
        return new GmContext([.. Party.Living.Select(m => m.Character.Level ?? 1)], creatures) { Isekai = Session.Options.Isekai };
    }

    /// <summary>
    /// The GM's actions and schema built again when the catalog's context changed (a level gained, an adventure begun) or a
    /// merchant came or went (<see cref="TradeOffered"/>, <see cref="ServicesOffered"/>).
    /// </summary>
    private void RefreshCatalog()
    {
        LabelShops();
        var context = CatalogContext();
        if (context.SameAs(_context) && TradeOffered == _tradeInCatalog && ServicesOffered == _servicesInCatalog)
            return;
        _context = context;
        _actions = BuildActions();
        _schema = GmResponse.Schema(_actions, decisions: _decisions, suggestions: _options.SuggestActions, rolls: GmResponse.RollChoices(Language));
    }

    /// <summary>
    /// The world a game without a copied setting (created without the library) resolves its adventure's references in:
    /// the system's world the adventure is written for.
    /// </summary>
    private Settings.ResolvedSetting? WorldOf(string adventureId) =>
        _rules.Adventures.FirstOrDefault(a => a.Id == adventureId)?.World is { } id && _rules.Worlds.FirstOrDefault(w => w.Id == id) is { } world
            ? new Settings.ResolvedSetting(world, null)
            : null;

    /// <summary>Action types the adventure uses for its planned checks and fights.</summary>
    private IReadOnlySet<string> PlannedTypes(Adventure? adventure) => adventure is null ? new HashSet<string>() : adventure.Scenes
        .SelectMany(s => s.Checks.Select(c => c.Roll is { } roll && roll.TryGetProperty("type", out var type) ? type.GetString() : null)
            .Concat(s.Encounters.SelectMany(e => e.Foes).Select(f => _rules.FoeAction(f, Language, AdventureActions.NpcName(adventure, f, Language))?.Type)))
        .OfType<string>()
        .ToHashSet(StringComparer.Ordinal);

    public GameSession Session { get; }

    public IPlayerCharacter Character { get; }

    /// <summary>The rule system's part of the game.</summary>
    public IGameRules Rules => _rules;

    /// <summary>The player character's companions (<see cref="GameSession.Companions"/>), dead ones included.</summary>
    public IReadOnlyList<PartyMember> Companions => _companions;

    private readonly List<PartyMember> _companions;

    /// <summary>The hero's party: the hero, their companions and the NPCs following them (rebuilt by <see cref="RefreshParty"/>).</summary>
    public Party Party { get; private set; } = null!;

    /// <summary>The rule system's answers about <see cref="Party"/> (<see cref="IGameRules.Party"/>).</summary>
    public IPartyRules PartyRules { get; private set; } = null!;

    /// <summary>
    /// Builds the party again from the companions and the world's followers (alive, following, not companions), and has the
    /// rule system answer for it: after loading, and whenever the state is synchronized (an NPC may have joined or left).
    /// </summary>
    private void RefreshParty()
    {
        var followers = Session.World.Party.Where(n => !n.Companion).Select(n => new Follower(n));
        Party = new Party(Character, _companions, followers);
        PartyRules = _rules.Party(Party);
        PartyRules.Configure(Session.Options);
        PartyRules.Survey([.. Session.World.Locations.Where(l => l.Rules is not null).Select(l => new RuledPlace(l.Id, l.Name, l.Rules!.Value))]);
    }

    /// <summary>
    /// Changes how a companion fights (a preset of <see cref="IGameRules.CompanionTactics"/> or the system's own format):
    /// no GM call; a fight going on keeps the tactics it started with.
    /// </summary>
    public void SetCompanionTactics(string companionId, string tactics)
    {
        int index = _companions.FindIndex(c => c.Id == companionId);
        if (index < 0)
            throw new LocalizedException($"Compagnon inconnu : « {companionId} ».", $"Unknown companion: \"{companionId}\".");
        if (_rules.ValidateTactics(tactics) is { } error)
            throw new LocalizedException(error);
        _companions[index] = _companions[index] with { Tactics = tactics };
        Session.Companions.First(c => c.Id == companionId).Tactics = tactics;
        RefreshParty();
    }

    /// <summary>Encounter in progress (a fight): the player's inputs go to <see cref="ActAsync"/>.</summary>
    public IEncounter? Encounter { get; private set; }

    public IReadOnlyList<GmActionDefinition> Actions => _actions;

    /// <summary>The version of the GM's fixed texts of this rule system with these options (<see cref="GmPrompts.Fingerprint(IGameRules, bool, GmQuality)"/>): the same for every game.</summary>
    public string PromptFingerprint => GmPrompts.Fingerprint(_rules, _options.SuggestActions, _options.Quality);

    /// <summary>
    /// The written adventure the game follows (progress in <see cref="GameSession.Adventure"/>); null for free play. In a
    /// campaign, the next adventure replaces it once it is completed.
    /// </summary>
    public Adventure? Adventure { get; private set; }

    /// <summary>
    /// The game is over: the player character died and the party cannot bring them back (<see cref="IPartyRules.IsOver"/>). No
    /// more inputs are accepted. A dead hero the party can still bring back leaves the game going (see <see cref="Character"/>.IsDead).
    /// </summary>
    public bool IsOver => PartyRules.IsOver;

    /// <summary>Follows the turns while they are played (streamed narration, outputs as they come). Optional.</summary>
    public IGameObserver? Observer { get; set; }

    private Language Language => Session.Language;

    private Scene Scene => Session.Story.CurrentScene;

    /// <summary>The GM narrates the opening scene. Only once, on a new game.</summary>
    public async Task<TurnOutcome> StartAsync(CancellationToken cancellationToken = default)
    {
        if (Session.IsStarted)
            throw new InvalidOperationException("The game has already started.");
        var outputs = new TurnOutputs(Observer);
        if (InTown)
        {
            // An open world starts in town: the board drawn again for the party as it starts (companions included).
            DrawBoard();
            AnnounceBoard(outputs);
            Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, TownOpening(first: true)));
        }
        else
            Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine,
                Adventure is not null ? AdventureActions.Opening(Adventure, Language) : GmPrompts.Opening(Session)));
        if (Session.Options.Isekai)
            Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, SessionZero.IsekaiOpening(Language, Character.Name)));
        if (Session.Options.Adult && !AdultContentActive)
            outputs.Add(new GameOutput(GameOutputKind.Warning, AdultModelMissing));
        await OpeningStepAsync(outputs, Opening.NewGame, cancellationToken);
        return Finish(outputs);
    }

    /// <summary>The player acts or speaks; the GM answers.</summary>
    public async Task<TurnOutcome> PlayAsync(string text, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("The player's input is empty.", nameof(text));
        if (Session.PendingRolls.Count > 0)
            throw new InvalidOperationException("Rolls are pending: call RollAsync first.");
        if (Encounter is not null)
            throw new InvalidOperationException("An encounter is in progress: call ActAsync.");
        ThrowIfOver();

        Session.Turn++;
        text = text.Trim();
        Session.Remaining.Clear();
        _previousSuggestions = [.. Session.Suggestions];
        Session.Suggestions.Clear();
        Log(new PlayerActed(text));
        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Player, text));
        // The player acts in the scene: its items are where the character is, if no move put them elsewhere already.
        FurnishScene(atCurrentPlace: true);
        var outputs = new TurnOutputs(Observer);
        OracleQuestion? question = Session.Options.Oracle && Oracle.TryParse(text, out var parsed) ? parsed : null;
        bool asked = question is not null;
        if (asked)
            await AnswerOracleAsync(question!, outputs, cancellationToken);
        var found = !asked && Session.World.CurrentLocation is { } here ? ContinuityChecks.Searched(text, here) : [];
        if (found.Count > 0)
            Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, Reveal(found, Language.Pick(
                "En fouillant, le personnage découvre : {0}. Décris cette trouvaille ; il ne l'a pas encore en main (pick_up_item quand le joueur la prend).",
                "Searching, the character finds: {0}. Describe this find; they do not hold it yet (pick_up_item when the player takes it)."))));

        await GmStepAsync(outputs, 0, cancellationToken);
        if (found.Count > 0)
            outputs.Add(new GameOutput(GameOutputKind.Note, FoundNote(found)));
        if (await DiedByActionAsync(outputs, cancellationToken))
            return Finish(outputs);
        await ConcludeLongFinalSceneAsync(outputs, cancellationToken);
        await ContinueCampaignAsync(outputs, cancellationToken);
        return Finish(outputs);
    }

    /// <summary>Rolls every pending roll (the player confirmed), then the GM narrates the outcome.</summary>
    public async Task<TurnOutcome> RollAsync(CancellationToken cancellationToken = default)
    {
        if (Session.PendingRolls.Count == 0)
            throw new InvalidOperationException("No pending roll.");
        ThrowIfOver();

        var outputs = new TurnOutputs(Observer);
        // Rolls resolved before one was held for the player's choice come first.
        var reports = new List<string>(Session.HeldReports);
        Session.HeldReports.Clear();
        var sceneId = Session.Adventure?.SceneId;
        var pendingScene = Session.Adventure?.PendingScene is { } id ? Adventure?.FindScene(id) : null;
        if (Session.Adventure is not null)
            Session.Adventure.PendingScene = null;
        _pendingScene = pendingScene;
        for (int index = 0; index < Session.PendingRolls.Count; index++)
        {
            var pending = Session.PendingRolls[index];
            var companion = Party.ActorOf(pending.Action).Member is { IsHero: false } member ? member : null;
            var actor = companion?.Character ?? Character;
            var resolution = actor.Roll(pending.Action, _random);
            if (companion is not null)
                resolution = resolution with { Detail = Done(companion, resolution.Detail), GmReport = Done(companion, resolution.GmReport) };
            outputs.Add(new GameOutput(GameOutputKind.Roll, resolution.Detail));
            // The player decides first (a reroll): the roll stays pending, those resolved before it wait with it.
            if (resolution.Held)
            {
                Session.PendingRolls.RemoveRange(0, index);
                Session.HeldReports.AddRange(reports);
                if (Session.Adventure is not null)
                    Session.Adventure.PendingScene = pendingScene?.Id;
                _pendingScene = null;
                Sync();
                return Finish(outputs);
            }
            reports.Add(resolution.GmReport[Language]);
            if (resolution.Elapsed > 0 && PassTime(resolution.Elapsed) is { } ended && ended != LocalizedText.Empty)
            {
                outputs.Add(new GameOutput(GameOutputKind.Note, ended));
                reports.Add(ended[Language]);
            }
            if (Adventure is not null
                && AdventureActions.PlannedOutcome(Adventure, Session.Adventure!, pending.Action.GetText("reason"), resolution.Success, Language) is { } outcome)
                reports.Add(outcome);
            if (Adventure is not null && resolution.Success == false)
            {
                var consequences = AdventureActions.FailureActions(Adventure, Session.Adventure!, pending.Action.GetText("reason"), Language);
                // A group check failed: what follows befalls every member.
                foreach (var victim in Party.ByGroup(pending.Action) ? Party.Living.ToList() : [companion ?? Party.Hero])
                    ApplyFailureActions(consequences, victim.Character, victim, outputs, reports);
            }
            if (Adventure is not null && resolution.Success == true
                && AdventureActions.Reveals(Adventure, Session.Adventure!, pending.Action.GetText("reason")) is { Count: > 0 } ids
                && Session.World.Locations.SelectMany(p => p.Items.Where(i => i.Hidden && i.Id is not null && ids.Contains(i.Id)).Select(i => (Place: p, Item: i))).ToList() is { Count: > 0 } revealed)
            {
                reports.Add(Reveal(revealed, Language.Pick(
                    "Le test réussi fait découvrir : {0}. Décris cette trouvaille ; le personnage ne l'a pas encore en main (pick_up_item quand le joueur la prend).",
                    "The successful check finds: {0}. Describe this find; the character does not hold it yet (pick_up_item when the player takes it).")));
                outputs.Add(new GameOutput(GameOutputKind.Note, FoundNote(revealed)));
            }
            Log(new RollResolved(pending.Action.Type, resolution.Detail, resolution.Success) { Action = pending.Action });
            if (resolution.Success == false)
                AdvanceThreats(0, failure: true);
        }
        Session.PendingRolls.Clear();
        Sync();
        // A danger outside a fight (a trap, a fall) killed the character: the GM narrates the epilogue.
        SpareHero(outputs);
        if (IsOver)
        {
            await NarrateDeathAsync(outputs, string.Join("\n", reports), cancellationToken);
            return Finish(outputs);
        }

        // What the player had announced, from the latest answer that listed it.
        var intents = AnswersSincePlayerInput().FirstOrDefault(a => a.Intents is { Count: > 0 })?.Intents;
        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, GmPrompts.RollResults(Language, reports, intents)));
        try
        {
            await GmStepAsync(outputs, 0, cancellationToken);
        }
        finally
        {
            _pendingScene = null;
        }
        if (await DiedByActionAsync(outputs, cancellationToken))
            return Finish(outputs);
        // The scene change the GM asked for along with the rolls, if the GM did not move or start a fight since.
        if (pendingScene is not null && Session.Adventure!.SceneId == sceneId && Encounter is null && Session.PendingRolls.Count == 0 && !IsOver)
            await NextAdventureSceneAsync(outputs, pendingScene, null, 0, cancellationToken);
        await ContinueCampaignAsync(outputs, cancellationToken);
        return Finish(outputs);
    }

    /// <summary>
    /// The player answers the character's pending choices (<see cref="IPlayerCharacter.PendingChoices"/>, e.g. after gaining
    /// a level). No GM call: the character changes and the new state is saved with the game. Invalid answers throw
    /// <see cref="LocalizedException"/> and change nothing.
    /// </summary>
    public TurnOutcome Choose(IReadOnlyList<IReadOnlyList<string>> answers)
    {
        ThrowIfOver();
        var choices = Character.PendingChoices
            ?? throw new LocalizedException("Aucun choix à faire pour ce personnage.", "This character has no choice to make.");
        var note = choices.Apply(answers);
        Sync();
        Log(new ChoicesMade([.. answers.Select(a => (IReadOnlyList<string>)[.. a])], note));
        var outputs = new TurnOutputs(Observer);
        outputs.Add(new GameOutput(GameOutputKind.Note, note));
        return Finish(outputs);
    }

    /// <summary>
    /// A command of the player on their character (<see cref="IPlayerCharacter.Command"/>: equip an item…), outside
    /// encounters (their commands go through <see cref="ActAsync"/>). No GM call: the character changes and is saved with
    /// the game; the GM sees it on the sheet. Invalid commands throw <see cref="LocalizedException"/> and change nothing.
    /// </summary>
    public TurnOutcome CharacterCommand(string command)
    {
        ThrowIfOver();
        if (Encounter is not null)
            throw new LocalizedException("Pendant une rencontre, les commandes passent par la rencontre.", "During an encounter, commands go through the encounter.");
        command = command.Trim();
        var note = Character.Command(command, _random);
        Sync();
        Log(new CharacterCommanded(command, note));
        var outputs = new TurnOutputs(Observer);
        outputs.Add(new GameOutput(GameOutputKind.Note, note));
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
    /// The character died from an action applied without dice (a sixth level of Exhaustion) and no epilogue was told yet:
    /// the GM narrates it. Returns whether the game is over.
    /// </summary>
    private async Task<bool> DiedByActionAsync(TurnOutputs outputs, CancellationToken cancellationToken)
    {
        SpareHero(outputs);
        if (!IsOver)
            return false;
        if (!Session.Log.OfType<CharacterDied>().Any())
            await NarrateDeathAsync(outputs, LocalizedText.Create(l => l.Pick($"{Character.Name} a succombé.", $"{Character.Name} died."))[Language], cancellationToken);
        return true;
    }

    /// <summary>The character died: an epilogue without actions, then the game is over.</summary>
    private async Task NarrateDeathAsync(TurnOutputs outputs, string report, CancellationToken cancellationToken)
    {
        await NarrateOnlyAsync(outputs, GmPrompts.CharacterDied(Language, report, Character.Name), GmTurnKind.Ending, cancellationToken);
        Log(new CharacterDied(Character.Name));
        outputs.Add(new GameOutput(GameOutputKind.Note, GameOverText));
    }

    private LocalizedText GameOverText => LocalizedText.Create(l => l.Pick(
        $"Partie terminée : {Character.Name} a succombé.", $"Game over: {Character.Name} is dead."));

    private void ThrowIfOver()
    {
        if (IsOver)
            throw new LocalizedException(GameOverText);
    }

    /// <summary>
    /// The light where the character is: the current adventure scene's own light (<see cref="AdventureScene.Light"/>) until it
    /// is given to the place reached in the scene, else the current place's (bright when no place is set).
    /// </summary>
    public LightLevel CurrentLight =>
        Adventure is not null && Session.Adventure is { Completed: false } progress && progress.LitScene != progress.SceneId
            && Adventure.FindScene(progress.SceneId)?.Light is { } sceneLight
            ? sceneLight
            : Session.World.CurrentLocation is { } place ? UnderTheSky(place) ? LightLevels.Darker(place.Light, _rules.AmbientLight(Session.Story.Time)) : place.Light
            : LightLevel.Bright;

    /// <summary>A place whose own terrain is outdoors: the hour of the day lights it (<see cref="IGameRules.AmbientLight"/>).</summary>
    private bool UnderTheSky(Location place) => place.Terrain is { } terrain && _rules.Terrains.FirstOrDefault(t => t.Id == terrain) is { Outdoors: true };

    /// <summary>Tells the party where it is and how lit it is (<see cref="IPartyRules.Perceive"/>).</summary>
    private LocalizedText Perceive()
    {
        var light = CurrentLight;
        bool sunlight = light == LightLevel.Bright && Session.World.CurrentLocation is { } place && UnderTheSky(place)
            && _rules.AmbientLight(Session.Story.Time) == LightLevel.Bright;
        var land = Session.World.TerrainOf(Session.World.CurrentLocation);
        var surroundings = new Surroundings(Session.World.CurrentLocationId, light, sunlight, Session.Story.Time, land,
            Session.World.AreaOf(Session.World.CurrentLocation)?.Id);
        Session.World.CurrentLight = surroundings.Light;
        Session.World.CurrentTerrain = _rules.Terrains.FirstOrDefault(t => t.Id == land);
        return PartyRules.Perceive(surroundings);
    }

    /// <summary>Copies the mutable runtime state (character, dice) back into the session before it is saved.</summary>
    private void Sync()
    {
        RefreshParty();
        Perceive();
        Session.Character = Character.Save();
        SyncCompanions();
        Session.Encounter = Encounter?.Save();
        Session.Random = _random.GetState();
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
            if (companion.Character.IsDead && npc.Status == World.NpcStatus.Alive)
            {
                npc.Status = World.NpcStatus.Dead;
                npc.Following = false;
            }
            // Brought back to life (reversible death): the companion lives and follows again.
            else if (!companion.Character.IsDead && npc.Status == World.NpcStatus.Dead)
            {
                npc.Status = World.NpcStatus.Alive;
                npc.Following = true;
            }
        }
    }

    /// <summary>The suggestions offered before the player's latest input, recalled to the GM so that it offers others (not saved).</summary>
    private IReadOnlyList<string> _previousSuggestions = [];

    /// <summary>
    /// The model declined to answer this input (<see cref="Rpg.AI.LlmFailure.Refused"/>): remember it so that it is never
    /// offered again, here and in the games to come, since the same model declines the same text again. Called on a game
    /// freshly loaded from its save — the failed turn itself changed nothing — and the caller saves afterwards.
    /// </summary>
    public void RecordRefusedInput(string text)
    {
        var refused = Session.Story.RefusedInputs;
        if (string.IsNullOrWhiteSpace(text) || IsRefusedInput(text))
            return;
        refused.Add(text.Trim());
        if (refused.Count > StoryState.MaxRefusedInputs)
            refused.RemoveRange(0, refused.Count - StoryState.MaxRefusedInputs);
        DropRefused();
    }

    /// <summary>The model declined this input before: offering it again would only fail again.</summary>
    public bool IsRefusedInput(string text) =>
        Session.Story.RefusedInputs.Any(r => TextKeys.Normalize(r) == TextKeys.Normalize(text));

    /// <summary>Takes the refused inputs out of what is offered to the player (the GM may suggest one again).</summary>
    private void DropRefused()
    {
        if (Session.Story.RefusedInputs.Count == 0)
            return;
        Session.Suggestions.RemoveAll(IsRefusedInput);
        Session.Remaining.RemoveAll(IsRefusedInput);
    }

    private void Log(GameEvent gameEvent) => Session.Log.Add(gameEvent with { Turn = Session.Turn, Time = Session.Story.Time });

    /// <summary>The player is free to act (no pending roll, no encounter, alive): what was left for later is offered then.</summary>
    public bool AwaitsPlayer => Session.PendingRolls.Count == 0 && Encounter is null && !IsOver;

    /// <summary>The turn's outcome; shows what the GM left for later in the player's input once the player may act again.</summary>
    private TurnOutcome Finish(TurnOutputs outputs)
    {
        TraceScene();
        // What the rules have to tell the player themselves; a fight in progress keeps its news for its end.
        if (Encounter is null && !IsOver && PartyRules.TakeNews() is var news && news != LocalizedText.Empty)
        {
            Log(new NewsTold(news));
            outputs.Add(new GameOutput(GameOutputKind.Note, news));
            Sync();
        }
        // The system's suggestions first (lighting a lamp in the dark…), unless the GM already made them.
        if (AwaitsPlayer)
        {
            Perceive();
            foreach (var suggested in PartyRules.SuggestedInputs.Reverse())
                if (!Session.Suggestions.Any(s => World.WorldState.SameName(s, suggested[Language])))
                    Session.Suggestions.Insert(0, suggested[Language]);
            if (_options.SuggestActions)
                SuggestBoard();
        }
        DropRefused();
        if (_remainingChanged && AwaitsPlayer && Session.Remaining.Count > 0)
        {
            outputs.Add(new GameOutput(GameOutputKind.Note, GmPrompts.Deferred(Session.Remaining)));
            Log(new InputDeferred([.. Session.Remaining]));
            _remainingChanged = false;
        }
        return new(outputs, [.. Session.PendingRolls], Encounter is not null, AwaitsPlayer ? [.. Session.Remaining] : [],
            AwaitsPlayer ? [.. Session.Suggestions] : []);
    }
}
