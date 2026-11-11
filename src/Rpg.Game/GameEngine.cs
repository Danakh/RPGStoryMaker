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
}

/// <summary>
/// Runs a game: builds the GM prompt from the world state and the story, sends the conversation to the model,
/// validates its structured answer (with a correction loop), applies the actions through the world and the rule system,
/// and asks the player to confirm rolls. The model never changes the state directly.
/// </summary>
public sealed class GameEngine
{
    private readonly IGameRules _rules;
    private readonly ILlmProvider _gm;
    private readonly ILlmProvider _summarizer;
    private readonly GameEngineOptions _options;
    private readonly SeededRandomSource _random;
    private readonly IReadOnlyList<GmActionDefinition> _actions;
    private readonly IReadOnlyList<GmDecision> _decisions;
    /// <summary>The system's travel paces (<see cref="IGameRules.TravelPaces"/>), the first being the default.</summary>
    private readonly IReadOnlyList<TravelPace> _paces;
    /// <summary>Action types the adventure uses for its planned checks and fights (e.g. request_check, start_combat).</summary>
    private IReadOnlySet<string> _plannedTypes;
    private readonly LlmJsonSchema _schema;
    /// <summary>A GM answer set <see cref="GameSession.Remaining"/> during this call: shown once the turn hands over to the player.</summary>
    private bool _remainingChanged;
    /// <summary>The engine asks the GM for the rewards of the adventure it is concluding: the final scene's planned rewards are offered.</summary>
    private bool _concluding;
    /// <summary>While the GM narrates roll results: the scene change it asked for along with the rolls, applied afterwards.</summary>
    private AdventureScene? _pendingScene;

    /// <param name="summarizer">Model used for scene and chapter summaries; defaults to <paramref name="gm"/>.</param>
    public GameEngine(GameSession session, IGameRules rules, ILlmProvider gm, ILlmProvider? summarizer = null, GameEngineOptions? options = null)
    {
        if (session.SystemId != rules.SystemId)
            throw new ArgumentException($"Game {session.Id} uses system {session.SystemId}, not {rules.SystemId}.", nameof(rules));
        Session = session;
        _rules = rules;
        _gm = gm;
        _summarizer = summarizer ?? gm;
        _options = options ?? new GameEngineOptions();
        _random = SeededRandomSource.FromState(session.Random);
        Character = rules.LoadCharacter(session.Character);
        _companions = session.Companions.Select(c => new Companion(c.Id, rules.LoadCharacter(c.Character), c.Tactics)).ToList();
        Character.JoinCompanions(Companions.Where(c => !c.Character.IsDead).ToList());
        if (session.Encounter is { } encounter)
        {
            Encounter = Character.LoadEncounter(encounter, _random);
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
        _paces = rules.TravelPaces.Count > 0 ? rules.TravelPaces : [TravelPace.Normal];
        _actions = [.. WorldActions.Definitions(session.Language, _paces), .. rules.Actions(session.Language).Select(WithActor)];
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
    public IReadOnlyList<Companion> Companions => _companions;

    private readonly List<Companion> _companions;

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
        Character.JoinCompanions(_companions.Where(c => !c.Character.IsDead).ToList());
    }

    /// <summary>Encounter in progress (a fight): the player's inputs go to <see cref="ActAsync"/>.</summary>
    public IEncounter? Encounter { get; private set; }

    public IReadOnlyList<GmActionDefinition> Actions => _actions;

    /// <summary>
    /// The written adventure the game follows (progress in <see cref="GameSession.Adventure"/>); null for free play. In a
    /// campaign, the next adventure replaces it once it is completed.
    /// </summary>
    public Adventure? Adventure { get; private set; }

    /// <summary>The game is over: the player character died. No more inputs are accepted.</summary>
    public bool IsOver => Character.IsDead;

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
        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine,
            Adventure is not null ? AdventureActions.Opening(Adventure, Language) : GmPrompts.Opening(Session)));
        await GmStepAsync(outputs, 0, cancellationToken);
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
        Session.Suggestions.Clear();
        Log(new PlayerActed(text));
        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Player, text));
        // The player acts in the scene: its items are where the character is, if no move put them elsewhere already.
        FurnishScene(atCurrentPlace: true);
        var found = Session.World.CurrentLocation is { } here ? ContinuityChecks.Searched(text, here) : [];
        if (found.Count > 0)
            Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, Reveal(found, Language.Pick(
                "En fouillant, le personnage découvre : {0}. Décris cette trouvaille ; il ne l'a pas encore en main (pick_up_item quand le joueur la prend).",
                "Searching, the character finds: {0}. Describe this find; they do not hold it yet (pick_up_item when the player takes it)."))));

        var outputs = new TurnOutputs(Observer);
        await GmStepAsync(outputs, 0, cancellationToken);
        if (found.Count > 0)
            outputs.Add(new GameOutput(GameOutputKind.Note, FoundNote(found)));
        if (await DiedByActionAsync(outputs, cancellationToken))
            return Finish(outputs);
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
        var reports = new List<string>();
        var sceneId = Session.Adventure?.SceneId;
        var pendingScene = Session.Adventure?.PendingScene is { } id ? Adventure?.FindScene(id) : null;
        if (Session.Adventure is not null)
            Session.Adventure.PendingScene = null;
        _pendingScene = pendingScene;
        foreach (var pending in Session.PendingRolls)
        {
            var (actor, companion, _) = ActorOf(pending.Action);
            var resolution = (actor ?? Character).Roll(pending.Action, _random);
            if (companion is not null)
                resolution = resolution with { Detail = Done(companion, resolution.Detail), GmReport = Done(companion, resolution.GmReport) };
            outputs.Add(new GameOutput(GameOutputKind.Roll, resolution.Detail));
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
                ApplyFailureActions(AdventureActions.FailureActions(Adventure, Session.Adventure!, pending.Action.GetText("reason"), Language),
                    actor ?? Character, companion, outputs, reports);
            if (Adventure is not null && resolution.Success == true
                && AdventureActions.Reveals(Adventure, Session.Adventure!, pending.Action.GetText("reason")) is { Count: > 0 } ids
                && Session.World.Locations.SelectMany(p => p.Items.Where(i => i.Hidden && i.Id is not null && ids.Contains(i.Id)).Select(i => (Place: p, Item: i))).ToList() is { Count: > 0 } revealed)
            {
                reports.Add(Reveal(revealed, Language.Pick(
                    "Le test réussi fait découvrir : {0}. Décris cette trouvaille ; le personnage ne l'a pas encore en main (pick_up_item quand le joueur la prend).",
                    "The successful check finds: {0}. Describe this find; the character does not hold it yet (pick_up_item when the player takes it).")));
                outputs.Add(new GameOutput(GameOutputKind.Note, FoundNote(revealed)));
            }
            Log(new RollResolved(pending.Action.Type, resolution.Detail, resolution.Success));
        }
        Session.PendingRolls.Clear();
        Sync();
        // A danger outside a fight (a trap, a fall) killed the character: the GM narrates the epilogue.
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

    /// <summary>Sends an engine message and has the GM answer with a narration only (actions are ignored).</summary>
    private async Task NarrateOnlyAsync(TurnOutputs outputs, string engineMessage, CancellationToken cancellationToken)
    {
        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, engineMessage));
        var warnings = new List<GameOutput>();
        var response = await AskGmAsync(warnings, narrationOnly: true, cancellationToken);
        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.GameMaster, response.ToJson()));
        if (response.Narration.Length > 0)
        {
            outputs.Add(new GameOutput(GameOutputKind.Narration, LocalizedText.Invariant(response.Narration)));
            Log(new GmNarrated(response.Narration));
        }
        outputs.AddRange(warnings);
    }

    private async Task EndEncounterAsync(TurnOutputs outputs, IReadOnlyList<string> highlights, CancellationToken cancellationToken)
    {
        var ended = Encounter!;
        var report = ended.Report;
        RecordDeaths(ended.Defeated);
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

    /// <summary>
    /// The GM's fights against the creature of a hostile, living NPC who is here (a world NPC at the current place, or an
    /// NPC foe of the current adventure scene), when no other such NPC has that creature: one foe of the fight is that NPC
    /// (<see cref="IGameRules.NameFoe"/>), so that the fight shows it and its death is recorded.
    /// </summary>
    private IReadOnlyList<GmAction> NameFoes(IReadOnlyList<GmAction> actions)
    {
        if (actions.Count == 0)
            return actions;
        var candidates = HostileNpcsHere().GroupBy(c => c.Creature).Where(g => g.Count() == 1).Select(g => g.Single()).ToList();
        if (candidates.Count == 0)
            return actions;
        var named = new HashSet<string>();
        var result = new List<GmAction>();
        foreach (var action in actions)
        {
            var match = candidates.Where(c => !named.Contains(c.Name))
                .Select(c => (c.Name, Actions: _rules.NameFoe(action, c.Creature, c.Name)))
                .FirstOrDefault(m => m.Actions is not null);
            if (match.Actions is null)
            {
                result.Add(action);
                continue;
            }
            named.Add(match.Name);
            result.AddRange(match.Actions);
        }
        return result;
    }

    /// <summary>Hostile living NPCs with a creature of the rule system who are here (see <see cref="NameFoes"/>).</summary>
    private IEnumerable<(string Creature, string Name)> HostileNpcsHere()
    {
        var world = Session.World;
        static bool Hostile(World.Npc npc) => npc.Status == World.NpcStatus.Alive && !npc.Following && npc.Attitude == World.NpcAttitude.Hostile;
        var found = world.Npcs.Where(n => n.Creature is not null && n.LocationId == world.CurrentLocationId && world.CurrentLocationId is not null && Hostile(n))
            .Select(n => (Creature: n.Creature!, n.Name)).ToList();
        if (Adventure is not null && Session.Adventure is { } progress && Adventure.FindScene(progress.SceneId) is { } scene)
        {
            foreach (var foe in scene.Encounters.SelectMany(e => e.Foes).Where(f => f.Npc is not null))
            {
                var source = Adventure.FindNpc(foe.Npc!);
                if (source is null)
                    continue;
                var name = source.Name[Language];
                var state = world.Npcs.FirstOrDefault(n => n.SourceId == source.Id) ?? world.FindNpc(name);
                bool hostile = state is null ? source.Attitude == World.NpcAttitude.Hostile : Hostile(state);
                if (hostile && !found.Any(f => World.WorldState.SameName(f.Name, state?.Name ?? name)))
                    found.Add((foe.Creature, state?.Name ?? name));
            }
        }
        return found;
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

    /// <summary>
    /// The consequences of a failed planned check (<see cref="AdventureCheck.OnFailure"/>) on whoever rolled it: applied at
    /// once, their own dice rolled right away (the player already confirmed the roll).
    /// </summary>
    private void ApplyFailureActions(IReadOnlyList<GmAction> actions, IPlayerCharacter target, Companion? companion, TurnOutputs outputs, List<string> reports)
    {
        foreach (var action in actions)
        {
            if (target.IsDead)
                return;
            switch (target.Apply(action))
            {
                case GmRollRequired:
                {
                    var resolution = target.Roll(action, _random);
                    outputs.Add(new GameOutput(GameOutputKind.Roll, Done(companion, resolution.Detail)));
                    reports.Add(Done(companion, resolution.GmReport)[Language]);
                    Log(new RollResolved(action.Type, resolution.Detail, resolution.Success));
                    break;
                }
                case GmActionApplied applied:
                    if (applied.Note[Language].Length > 0)
                        outputs.Add(new GameOutput(GameOutputKind.Note, Done(companion, applied.Note)));
                    reports.Add(Done(companion, applied.GmReport ?? applied.Note)[Language]);
                    Log(new ActionApplied(action.Type, applied.Note) { Action = action });
                    break;
                case GmActionRejected rejected:
                    Log(new ActionRejected(action.Type, rejected.Reason));
                    break;
            }
        }
    }

    /// <summary>
    /// The character died from an action applied without dice (a sixth level of Exhaustion) and no epilogue was told yet:
    /// the GM narrates it. Returns whether the game is over.
    /// </summary>
    private async Task<bool> DiedByActionAsync(TurnOutputs outputs, CancellationToken cancellationToken)
    {
        if (!IsOver)
            return false;
        if (!Session.Log.OfType<CharacterDied>().Any())
            await NarrateDeathAsync(outputs, LocalizedText.Create(l => l.Pick($"{Character.Name} a succombé.", $"{Character.Name} died."))[Language], cancellationToken);
        return true;
    }

    /// <summary>The character died: an epilogue without actions, then the game is over.</summary>
    private async Task NarrateDeathAsync(TurnOutputs outputs, string report, CancellationToken cancellationToken)
    {
        await NarrateOnlyAsync(outputs, GmPrompts.CharacterDied(Language, report, Character.Name), cancellationToken);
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

    private async Task GmStepAsync(TurnOutputs outputs, int followUp, CancellationToken cancellationToken)
    {
        var warnings = new List<GameOutput>();
        var response = await AskGmAsync(warnings, narrationOnly: false, cancellationToken);
        Session.Remaining.Clear();
        Session.Remaining.AddRange(response.Remaining ?? []);
        _remainingChanged = true;
        Session.Suggestions.Clear();
        if (_options.SuggestActions)
            Session.Suggestions.AddRange((response.Suggestions ?? [])
                .Where(s => !Session.Remaining.Any(r => World.WorldState.SameName(r, s)))
                .DistinctBy(TextKeys.Normalize)
                .Take(GmResponse.MaxSuggestions));

        // A planned fight or check named by the GM: the engine starts the fight or requests the roll itself (unless the GM
        // emitted an action of that kind).
        // When the character moves to another scene, the current scene's checks and fights no longer apply.
        List<GmAction> planned = [];
        if (Adventure is not null && AdventureActions.Resolve(response.Scene, Adventure, Session.Adventure!) is { Next: null, End: false })
        {
            // A planned check named along with a planned fight comes first: the fight breaks out only if the check fails.
            var progress = Session.Adventure!;
            if (AdventureActions.PlannedRoll(response.Check, Adventure, progress, _actions, Language, out var checkKey).Roll is { } roll)
            {
                // The GM's own roll of that kind gives way to the planned one (its DC, its planned outcome), and the check is
                // used either way: otherwise a failed check is simply asked again.
                response = response with { Actions = [.. response.Actions.Where(a => a.Type != roll.Type)] };
                planned.Add(roll);
                AdventureActions.UseCheck(Adventure, progress, checkKey!);
            }
            else if (AdventureActions.PlannedFight(response.Fight, Adventure, progress, _rules, Language, out var fightKey, Session.World).Actions is { } fight
                && response.Actions.All(a => fight.All(f => f.Type != a.Type)))
            {
                planned.AddRange(fight);
                progress.Used.Add(fightKey!);
            }
        }
        // A fight the GM starts against the creature of a hostile NPC who is here: that foe is the NPC.
        response = response with { Actions = NameFoes(response.Actions) };
        // The answer's outputs are gathered first: the narration is kept only if the answer requests no roll and starts no
        // encounter (see below), and it must come before the action notes.
        var answerOutputs = new TurnOutputs(null);
        int pendingBefore = Session.PendingRolls.Count;
        int logIndex = Session.Log.Count;
        int transcriptIndex = Scene.Transcript.Count;

        var reports = new List<string>();
        var encounter = new List<(GmAction Action, LocalizedText Description)>();
        bool needsFollowUp = false;
        // Whether a rule-system action changed something (money, items, XP…) in this answer, and what.
        bool systemApplied = false;
        var systemNotes = new List<string>();
        GmAction? end = null;
        // Validated by AskGmAsync; an invalid title kept by the fallback leaves the character in the current scene.
        var change = Adventure is null ? null : AdventureActions.Resolve(response.Scene, Adventure, Session.Adventure!);
        var next = change?.Next;
        // The system's decision fields (e.g. a rest): their action is applied unless the answer has one of that type, or an
        // earlier answer to the same player input already gave that value (the GM repeats it when narrating the roll results).
        var earlier = AnswersSincePlayerInput();
        var decided = _decisions
            .Where(d => !earlier.Any(e => e.Decision(d.Name) is { } value && d.Find(value) is { Action: not null } choice
                && World.WorldState.SameName(choice.Value, response.Decision(d.Name) ?? "")))
            .Select(d => d.Find(response.Decision(d.Name))?.Action)
            .OfType<GmAction>()
            .Where(action => response.Actions.All(a => a.Type != action.Type))
            .ToList();
        // Before the dice: an answer that triggers a planned check or fight, or emits an action of a kind the adventure uses
        // for them (a roll, a fight), does not apply its other rule-system actions: models apply the outcome (rewards, items
        // spent) before the result. The GM is told to apply them once the result is known.
        bool beforeDice = planned.Count > 0 || response.Actions.Any(a => _plannedTypes.Contains(a.Type));
        var deferred = beforeDice
            ? response.Actions.Where(a => !WorldActions.Types.Contains(a.Type) && !_plannedTypes.Contains(a.Type)
                && _actions.FirstOrDefault(d => d.Type == a.Type) is not { Declared: true }).ToList()
            : [];
        if (deferred.Count > 0)
        {
            var types = string.Join(", ", deferred.Select(a => a.Type));
            reports.Add(Language.Pick(
                $"Actions non appliquées car données avant le résultat du jet ou du combat : {types}. Applique-les après, seulement si l'issue les justifie.",
                $"Actions not applied because given before the result of the roll or fight: {types}. Apply them afterwards, only if the outcome warrants them."));
            Log(new ActionRejected(types, new("Actions données avant le résultat : ignorées.", "Actions given before the result: ignored.")));
        }
        // Actions only planned rewards may grant during this adventure (a fallback answer may still hold them).
        var forbidden = response.Actions.Where(a => PlannedOnly(a.Type)).ToList();
        if (forbidden.Count > 0)
        {
            var types = string.Join(", ", forbidden.Select(a => a.Type).Distinct());
            Log(new ActionRejected(types, new("Hors des récompenses prévues de l'aventure : ignorées.", "Outside the adventure's planned rewards: ignored.")));
        }
        // The planned rewards the GM named (current scene, before any scene change): their actions come after the answer's own,
        // so that an item put down by the answer counts. Named before the dice, they wait like the other rewards.
        var rewards = Adventure is null ? []
            : AdventureActions.PlannedRewards(response.Rewards, Adventure, Session.Adventure!, _actions, Language, Session.World, response.Actions, _concluding).Rewards;
        if (beforeDice && rewards.Count > 0)
        {
            var labels = string.Join(", ", rewards.Select(r => Language.Pick($"« {r.Reward.Label[Language]} »", $"\"{r.Reward.Label[Language]}\"")));
            reports.Add(Language.Pick(
                $"Récompenses prévues non données car nommées avant le résultat du jet ou du combat : {labels}. Nomme-les dans « rewards » après, seulement si l'issue les justifie.",
                $"Planned rewards not given because named before the result of the roll or fight: {labels}. Name them in \"rewards\" afterwards, only if the outcome warrants them."));
            rewards = [];
        }
        foreach (var reward in rewards)
        {
            Session.Adventure!.Used.Add(reward.Key);
            Session.Adventure.Rewarded.Add(reward.Key);
        }
        IReadOnlyList<GmAction> answerActions = [.. response.Actions.Except(deferred).Except(forbidden), .. decided, .. rewards.SelectMany(r => r.Grants), .. planned];
        // Closing the adventure's quest in its final scene, once the player has acted there (not when presenting it), concludes
        // the adventure, even when the "scene" field forgot it.
        bool questClosed = Adventure?.Quest is { } adventureQuest && Session.Adventure is { Completed: false } current
            && Adventure.FindScene(current.SceneId)!.IsFinal && Scene.Transcript.Any(e => e.Role == TranscriptRole.Player)
            && answerActions.Any(a => WorldActions.ClosesQuest(a, adventureQuest.Title[Language]));
        foreach (var action in answerActions)
        {
            if (action.Type is WorldActions.EndScene or WorldActions.EndChapter)
            {
                // A chapter end wins over a scene end in the same answer.
                if (end is null || action.Type == WorldActions.EndChapter)
                    end = action;
                continue;
            }
            // Moving to a scene with a place of its own: the GM sets that place when presenting the scene; a place named in
            // the leaving answer would only duplicate it under another name.
            if (action.Type is WorldActions.ChangeLocation or WorldActions.Travel && next?.Location is not null)
                continue;

            // A journey is planned from the known way before the character moves along it.
            var journey = action.Type == WorldActions.Travel ? PlanJourney(action) : null;
            var result = WorldActions.Types.Contains(action.Type)
                ? WorldActions.Apply(action, Session.World, Session.Story.CurrentChapter.Number, Scene.Number, new ItemHolder(Character, Language))
                : ActorOf(action) is ({ } actor, var companion, _) ? Done(companion, actor.Apply(action)) : Character.Apply(action);
            if (result is GmActionApplied { ItemsGained.Count: > 0 } gained)
                WorldActions.ItemsGained(Session.World, gained.ItemsGained, Language);
            if (action.Type is WorldActions.ChangeLocation or WorldActions.Travel && result is GmActionApplied)
            {
                LightScenePlace();
                FurnishScene(atCurrentPlace: true);
            }
            if (action.Type is WorldActions.ChangeLocation or WorldActions.Travel or WorldActions.UpdateLocation
                && Perceive() is { } notice && notice != LocalizedText.Empty)
            {
                answerOutputs.Add(new GameOutput(GameOutputKind.Note, notice));
                reports.Add(notice[Language]);
            }

            switch (result)
            {
                case GmActionApplied applied when applied.Note == LocalizedText.Empty:
                    break;
                case GmActionApplied applied:
                    answerOutputs.Add(new GameOutput(GameOutputKind.Note, applied.Note));
                    reports.Add((applied.GmReport ?? applied.Note)[Language]);
                    needsFollowUp |= applied.NeedsFollowUp;
                    if (!WorldActions.Types.Contains(action.Type))
                    {
                        systemApplied = true;
                        systemNotes.Add(applied.Note[Language]);
                    }
                    Log(new ActionApplied(action.Type, applied.Note) { Action = action });
                    if (applied.Elapsed > 0 && PassTime(applied.Elapsed) is { } ended && ended != LocalizedText.Empty)
                    {
                        answerOutputs.Add(new GameOutput(GameOutputKind.Note, ended));
                        reports.Add(ended[Language]);
                    }
                    if (journey is not null)
                        foreach (var line in Travel(journey))
                        {
                            answerOutputs.Add(new GameOutput(GameOutputKind.Note, line));
                            reports.Add(line[Language]);
                        }
                    break;
                case GmRollRequired roll:
                    Session.PendingRolls.Add(new PendingRoll(action, roll.Description));
                    Log(new RollRequested(action.Type, roll.Description));
                    break;
                case GmEncounterRequired required:
                    encounter.Add((action, required.Description));
                    break;
                case GmActionRejected rejected:
                    answerOutputs.Add(new GameOutput(GameOutputKind.Warning, rejected.Reason));
                    reports.Add(Language.Pick($"Action {action.Type} refusée : ", $"Action {action.Type} rejected: ") + rejected.Reason[Language]);
                    Log(new ActionRejected(action.Type, rejected.Reason));
                    break;
            }
        }
        Sync();

        // Small models narrate the outcome before the dice: when the answer requests a roll or starts an encounter (planned
        // or emitted by the GM), its narration is dropped and the GM narrates once the dice have spoken.
        bool startsEncounter = encounter.Count > 0 && Encounter is null;
        if ((planned.Count > 0 || startsEncounter || Session.PendingRolls.Count > pendingBefore) && response.Narration.Length > 0)
        {
            Observer?.NarrationDiscarded();
            response = response with { Narration = "" };
        }
        Scene.Transcript.Insert(transcriptIndex, new TranscriptEntry(TranscriptRole.GameMaster, response.ToJson()));
        if (response.Narration.Length > 0)
        {
            outputs.Add(new GameOutput(GameOutputKind.Narration, LocalizedText.Invariant(response.Narration)));
            Session.Log.Insert(logIndex, new GmNarrated(response.Narration) { Turn = Session.Turn });
        }
        outputs.AddRange(warnings);
        outputs.AddRange(answerOutputs);

        if (reports.Count > 0)
            Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, GmPrompts.Results(Language, reports)));

        // An encounter starts once the whole answer is applied; rolls and scene ends of the same answer are dropped.
        if (startsEncounter)
        {
            foreach (var pending in Session.PendingRolls)
            {
                var reason = new LocalizedText($"Jet annulé par le combat : {pending.Description.French}", $"Roll cancelled by the fight: {pending.Description.English}");
                outputs.Add(new GameOutput(GameOutputKind.Warning, reason));
                Log(new ActionRejected(pending.Action.Type, reason));
            }
            Session.PendingRolls.Clear();

            var descriptions = encounter.Select(e => e.Description).ToList();
            outputs.AddRange(descriptions.Select(d => new GameOutput(GameOutputKind.Note, d)));
            // Just after a lost fight, in the same scene and place, the foes left standing come back.
            var survivors = Session.LostEncounter is { } lost && lost.Chapter == Session.Story.CurrentChapter.Number
                && lost.Scene == Scene.Number && lost.LocationId == Session.World.CurrentLocationId ? lost.Survivors : (JsonElement?)null;
            Session.LostEncounter = null;
            Encounter = Character.StartEncounter(encounter.Select(e => e.Action).ToList(), _random, survivors);
            // Where a planned check left the character, and whom it surprised, only hold for the fight that follows it.
            if (Session.Adventure is not null)
            {
                Session.Adventure.FightDistance = null;
                Session.Adventure.FightSurprise = null;
            }
            var lines = Encounter.TakeNewLines();
            outputs.AddRange(lines.Select(line => new GameOutput(GameOutputKind.Encounter, line.Text)));
            Log(new EncounterStarted(descriptions, [.. lines.Select(line => line.Text)]));
            await AfterEncounterLinesAsync(outputs, lines, cancellationToken);
            return;
        }

        // Rolls are resolved in the current scene; a scene end requested along with them is dropped, and an adventure
        // scene change waits for the result (applied after the GM narrates it, unless a fight breaks out).
        if (Session.PendingRolls.Count > 0)
        {
            if (next is not null)
                Session.Adventure!.PendingScene = next.Id;
            return;
        }

        if (needsFollowUp && followUp < _options.MaxFollowUps)
        {
            await GmStepAsync(outputs, followUp + 1, cancellationToken);
            return;
        }

        if (next is not null)
        {
            await NextAdventureSceneAsync(outputs, next, end, followUp, cancellationToken, systemNotes);
            return;
        }

        if (change is { End: true } || questClosed && end is null)
        {
            await ConcludeAdventureAsync(outputs, followUp, rewardsGiven: systemApplied, cancellationToken);
            return;
        }

        if (end is not null)
        {
            await EndSceneAsync(outputs, end.GetText("title"), end.Type == WorldActions.EndChapter, cancellationToken, WorldActions.DurationOf(end));
            CompleteAdventureIfFinal(outputs);
        }
        else if (Scene.Transcript.Count >= _options.MaxSceneEntries)
        {
            // A scene cut for its length ends mid-action: the next scene starts with its last exchange, lest the GM
            // rebuild the situation from the summary and the recorded place only.
            var carryOver = SceneCarryOver(Scene);
            await EndSceneAsync(outputs, null, endChapter: false, cancellationToken);
            Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, carryOver));
        }
    }

    /// <summary>Player inputs since the current adventure scene started (or the adventure, for its first scene).</summary>
    private int AdventureSceneInputs()
    {
        int from = Session.Log.FindLastIndex(e => e is AdventureSceneStarted or AdventureStarted) + 1;
        return Session.Log.Skip(from).Count(e => e is PlayerActed);
    }

    /// <summary>Engine message opening the scene that follows <paramref name="scene"/>, cut for its length.</summary>
    private string SceneCarryOver(Scene scene)
    {
        var input = scene.Transcript.LastOrDefault(e => e.Role == TranscriptRole.Player)?.Content;
        string? narration = null;
        for (int i = scene.Transcript.Count - 1; i >= 0 && narration is null; i--)
            if (scene.Transcript[i].Role == TranscriptRole.GameMaster && GmResponse.TryParse(scene.Transcript[i].Content, out var answer, out _)
                && !string.IsNullOrWhiteSpace(answer.Narration))
                narration = answer.Narration;
        return GmPrompts.SceneCarryOver(Language, input, narration, Session.World.CurrentLocation?.Name);
    }

    /// <summary>
    /// Ends the current story scene (and the chapter if the GM ended it too), moves the adventure to <paramref name="next"/>
    /// and has the GM present it with its notes.
    /// </summary>
    /// <param name="applied">What the leaving answer applied (money, items, XP…): the new scene's transcript does not show it,
    /// so the GM is told, lest it grant the same rewards again.</param>
    private async Task NextAdventureSceneAsync(TurnOutputs outputs, AdventureScene next, GmAction? end, int followUp, CancellationToken cancellationToken,
        IReadOnlyList<string>? applied = null)
    {
        var progress = Session.Adventure!;
        var current = Adventure!.FindScene(progress.SceneId)!;
        // Planned rewards are asked by the MissedRewards net instead.
        if (_options.CheckSceneRewards && current.Rewards is not null && current.PlannedRewards.Count == 0 && !current.IsFinal)
            await ApplyMissingRewardsAsync(outputs, current, cancellationToken);
        ForgoRewards();
        await EndSceneAsync(outputs, end?.GetText("title") ?? current.Title[Language], end?.Type == WorldActions.EndChapter, cancellationToken, WorldActions.DurationOf(end));

        progress.SceneId = next.Id;
        progress.FightDistance = null;
        progress.FightSurprise = null;
        if (!progress.Visited.Contains(next.Id))
            progress.Visited.Add(next.Id);
        Log(new AdventureSceneStarted(next.Id, next.Title));
        FurnishScene(atCurrentPlace: false);
        outputs.Add(new GameOutput(GameOutputKind.Note, LocalizedText.Create(l => l.Pick($"Aventure : « {next.Title[l]} »", $"Adventure: \"{next.Title[l]}\""))));

        var start = AdventureActions.SceneStart(next, Language, applied ?? []);
        if (Session.Remaining.Count > 0)
            start += GmPrompts.StillWanted(Language, Session.Remaining);
        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, start));
        if (followUp < _options.MaxFollowUps)
            await GmStepAsync(outputs, followUp + 1, cancellationToken);
    }

    /// <summary>
    /// Before leaving an adventure scene with planned rewards: a short call where the GM applies the rewards earned there and
    /// still missing (rule-system actions only, applied when valid; its narration is not shown).
    /// </summary>
    private async Task ApplyMissingRewardsAsync(TurnOutputs outputs, AdventureScene scene, CancellationToken cancellationToken)
    {
        var rewards = _actions.Where(a => !WorldActions.Types.Contains(a.Type) && !_plannedTypes.Contains(a.Type) && !a.Declared && !PlannedOnly(a.Type)).ToList();
        if (rewards.Count == 0)
            return;
        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, AdventureActions.RewardsCheck(scene, Language, GainedInScene())));
        var messages = BuildMessages(reminder: "");
        for (int attempt = 1; attempt <= _options.MaxCorrections + 1; attempt++)
        {
            var request = new LlmRequest(messages)
            {
                JsonSchema = GmResponse.ActionsSchema(rewards),
                Temperature = _options.GmTemperature,
                MaxTokens = _options.GmMaxTokens,
                StableSystemPrefix = GmPrompts.StablePrefixLength(messages[0].Content, Language),
            };
            var content = await CompleteGmAsync(request, cancellationToken);
            Observer?.NarrationDiscarded();
            List<string> errors;
            if (GmResponse.TryParse(content, out var parsed, out var parseError))
            {
                // Small models grant again what the list says was given: an action identical to one of the scene's is dropped.
                var given = Scene.Transcript.Where(e => e.Role == TranscriptRole.GameMaster)
                    .SelectMany(e => GmResponse.TryParse(e.Content, out var answer, out _) ? answer.Actions : [])
                    .Select(SameAction).ToHashSet(StringComparer.Ordinal);
                var actions = parsed.Actions.Where(a => rewards.Any(r => r.Type == a.Type) && !given.Contains(SameAction(a)) && RepeatedReward(a) is null).ToList();
                errors = ValidateAll(actions);
                if (errors.Count == 0)
                {
                    var notes = new List<string>();
                    foreach (var action in actions)
                        if (Character.Apply(action) is GmActionApplied applied && applied.Note != LocalizedText.Empty)
                        {
                            outputs.Add(new GameOutput(GameOutputKind.Note, applied.Note));
                            notes.Add((applied.GmReport ?? applied.Note)[Language]);
                            Log(new ActionApplied(action.Type, applied.Note) { Action = action });
                        }
                    Sync();
                    Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.GameMaster, (parsed with { Narration = "", Actions = actions }).ToJson()));
                    if (notes.Count > 0)
                        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, GmPrompts.Results(Language, notes)));
                    return;
                }
            }
            else
                errors = [Language.Pick("format invalide (", "invalid format (") + parseError + ")"];
            Log(new GmAnswerRejected(attempt, errors, content));
            messages = [.. messages, LlmMessage.Assistant(content), LlmMessage.User(GmPrompts.Correction(Language, errors))];
        }
    }

    /// <summary>
    /// During an adventure, a rule-system action with a reason (a reward: "+300 XP, captives freed") already applied in this
    /// adventure: small models grant it again when the story moves on, often reworded and with another amount ("Calice replacé
    /// sur l'autel" then "Le calice a été replacé sur l'autel, apaisant les morts"). Same action, or same type with a reason
    /// sharing most of its words (<see cref="SameReason"/>). Returns the error for the GM.
    /// </summary>
    private string? RepeatedReward(GmAction action)
    {
        if (Adventure is null || WorldActions.Types.Contains(action.Type) || action.GetText("reason") is not { } reason)
            return null;
        int from = Session.Log.FindLastIndex(e => e is AdventureStarted) + 1;
        var same = SameAction(action);
        var earlier = Session.Log.Skip(from).OfType<ActionApplied>().Select(a => a.Action)
            .FirstOrDefault(done => done is not null && (SameAction(done) == same
                || done.Type == action.Type && done.GetText("reason") is { } doneReason && SameReason(doneReason, reason)));
        if (earlier is null)
            return null;
        var before = earlier.GetText("reason") is { } text && TextKeys.Normalize(text) != TextKeys.Normalize(reason)
            ? Language.Pick($" (« {text} »)", $" (\"{text}\")") : "";
        return Language.Pick($"{action.Type} « {reason} » a déjà été appliqué dans cette aventure{before} : retire cette action.",
            $"{action.Type} \"{reason}\" was already applied in this adventure{before}: remove this action.");
    }

    /// <summary>
    /// Two reasons for the same reward: at least two significant words in common (compared by their first five letters, so that
    /// "replacé"/"replace", "apaisés"/"apaisant" match), making up two thirds of the shorter reason's words.
    /// </summary>
    public static bool SameReason(string a, string b)
    {
        var first = ReasonStems(a);
        var second = ReasonStems(b);
        int common = first.Intersect(second).Count();
        return common >= 2 && common * 3 >= Math.Min(first.Count, second.Count) * 2;
    }

    private static readonly HashSet<string> ReasonCommonWords = new(StringComparer.Ordinal)
    {
        "les", "des", "une", "aux", "est", "ete", "ont", "qui", "que", "par", "sur", "son", "ses", "the", "and", "was", "has", "for", "its", "out",
        "dans", "avec", "pour", "sans", "vers", "chez", "sous", "sont", "etait", "etre", "avoir", "leur", "leurs", "cette", "personnage",
        "from", "with", "that", "this", "into", "have", "been", "were", "their", "character", "without",
    };

    private static HashSet<string> ReasonStems(string text) =>
        Regex.Split(text, @"[^\p{L}\p{N}]+").Select(TextKeys.Normalize)
            .Where(w => w.Length >= 3 && !ReasonCommonWords.Contains(w))
            .Select(w => w.Length > 5 ? w[..5] : w).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// An action the GM may not emit itself (<see cref="GmActionDefinition.PlannedOnly"/>, e.g. XP) while an adventure with planned
    /// rewards is being played: it only comes from those rewards and from the engine.
    /// </summary>
    private bool PlannedOnly(string type) =>
        Adventure is not null && Session.Adventure is { } progress && (!progress.Completed || _concluding)
        && _actions.Any(a => a.Type == type && a.PlannedOnly) && Adventure.Scenes.Any(s => s.PlannedRewards.Count > 0);

    /// <summary>
    /// One-shot net: the answer leaves the current adventure scene for another while some of its planned rewards were neither
    /// given nor lost. The GM names those the character earned, or sends its answer back unchanged: they are then forgone.
    /// Not when concluding the adventure (the engine asks for the final rewards then) nor with planned rolls or fights.
    /// </summary>
    private string? MissedRewards(GmResponse response)
    {
        if (Adventure is null || Session.Adventure is not { Completed: false } progress
            || AdventureActions.Resolve(response.Scene, Adventure, progress).Next is not { } next
            || DerivedActions(response).Any(a => _plannedTypes.Contains(a.Type)))
            return null;
        var left = AdventureActions.AvailableRewards(Adventure, progress)
            .Where(r => response.Rewards?.Any(named => Adventures.Adventure.SameLabel(r.Reward.Label, named)) != true)
            .Select(r => r.Reward.Label[Language]).ToList();
        if (left.Count == 0)
            return null;
        var scene = Adventure.FindScene(progress.SceneId)!.Title[Language];
        var labels = string.Join(", ", left.Select(l => Language.Pick($"« {l} »", $"\"{l}\"")));
        return Language.Pick(
            $"ta réponse quitte la scène « {scene} » pour « {next.Title[Language]} » sans attribuer ces récompenses prévues : {labels}. Si le personnage a atteint leur objectif dans cette scène, mets-les dans « rewards » ; sinon renvoie ta réponse telle quelle : elles seront perdues.",
            $"your answer leaves the scene \"{scene}\" for \"{next.Title[Language]}\" without granting these planned rewards: {labels}. If the character reached their objective in this scene, put them in \"rewards\"; otherwise send your answer back unchanged: they will be forgone.");
    }

    /// <summary>
    /// One-shot net: a rule-system action of the answer (money…) with the same type and amounts as an action of a planned reward
    /// already given in this adventure — small models pay again what the engine paid ("Bertha pays the promised 25 GP") —, or
    /// still to come (the current scene's, or a later scene's: a promise paid as soon as it is made). The GM removes it, or sends
    /// its answer back when it is another payment.
    /// </summary>
    private string? RepeatsPlannedReward(GmResponse response)
    {
        if (Adventure is null || Session.Adventure is not { } progress)
            return null;
        var given = AdventureActions.GivenRewards(Adventure, progress).ToList();
        var upcoming = AdventureActions.UpcomingRewards(Adventure, progress).ToList();
        foreach (var action in response.Actions.Where(a => !WorldActions.Types.Contains(a.Type)))
        {
            var amounts = Amounts(action.Arguments);
            if (amounts.Count == 0)
                continue;
            bool Matches(AdventureReward r) => r.Grants.Any(g => g.TryGetProperty("type", out var type) && type.GetString() == action.Type
                && Amounts(g) is var planned && planned.Count == amounts.Count && planned.All(amounts.Contains));
            if (given.FirstOrDefault(Matches) is { } reward)
                return Language.Pick(
                    $"{action.Type} répète la récompense prévue « {reward.Label[Language]} », déjà donnée par le moteur ({AdventureActions.DescribeGrants(reward)}) : retire cette action. S'il s'agit d'un autre gain, renvoie ta réponse telle quelle.",
                    $"{action.Type} repeats the planned reward \"{reward.Label[Language]}\", already granted by the engine ({AdventureActions.DescribeGrants(reward)}): remove this action. If it is another gain, send your answer back unchanged.");
            // Paying in advance a reward still to come (a promise paid at once): the engine would give it again later.
            if (upcoming.FirstOrDefault(r => Matches(r.Reward)) is ({ } coming, var scene))
                return scene.Id == progress.SceneId
                    ? Language.Pick(
                        $"{action.Type} paie toi-même la récompense prévue « {coming.Label[Language]} » ({AdventureActions.DescribeGrants(coming)}) : si son objectif est atteint, nomme-la dans « rewards » à la place (le moteur la donne) et retire cette action. S'il s'agit d'un autre gain, renvoie ta réponse telle quelle.",
                        $"{action.Type} pays the planned reward \"{coming.Label[Language]}\" yourself ({AdventureActions.DescribeGrants(coming)}): if its objective is reached, name it in \"rewards\" instead (the engine grants it) and remove this action. If it is another gain, send your answer back unchanged.")
                    : Language.Pick(
                    $"{action.Type} paie d'avance la récompense prévue « {coming.Label[Language]} » (scène « {scene.Title[Language]} », {AdventureActions.DescribeGrants(coming)}) : le moteur la donne quand son objectif est atteint, par le champ « rewards » de cette scène. Ne la paie pas toi-même : retire cette action. S'il s'agit d'un autre gain, renvoie ta réponse telle quelle.",
                    $"{action.Type} pays in advance the planned reward \"{coming.Label[Language]}\" (scene \"{scene.Title[Language]}\", {AdventureActions.DescribeGrants(coming)}): the engine grants it once its objective is reached, through that scene's \"rewards\" field. Do not pay it yourself: remove this action. If it is another gain, send your answer back unchanged.");
        }
        return null;

        static List<(string, decimal)> Amounts(JsonElement arguments) => arguments.ValueKind != JsonValueKind.Object ? []
            : [.. arguments.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Number).Select(p => (p.Name, p.Value.GetDecimal()))];
    }

    /// <summary>
    /// One-shot net: an action giving the character an item (<see cref="GmActionDefinition.GrantsItem"/>) that is a unique item of
    /// the content (adventure or world, quantity 1) the character already carries — e.g. a chalice stolen, then "bought" again.
    /// </summary>
    private string? ItemAlreadyHeld(GmResponse response)
    {
        var carried = Character.CarriedItems.Select(i => i[Language]).ToList();
        foreach (var action in response.Actions.Where(a => _actions.Any(d => d.Type == a.Type && d.GrantsItem)))
        {
            if (action.GetText("item") is not { } item || !carried.Any(c => World.WorldState.SameName(c, item)))
                continue;
            bool unique = Adventure?.Scenes.SelectMany(s => s.Items).Any(i => i.Quantity == 1 && World.WorldState.SameName(i.Name[Language], item)) == true
                || Session.Setting?.Resolve()?.Locations.SelectMany(l => l.Items).Any(i => i.Quantity == 1 && World.WorldState.SameName(i.Name[Language], item)) == true;
            if (unique)
                return Language.Pick(
                    $"{action.Type} : le personnage a déjà « {item} », un objet unique de l'histoire : retire cette action (il ne l'obtient pas une seconde fois). S'il en reçoit vraiment un autre, renvoie ta réponse telle quelle.",
                    $"{action.Type}: the character already has \"{item}\", a unique item of the story: remove this action (they do not get it a second time). If they really receive another one, send your answer back unchanged.");
        }
        return null;
    }

    /// <summary>The current scene's planned rewards still to give are forgone (the character leaves the scene without them).</summary>
    private void ForgoRewards()
    {
        if (Adventure is null || Session.Adventure is not { } progress)
            return;
        var left = AdventureActions.AvailableRewards(Adventure, progress).ToList();
        if (left.Count == 0)
            return;
        progress.Used.AddRange(left.Select(r => r.Key));
        Log(new RewardsForgone(progress.SceneId, [.. left.Select(r => r.Reward.Label)]));
    }

    /// <summary>An action's type and arguments, texts normalized: equal for the same action written twice.</summary>
    private static string SameAction(GmAction action) =>
        action.Type + ":" + (action.Arguments.ValueKind == JsonValueKind.Object
            ? string.Join("|", action.Arguments.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal)
                .Select(p => p.Name + "=" + (p.Value.ValueKind == JsonValueKind.String ? TextKeys.Normalize(p.Value.GetString()!) : p.Value.GetRawText())))
            : action.Arguments.GetRawText());

    /// <summary>
    /// What the rule system granted or took (XP, money, items…) since the current adventure scene started, and whether a fight
    /// took place there: shown to the GM with the scene's planned rewards when the character leaves it.
    /// </summary>
    private IReadOnlyList<string> GainedInScene()
    {
        int from = Session.Log.FindLastIndex(e => e is AdventureSceneStarted or AdventureStarted) + 1;
        var events = Session.Log.Skip(from).ToList();
        var gained = events.OfType<ActionApplied>().Where(a => !WorldActions.Types.Contains(a.Type))
            .Select(a => a.Note[Language].Replace('\n', ' ').TrimEnd('.')).ToList();
        if (events.OfType<EncounterEnded>().Any())
            gained.Add(Language.Pick("un combat (ses PX sont donnés par le moteur)", "a fight (its XP are granted by the engine)"));
        return gained;
    }

    /// <summary>
    /// The GM concluded the adventure ("scene" field): the adventure is complete, the GM applies the earned rewards and
    /// narrates an epilogue, then the chapter ends.
    /// </summary>
    /// <param name="rewardsGiven">The concluding answer already applied rule-system actions (rewards): only an epilogue is asked,
    /// without actions, so that they are not granted twice.</param>
    private async Task ConcludeAdventureAsync(TurnOutputs outputs, int followUp, bool rewardsGiven, CancellationToken cancellationToken)
    {
        var final = Adventure!.FindScene(Session.Adventure!.SceneId)!;
        CompleteAdventureIfFinal(outputs);
        var scene = Scene;
        // The final scene's planned rewards still to give are offered in this last step only (the adventure is completed).
        var planned = AdventureActions.RewardChoices(Adventure, Session.Adventure, Language, concluding: true) ?? [];
        if (rewardsGiven && planned.Count == 0)
            await NarrateOnlyAsync(outputs, AdventureActions.Epilogue(Language), cancellationToken);
        else
        {
            scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, AdventureActions.Ending(final, Language, GainedInScene(), planned)));
            _concluding = true;
            try
            {
                if (followUp < _options.MaxFollowUps)
                    await GmStepAsync(outputs, followUp + 1, cancellationToken);
            }
            finally
            {
                _concluding = false;
            }
        }
        ForgoRewards();
        // Unless the GM already ended it (or a fight started), the chapter of the adventure ends here.
        if (Scene == scene && !scene.IsEnded && Encounter is null && Session.PendingRolls.Count == 0)
            await EndSceneAsync(outputs, Adventure.Title[Language], endChapter: true, cancellationToken);
    }

    /// <summary>The GM ended a story scene during the adventure's final scene: the adventure is complete.</summary>
    private void CompleteAdventureIfFinal(TurnOutputs outputs)
    {
        if (Adventure is null || Session.Adventure is not { Completed: false } progress || !Adventure.FindScene(progress.SceneId)!.IsFinal)
            return;
        progress.Completed = true;
        if (!Session.CompletedAdventures.Contains(progress.AdventureId))
            Session.CompletedAdventures.Add(progress.AdventureId);
        Log(new AdventureCompleted(progress.AdventureId));
        var title = Adventure.Title;
        outputs.Add(new GameOutput(GameOutputKind.Note, LocalizedText.Create(l => l.Pick($"Aventure terminée : « {title[l]} »", $"Adventure completed: \"{title[l]}\""))));
    }

    /// <summary>Type of the <see cref="ActionApplied"/> event logging the recovery between two adventures.</summary>
    public const string DowntimeType = "downtime";

    /// <summary>
    /// In a campaign, once the current adventure is completed and the player is free to act: its chapter ends (if the GM did
    /// not end it), then the next adventure of the campaign starts in a new chapter — its quest is added and the GM presents
    /// its first scene. Without a next adventure the game goes on as free play in the world.
    /// </summary>
    private async Task ContinueCampaignAsync(TurnOutputs outputs, CancellationToken cancellationToken)
    {
        if (Session.Adventure is not { Completed: true } progress || !AwaitsPlayer
            || Session.Setting?.NextAdventure(progress.AdventureId, Session.CompletedAdventures) is not { } next)
            return;

        await EndChapterAsync(outputs, Adventure?.Title[Language], cancellationToken);
        LeaveAdventureCompanions(outputs);
        Session.Adventure = AdventureProgress.Start(next);
        Adventure = next.Bind(Session.Setting.Resolve());
        _plannedTypes = PlannedTypes(next);
        GameSession.AddQuest(Session.World, next, Language);
        FurnishScene(atCurrentPlace: false);
        Session.Remaining.Clear();
        Session.Suggestions.Clear();
        Log(new AdventureStarted(next.Id, next.Title));
        outputs.Add(new GameOutput(GameOutputKind.Note, LocalizedText.Create(l => l.Pick($"Nouvelle aventure : « {next.Title[l]} »", $"New adventure: \"{next.Title[l]}\""))));
        var opening = AdventureActions.NextOpening(next, Language);
        // Days pass between two adventures: the character recovers as the rules allow.
        PassTime(GameTime.MinutesPerDay, inScene: false);
        if (Character.Downtime() is { } recovered && recovered[Language].Length > 0)
        {
            Sync();
            outputs.Add(new GameOutput(GameOutputKind.Note, recovered));
            Log(new ActionApplied(DowntimeType, recovered));
            opening += "\n" + Language.Pick($"Entre les deux aventures, le personnage a récupéré : {recovered[Language]}", $"Between the two adventures, the character recovered: {recovered[Language]}");
        }
        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, opening));
        await GmStepAsync(outputs, 0, cancellationToken);
    }

    /// <summary>
    /// The adventure is over: its own NPCs who followed the character (a rescued boy…) stay where they are, the world's NPCs may
    /// go on with the character. Without it, they followed the character into the next adventures.
    /// </summary>
    private void LeaveAdventureCompanions(TurnOutputs outputs)
    {
        if (Adventure is null)
            return;
        var own = Adventure.Npcs.Where(n => !n.FromWorld).ToList();
        foreach (var npc in Session.World.Npcs.Where(n => n.Following && n.SourceId is null && !n.Companion
            && own.Any(o => World.WorldState.SameName(o.Name[Language], n.Name))))
        {
            npc.Following = false;
            npc.LocationId = Session.World.CurrentLocationId ?? npc.LocationId;
            var where = Session.World.CurrentLocation?.Name;
            var note = new LocalizedText($"{npc.Name} quitte le personnage" + (where is null ? "" : $" (reste à : {where})"),
                $"{npc.Name} leaves the character" + (where is null ? "" : $" (stays at: {where})"));
            outputs.Add(new GameOutput(GameOutputKind.Note, note));
            Log(new ActionApplied(WorldActions.NpcFollow, note));
        }
    }

    /// <summary>Ends the current chapter unless it was just started (nothing played in it yet).</summary>
    private async Task EndChapterAsync(TurnOutputs outputs, string? title, CancellationToken cancellationToken)
    {
        var chapter = Session.Story.CurrentChapter;
        if (Scene.Transcript.Count > 0)
        {
            await EndSceneAsync(outputs, title, endChapter: true, cancellationToken);
            return;
        }
        if (chapter.Scenes.Count == 1)
            return;
        // The GM ended the last scene but not the chapter: the empty scene that followed is dropped.
        chapter.Scenes.RemoveAt(chapter.Scenes.Count - 1);
        await EndChapterOfEndedSceneAsync(outputs, chapter, title, cancellationToken);
    }

    /// <summary>Asks the GM, validating the answer and sending it back for correction when needed.</summary>
    /// <param name="narrationOnly">The answer must be a narration without actions (decisive moments of an encounter).</param>
    private async Task<GmResponse> AskGmAsync(List<GameOutput> warnings, bool narrationOnly, CancellationToken cancellationToken)
    {
        var messages = BuildMessages(narrationOnly ? GmPrompts.HighlightReminder(Language) : null);
        // The first answer to a player input is checked once by the rule system for a part of the input it forgot.
        var playerInput = !narrationOnly && Scene.Transcript.Count > 0 && Scene.Transcript[^1].Role == TranscriptRole.Player
            ? Scene.Transcript[^1].Content
            : null;
        GmResponse? lastParsed = null;
        string lastContent = "";
        // Which engine checks rejected the answer, for the event log (reports).
        var nets = new List<string>();
        // The planned rewards net asks once per player input, even when another net sent the first answer back.
        bool rewardsAsked = false;

        for (int attempt = 1; attempt <= _options.MaxCorrections + 1; attempt++)
        {
            var request = new LlmRequest(messages)
            {
                JsonSchema = narrationOnly ? GmResponse.NarrationSchema : CurrentSchema(),
                Temperature = _options.GmTemperature,
                MaxTokens = _options.GmMaxTokens,
                McpServers = narrationOnly ? [] : _options.WorldTools,
                StableSystemPrefix = GmPrompts.StablePrefixLength(messages[0].Content, Language),
            };
            lastContent = await CompleteGmAsync(request, cancellationToken);

            List<string> errors;
            nets.Clear();
            if (GmResponse.TryParse(lastContent, out var parsed, out var parseError))
            {
                if (!narrationOnly && Adventure is not null)
                    parsed = AdventureActions.AdoptPlannedFight(parsed, Adventure, Session.Adventure!, _rules, _actions, Language, Session.World);
                if (narrationOnly && parsed.Actions.Count > 0)
                {
                    // Not worth a correction: the narration is kept, the actions are ignored.
                    var reason = new LocalizedText("Actions du MJ ignorées pendant le combat.", "GM actions ignored during the fight.");
                    warnings.Add(new GameOutput(GameOutputKind.Warning, reason));
                    Log(new ActionRejected(string.Join(", ", parsed.Actions.Select(a => a.Type)), reason));
                    parsed = parsed with { Actions = [] };
                }
                lastParsed = parsed;
                errors = ValidateAll(parsed.Actions);
                var repeated = parsed.Actions.Select(RepeatedReward).OfType<string>().ToList();
                errors.AddRange(repeated);
                nets.AddRange(repeated.Select(_ => GmAnswerRejected.RepeatedReward));
                if (!narrationOnly && Adventure is not null && AdventureActions.Resolve(parsed.Scene, Adventure, Session.Adventure!).Error is { } sceneError)
                    errors.Add(sceneError[Language]);
                if (!narrationOnly && Adventure is not null && AdventureActions.PlannedRoll(parsed.Check, Adventure, Session.Adventure!, _actions, Language).Error is { } checkError)
                    errors.Add(checkError[Language]);
                if (!narrationOnly && Adventure is not null && AdventureActions.PlannedFight(parsed.Fight, Adventure, Session.Adventure!, _rules, Language, Session.World).Error is { } fightError)
                    errors.Add(fightError[Language]);
                if (!narrationOnly && Adventure is not null && AdventureActions.PlannedRewards(parsed.Rewards, Adventure, Session.Adventure!, _actions, Language,
                    Session.World, parsed.Actions, _concluding).Error is { } rewardError)
                    errors.Add(rewardError[Language]);
                if (!narrationOnly && parsed.Actions.Select(a => a.Type).Where(PlannedOnly).Distinct().ToList() is { Count: > 0 } plannedOnly)
                    errors.Add(Language.Pick(
                        $"{string.Join(", ", plannedOnly)} : pendant cette aventure, cela ne vient que des récompenses prévues (champ « rewards », quand leur objectif est atteint) et des combats ; retire cette action.",
                        $"{string.Join(", ", plannedOnly)}: during this adventure, this only comes from the planned rewards (\"rewards\" field, once their objective is reached) and fights; remove this action."));
                if (!narrationOnly && parsed.Roll is { } rollValue &&!GmResponse.RollChoices(Language).Any(c => World.WorldState.SameName(c, rollValue)))
                    errors.Add(Language.Pick($"« roll » : « {rollValue} » n'est pas une valeur possible ({string.Join(", ", GmResponse.RollChoices(Language).Select(c => $"« {c} »"))})",
                        $"\"roll\": \"{rollValue}\" is not a possible value ({string.Join(", ", GmResponse.RollChoices(Language).Select(c => $"\"{c}\""))})"));
                if (!narrationOnly)
                    foreach (var decision in _decisions)
                        if (parsed.Decision(decision.Name) is { } value && decision.Find(value) is null)
                            errors.Add(Language.Pick($"« {decision.Name} » : « {value} » n'est pas une valeur possible ({string.Join(", ", decision.Choices.Select(c => $"« {c.Value} »"))})",
                                $"\"{decision.Name}\": \"{value}\" is not a possible value ({string.Join(", ", decision.Choices.Select(c => $"\"{c.Value}\""))})"));
                // A planned check or fight counts as an action: its narration would be dropped before the dice anyway.
                if (parsed.Narration.Length == 0 && DerivedActions(parsed).Count == 0)
                    errors.Add(Language.Pick("la narration est vide", "the narration is empty"));
                if (attempt == 1 && errors.Count == 0 && playerInput is not null
                    && Character.MissedIntent(playerInput, DecidedActions(parsed), parsed.Remaining ?? []) is { } missed)
                {
                    errors.Add(missed[Language]);
                    nets.Add(GmAnswerRejected.MissedIntent);
                }
                if (attempt == 1 && errors.Count == 0 && !narrationOnly && RepeatsPlannedReward(parsed) is { } repeatsReward)
                {
                    errors.Add(repeatsReward);
                    nets.Add(GmAnswerRejected.RepeatedReward);
                }
                // A fight lost here resumes against its survivors: not a repetition.
                bool lostHere = Session.LostEncounter is { } lost && lost.Chapter == Session.Story.CurrentChapter.Number && lost.Scene == Scene.Number;
                if (attempt == 1 && errors.Count == 0 && !narrationOnly && Adventure is not null && !lostHere
                    && AdventureActions.RepeatedFight(parsed, Adventure, Session.Adventure!, _rules, _actions, Language) is { } again)
                {
                    errors.Add(again[Language]);
                    nets.Add(GmAnswerRejected.RepeatedFight);
                }
                if (attempt == 1 && errors.Count == 0 && !narrationOnly && ItemAlreadyHeld(parsed) is { } held)
                {
                    errors.Add(held);
                    nets.Add(GmAnswerRejected.Continuity);
                }
                if (attempt == 1 && errors.Count == 0 && playerInput is not null
                    && ContinuityChecks.Missed(playerInput, parsed, DerivedActions(parsed), Session.World, Character.CarriedItems, Leaves(parsed)) is { } forgotten)
                {
                    errors.Add(forgotten[Language]);
                    nets.Add(GmAnswerRejected.Continuity);
                }
                if (attempt == 1 && errors.Count == 0 && !narrationOnly && Adventure is not null
                    && !DerivedActions(parsed).Any(a => _plannedTypes.Contains(a.Type))
                    // A scene change asked along with the rolls happens once their result is narrated (PendingScene).
                    && Session.Adventure!.PendingScene is null && _pendingScene is null
                    && AdventureActions.MissedSceneChange(Adventure, Session.Adventure!, parsed, Announced(parsed)) is { } departure)
                {
                    errors.Add(departure[Language]);
                    nets.Add(GmAnswerRejected.MissedSceneChange);
                }
                if (!rewardsAsked && attempt <= _options.MaxCorrections && errors.Count == 0 && !narrationOnly && MissedRewards(parsed) is { } unclaimed)
                {
                    rewardsAsked = true;
                    errors.Add(unclaimed);
                    nets.Add(GmAnswerRejected.MissedRewards);
                }
                if (errors.Count == 0)
                    return parsed;
            }
            else
            {
                lastParsed = null;
                errors = [Language.Pick("format invalide (", "invalid format (") + parseError + ")"];
            }

            Log(new GmAnswerRejected(attempt, errors, lastContent) { Nets = [.. nets] });
            Observer?.NarrationRetried();
            messages = [.. messages, LlmMessage.Assistant(lastContent), LlmMessage.User(GmPrompts.Correction(Language, errors))];
        }

        // Fallback: keep what can be kept rather than blocking the game.
        if (lastParsed is not null)
        {
            // Unknown types are dropped here; other invalid actions are rejected one by one when applied.
            var known = lastParsed.Actions.Where(a => _actions.Any(d => d.Type == a.Type)).ToList();
            foreach (var dropped in lastParsed.Actions.Except(known))
            {
                var reason = new LocalizedText($"Action inconnue ignorée : {dropped.Type}", $"Unknown action ignored: {dropped.Type}");
                warnings.Add(new GameOutput(GameOutputKind.Warning, reason));
                Log(new ActionRejected(dropped.Type, reason));
            }
            return lastParsed with { Actions = known };
        }

        warnings.Add(new GameOutput(GameOutputKind.Warning, new(
            "Le MJ n'a pas répondu dans le format attendu : sa réponse est affichée telle quelle et aucune action n'est appliquée.",
            "The GM did not answer in the expected format: its answer is shown as is and no action is applied.")));
        return new GmResponse(lastContent.Trim(), []);
    }

    /// <summary>One GM call; streamed when an observer follows the turn, so that the narration shows up as it is generated.</summary>
    private async Task<string> CompleteGmAsync(LlmRequest request, CancellationToken cancellationToken)
    {
        if (Observer is not { } observer)
            return (await _gm.CompleteAsync(request, cancellationToken)).Content;

        var content = new StringBuilder();
        // A roll or fight announced before the narration (planned check or fight, "roll" field): that narration is dropped
        // before the dice, so the player does not see it appear then vanish.
        var narration = new NarrationExtractor((name, value) => GmResponse.AnnouncesDice(name, value, Language));
        bool withheld = false;
        await foreach (var chunk in _gm.StreamAsync(request, cancellationToken))
        {
            content.Append(chunk);
            if (narration.Feed(chunk) is { Length: > 0 } text)
                observer.NarrationDelta(text);
            if (narration.Withheld && !withheld)
            {
                withheld = true;
                observer.NarrationWithheld();
            }
        }
        return content.ToString();
    }

    /// <summary>
    /// Error messages for the GM (in the game's language). World actions are checked in order on a copy of the world,
    /// so that an answer may create an NPC and update it right away.
    /// </summary>
    private List<string> ValidateAll(IReadOnlyList<GmAction> actions)
    {
        var errors = new List<string>();
        var world = Session.World.Clone();
        foreach (var action in actions)
        {
            LocalizedText? error;
            if (WorldActions.Types.Contains(action.Type))
            {
                error = WorldActions.Validate(action, world, Character);
                if (error is null && action.Type == WorldActions.Travel && WorldActions.PaceOf(action, _paces) is null)
                    error = LocalizedText.Create(l => l.Pick($"allure inconnue « {action.GetString(WorldActions.PaceParameter)} » : ", $"unknown pace \"{action.GetString(WorldActions.PaceParameter)}\": ")
                        + string.Join(", ", _paces.Select(p => p.Name[l])));
                if (error is null && action.Type is not (WorldActions.EndScene or WorldActions.EndChapter))
                    WorldActions.Apply(action, world);
            }
            else if (_actions.Any(a => a.Type == action.Type))
            {
                var (actor, _, actorError) = ActorOf(action);
                error = actorError ?? actor!.Validate(action);
            }
            else
            {
                errors.Add(Language.Pick($"action inconnue « {action.Type} »", $"unknown action \"{action.Type}\""));
                continue;
            }
            if (error is not null)
                errors.Add($"{action.Type} : {error[Language]}");
        }
        return errors;
    }

    /// <summary>The answer's actions plus those the engine derives from its planned check and fight fields.</summary>
    private List<GmAction> DerivedActions(GmResponse response)
    {
        var actions = response.Actions.ToList();
        if (Adventure is null)
            return actions;
        if (AdventureActions.PlannedRoll(response.Check, Adventure, Session.Adventure!, _actions, Language, out _).Roll is { } roll)
            actions.Add(roll);
        if (AdventureActions.PlannedFight(response.Fight, Adventure, Session.Adventure!, _rules, Language, out _, Session.World).Actions is { } fight)
            actions.AddRange(fight);
        return actions;
    }

    /// <summary>
    /// <see cref="DerivedActions"/> plus the actions of the system's decision fields (a rest chosen in "rest"), for the
    /// rule system's check of a forgotten intent.
    /// </summary>
    private List<GmAction> DecidedActions(GmResponse response)
    {
        var actions = DerivedActions(response);
        foreach (var decision in _decisions)
            if (decision.Find(response.Decision(decision.Name))?.Action is { } action && actions.All(a => a.Type != action.Type))
                actions.Add(action);
        return actions;
    }

    /// <summary>Whether the answer takes the character away: to another adventure scene, or another place.</summary>
    private bool Leaves(GmResponse response) =>
        Adventure is not null && AdventureActions.Resolve(response.Scene, Adventure, Session.Adventure!).Next is not null
        || response.Actions.Any(a => a.Type is WorldActions.ChangeLocation or WorldActions.Travel);

    /// <summary>
    /// What the player announced in the current scene: their last input and the intents listed since (by this answer and the
    /// earlier ones); empty when the player has not spoken in this scene yet.
    /// </summary>
    private List<string> Announced(GmResponse answer)
    {
        var input = Scene.Transcript.LastOrDefault(e => e.Role == TranscriptRole.Player)?.Content;
        if (input is null)
            return [];
        return [input, .. answer.Intents ?? [], .. AnswersSincePlayerInput().SelectMany(a => a.Intents ?? [])];
    }

    /// <summary>The GM's answers in the current scene since the player's last input.</summary>
    private List<GmResponse> AnswersSincePlayerInput()
    {
        var answers = new List<GmResponse>();
        for (int i = Scene.Transcript.Count - 1; i >= 0 && Scene.Transcript[i].Role != TranscriptRole.Player; i--)
            if (Scene.Transcript[i].Role == TranscriptRole.GameMaster && GmResponse.TryParse(Scene.Transcript[i].Content, out var answer, out _))
                answers.Add(answer);
        return answers;
    }

    /// <summary>
    /// What may bring back an NPC who is not with the character: the current scene's transcript and the summary of the scene
    /// before it (the GM continues from it).
    /// </summary>
    private List<string> PartyContext()
    {
        var context = Scene.Transcript.Select(e => e.Content).ToList();
        if (Session.Story.CurrentChapter.Scenes.LastOrDefault(s => s != Scene && s.Summary is not null)?.Summary is { } previous)
            context.Add(previous);
        return context;
    }

    /// <summary>
    /// In a game with companions, an action a companion may do gets the required parameter "by": who acts (the character
    /// or a companion, by name).
    /// </summary>
    private GmActionDefinition WithActor(GmActionDefinition action) => !action.CompanionsMayAct || Session.Companions.Count == 0 ? action : action with
    {
        Parameters =
        [
            new GmActionParameter(GmAction.ActorParameter,
                GmSchema.Enum([Character.Name, .. _companions.Select(c => c.Character.Name)]),
                new("qui agit : le personnage, ou le compagnon à qui le joueur le demande (ses propres compétences et ressources sont utilisées)",
                    "who acts: the character, or the companion the player asks to (their own abilities and resources are used)")),
            .. action.Parameters,
        ],
    };

    /// <summary>
    /// Who does a system action: the companion named by its "by" parameter, or the character. Null with an error when it
    /// names someone else or a dead companion.
    /// </summary>
    private (IPlayerCharacter? Actor, Companion? Companion, LocalizedText? Error) ActorOf(GmAction action)
    {
        if (_companions.Count == 0 || action.GetText(GmAction.ActorParameter) is not { } name || World.WorldState.SameName(name, Character.Name))
            return (Character, null, null);
        var companion = _companions.FirstOrDefault(c => World.WorldState.SameName(c.Character.Name, name));
        if (companion is null)
            return (null, null, LocalizedText.Create(l => l.Pick(
                $"« {name} » n'est ni le personnage ni un de ses compagnons ({string.Join(", ", _companions.Select(c => c.Character.Name))}).",
                $"\"{name}\" is neither the character nor one of their companions ({string.Join(", ", _companions.Select(c => c.Character.Name))}).")));
        if (companion.Character.IsDead)
            return (null, null, LocalizedText.Create(l => l.Pick($"{companion.Character.Name} est mort.", $"{companion.Character.Name} is dead.")));
        return (companion.Character, companion, null);
    }

    /// <summary>"Mira — …": what a companion did, for the player and the GM.</summary>
    private static LocalizedText Done(Companion? companion, LocalizedText text) =>
        companion is null || text == LocalizedText.Empty ? text : LocalizedText.Create(l => $"{companion.Character.Name} — {text[l]}");

    private static GmActionResult Done(Companion? companion, GmActionResult result) => companion is null ? result : result switch
    {
        GmActionApplied applied => applied with { Note = Done(companion, applied.Note), GmReport = applied.GmReport is { } report ? Done(companion, report) : null },
        GmRollRequired roll => roll with { Description = Done(companion, roll.Description) },
        GmActionRejected rejected => rejected with { Reason = Done(companion, rejected.Reason) },
        _ => result,
    };

    /// <summary>The answer schema; during an adventure scene with exits, it requires the "scene" field.</summary>
    private LlmJsonSchema CurrentSchema()
    {
        if (Adventure is null)
            return _schema;
        var scenes = AdventureActions.SceneChoices(Adventure, Session.Adventure!, Language);
        var checks = AdventureActions.CheckChoices(Adventure, Session.Adventure!, Language);
        var fights = AdventureActions.FightChoices(Adventure, Session.Adventure!, _rules, Language, Session.World);
        var rewards = AdventureActions.RewardChoices(Adventure, Session.Adventure!, Language, _concluding);
        // Actions only planned rewards grant (XP) are left out of the schema while they are forbidden.
        bool forbidden = _actions.Any(a => PlannedOnly(a.Type));
        return scenes is null && checks is null && fights is null && rewards is null && !forbidden ? _schema
            : GmResponse.Schema(_actions.Where(a => !PlannedOnly(a.Type)), scenes, checks, fights, _decisions, _options.SuggestActions, GmResponse.RollChoices(Language), rewards);
    }

    /// <summary>System prompt, then the current scene as a conversation (consecutive messages of the same role merged).</summary>
    /// <param name="reminder">Replaces the usual reminder appended to the last message.</param>
    private List<LlmMessage> BuildMessages(string? reminder = null)
    {
        Perceive();
        var messages = new List<LlmMessage> { LlmMessage.System(GmPrompts.System(Session, _rules, Character, [.. _actions.Where(a => !PlannedOnly(a.Type))], Adventure, _options.SuggestActions, _options.WorldTools.Count > 0)) };
        foreach (var entry in Scene.Transcript)
        {
            var (role, content) = entry.Role == TranscriptRole.GameMaster
                ? (LlmRole.Assistant, entry.Content)
                : (LlmRole.User, entry.Content);
            if (messages.Count > 1 && messages[^1].Role == role)
                messages[^1] = messages[^1] with { Content = messages[^1].Content + "\n\n" + content };
            else
                messages.Add(new LlmMessage(role, content));
        }

        // The conversation must start and end with a user message.
        var continuation = $"{GmPrompts.EngineTag(Language)} {Language.Pick("La partie continue.", "The game goes on.")}";
        if (messages.Count == 1 || messages[1].Role != LlmRole.User)
            messages.Insert(1, LlmMessage.User(continuation));
        if (messages[^1].Role != LlmRole.User)
            messages.Add(LlmMessage.User(continuation));
        if (reminder is null)
        {
            reminder = GmPrompts.Reminder(Language, Character.Name, _options.SuggestActions);
            if (_rules.GmReminder[Language] is { Length: > 0 } systemReminder)
                reminder += " " + systemReminder;
            foreach (var decision in _decisions)
                reminder += " " + decision.Instruction;
            if (Adventure is not null && AdventureActions.Reminder(Adventure, Session.Adventure!, Language, AdventureSceneInputs()) is { Length: > 0 } adventureReminder)
                reminder += " " + adventureReminder;
            if (Character.Situation[Language] is { Length: > 0 } situation)
                reminder += " " + situation;
            if (GmPrompts.Party(Session.World, Language, PartyContext()) is { Length: > 0 } party)
                reminder += " " + party;
        }
        messages[^1] = messages[^1] with { Content = messages[^1].Content + "\n\n" + reminder };
        return messages;
    }

    /// <param name="duration">How long the scene lasted according to the GM (end_scene's "duration"), in minutes; null: an
    /// hour (<see cref="GameTime.DefaultSceneMinutes"/>). The scene lasts at least what the engine counted in it (rests, journeys).</param>
    private async Task EndSceneAsync(TurnOutputs outputs, string? title, bool endChapter, CancellationToken cancellationToken, int? duration = null)
    {
        var scene = Scene;
        int lasted = Math.Max(duration ?? GameTime.DefaultSceneMinutes, scene.Elapsed);
        if (lasted > scene.Elapsed && PassTime(lasted - scene.Elapsed, uncertain: true) is { } ended && ended != LocalizedText.Empty)
            outputs.Add(new GameOutput(GameOutputKind.Note, ended));
        // Without a title (a scene grown too long): the written adventure's current scene names it, else its number.
        if (string.IsNullOrWhiteSpace(title) && Adventure is not null && Session.Adventure is { Completed: false } progress)
            title = Adventure.FindScene(progress.SceneId)?.Title[Language];
        scene.Title = string.IsNullOrWhiteSpace(title) ? Language.Pick($"Scène {scene.Number}", $"Scene {scene.Number}") : title.Trim();
        scene.Summary = await SummarizeAsync(GmPrompts.SceneToSummarize(Language, scene, Character.Name), cancellationToken);
        Log(new SceneEnded(scene.Number, scene.Title, scene.Summary));
        outputs.Add(new GameOutput(GameOutputKind.Note, new($"Fin de la scène « {scene.Title} ».", $"End of scene \"{scene.Title}\".")));

        if (endChapter)
            await EndChapterOfEndedSceneAsync(outputs, Session.Story.CurrentChapter, scene.Title, cancellationToken);
        else
        {
            Session.Story.StartScene();
            await CondenseScenesAsync(cancellationToken);
        }
    }

    /// <summary>Summarizes and ends <paramref name="chapter"/> (its last scene is ended), then starts the next chapter.</summary>
    private async Task EndChapterOfEndedSceneAsync(TurnOutputs outputs, Chapter chapter, string? title, CancellationToken cancellationToken)
    {
        chapter.Title = string.IsNullOrWhiteSpace(title) ? chapter.Scenes[^1].Title : title.Trim();
        chapter.Summary = await SummarizeAsync(GmPrompts.ChapterToSummarize(Language, chapter), cancellationToken);
        Log(new ChapterEnded(chapter.Number, chapter.Title!, chapter.Summary));
        outputs.Add(new GameOutput(GameOutputKind.Note, new($"Fin du chapitre « {chapter.Title} ».", $"End of chapter \"{chapter.Title}\".")));
        Session.Story.StartChapter();
        await CondenseChaptersAsync(cancellationToken);
    }

    /// <summary>Folds the oldest scene summaries of a long chapter into its digest (<see cref="StoryMemory"/>).</summary>
    private async Task CondenseScenesAsync(CancellationToken cancellationToken)
    {
        var chapter = Session.Story.CurrentChapter;
        var scenes = StoryMemory.ScenesToFold(chapter);
        if (scenes.Count == 0 || await CondenseAsync(GmPrompts.ScenesToCondense(Language, chapter.Digest, scenes), cancellationToken) is not { } digest)
            return;
        var first = scenes[0].Number;
        chapter.Digest = digest;
        chapter.DigestedScenes += scenes.Count;
        Log(new StoryCondensed(Chapters: false, first, scenes[^1].Number, digest));
    }

    /// <summary>Folds the oldest chapter summaries into the chronicle (<see cref="StoryMemory"/>).</summary>
    private async Task CondenseChaptersAsync(CancellationToken cancellationToken)
    {
        var story = Session.Story;
        var chapters = StoryMemory.ChaptersToFold(story);
        if (chapters.Count == 0 || await CondenseAsync(GmPrompts.ChaptersToCondense(Language, story.Chronicle, chapters), cancellationToken) is not { } chronicle)
            return;
        story.Chronicle = chronicle;
        story.ChronicledChapters += chapters.Count;
        Log(new StoryCondensed(Chapters: true, 1, chapters[^1].Number, chronicle));
    }

    /// <summary>The summarizer's condensed text, or null when it gave none (the summaries stay as they are).</summary>
    private async Task<string?> CondenseAsync(string text, CancellationToken cancellationToken)
    {
        var request = new LlmRequest([LlmMessage.System(GmPrompts.CondenseSystem(Language)), LlmMessage.User(text)])
        {
            Temperature = _options.SummaryTemperature,
            MaxTokens = _options.SummaryMaxTokens,
        };
        var condensed = (await _summarizer.CompleteAsync(request, cancellationToken)).Content.Trim();
        return condensed.Length > 0 ? condensed : null;
    }

    private async Task<string> SummarizeAsync(string text, CancellationToken cancellationToken)
    {
        var request = new LlmRequest([LlmMessage.System(GmPrompts.SummarizerSystem(Language)), LlmMessage.User(text)])
        {
            Temperature = _options.SummaryTemperature,
            MaxTokens = _options.SummaryMaxTokens,
        };
        var summary = (await _summarizer.CompleteAsync(request, cancellationToken)).Content.Trim();
        return summary.Length > 0 ? summary : Language.Pick("(résumé indisponible)", "(summary unavailable)");
    }

    /// <summary>
    /// The light where the character is: the current adventure scene's own light (<see cref="AdventureScene.Light"/>) until it
    /// is given to the place reached in the scene, else the current place's (bright when no place is set).
    /// </summary>
    public LightLevel CurrentLight =>
        Adventure is not null && Session.Adventure is { Completed: false } progress && progress.LitScene != progress.SceneId
            && Adventure.FindScene(progress.SceneId)?.Light is { } sceneLight
            ? sceneLight
            : Session.World.CurrentLocation?.Light ?? LightLevel.Bright;

    /// <summary>
    /// Moves the game clock by <paramref name="minutes"/> (counted in the current scene's duration unless
    /// <paramref name="inScene"/> is false) and lets the character's effects run out (<see cref="IPlayerCharacter.TimePasses"/>).
    /// Returns what ended.
    /// </summary>
    /// <param name="uncertain">The rest of a scene's duration, when it ends (<see cref="IPlayerCharacter.TimePasses"/>).</param>
    private LocalizedText PassTime(int minutes, bool inScene = true, bool uncertain = false)
    {
        if (minutes <= 0)
            return LocalizedText.Empty;
        Session.Story.Time += minutes;
        if (inScene)
            Scene.Elapsed += minutes;
        var ended = Character.TimePasses(minutes, uncertain);
        Sync();
        return ended;
    }

    /// <summary>The journey of a travel action, planned along the known way from the current place (before the move).</summary>
    private Journey? PlanJourney(GmAction action)
    {
        if (Session.World.CurrentLocation is not { } here || action.GetText("to") is not { } to || Session.World.FindLocation(to) is not { } target
            || Session.World.Route(here, target) is not { } stages)
            return null;
        return Journey.Plan(stages, WorldActions.PaceOf(action, _paces) ?? _paces[0]);
    }

    /// <summary>
    /// The character made <paramref name="journey"/>: what it is (duration, pace), what it cost the party (the rule system's
    /// nights of rest, fatigue), then the clock moves. Returns the lines for the player and the GM.
    /// </summary>
    private List<LocalizedText> Travel(Journey journey)
    {
        var lines = new List<LocalizedText>();
        if (journey.Describe() is { } text && text[Language].Length > 0)
            lines.Add(text);
        if (journey.Days.Count == 0)
            return lines;
        if (Character.Travel(journey, _random) is { } cost && cost[Language].Length > 0)
            lines.Add(cost);
        Sync();
        long arrival = Session.Story.Time + journey.Elapsed;
        lines.Add(LocalizedText.Create(l => l.Pick("Arrivée : ", "Arrival: ") + GameTime.Describe(arrival)[l] + "."));
        if (PassTime(journey.Elapsed) is { } ended && ended != LocalizedText.Empty)
            lines.Add(ended);
        return lines;
    }

    /// <summary>Tells the character where it is and how lit it is (<see cref="IPlayerCharacter.Perceive"/>).</summary>
    private LocalizedText Perceive()
    {
        var surroundings = new Surroundings(Session.World.CurrentLocationId, CurrentLight);
        // Companions are where the character is (what they notice is not told).
        foreach (var companion in _companions.Where(c => !c.Character.IsDead))
            companion.Character.Perceive(surroundings);
        return Character.Perceive(surroundings);
    }

    /// <summary>
    /// After the character moved during an adventure scene with its own light: the place reached takes it, once per scene
    /// (the GM may change it afterwards with update_location).
    /// </summary>
    private void LightScenePlace()
    {
        if (Adventure is null || Session.Adventure is not { Completed: false } progress || progress.LitScene == progress.SceneId
            || Adventure.FindScene(progress.SceneId)?.Light is not { } light || Session.World.CurrentLocation is not { } place)
            return;
        place.Light = light;
        progress.LitScene = progress.SceneId;
    }

    /// <summary>
    /// Puts the current adventure scene's items (<see cref="AdventureScene.Items"/>) in its place, once per scene: its world
    /// place when it has one, else (<paramref name="atCurrentPlace"/>) the place the character reached or is at in the scene.
    /// </summary>
    private void FurnishScene(bool atCurrentPlace)
    {
        if (Adventure is null || Session.Adventure is not { Completed: false } progress || progress.Furnished.Contains(progress.SceneId)
            || Adventure.FindScene(progress.SceneId) is not { Items.Count: > 0 } scene)
            return;
        var place = scene.Place is { } id ? Session.World.LocationById(id) : null;
        if (place is null && atCurrentPlace)
            place = Session.World.CurrentLocation;
        if (place is null)
            return;
        var checkOnly = scene.Checks.SelectMany(c => c.Reveals ?? []).ToHashSet(StringComparer.Ordinal);
        place.Furnish(scene.Items, Language, checkOnly, id => Adventure.FindNpc(id)?.Name[Language] ?? Session.World.Npcs.FirstOrDefault(n => n.SourceId == id)?.Name);
        progress.Furnished.Add(scene.Id);
    }

    /// <summary>Makes hidden items found; the text for the GM (<paramref name="format"/> with the items for {0}), logged.</summary>
    private string Reveal(IReadOnlyList<(Location Place, PlacedItem Item)> found, string format)
    {
        foreach (var (place, item) in found)
            place.Items[place.Items.IndexOf(item)] = item with { Hidden = false, CheckOnly = false };
        Log(new ItemsFound(FoundNote(found)));
        return GmPrompts.EngineTag(Language) + " " + string.Format(format, string.Join(", ", found.Select(f => GmPrompts.PlacedItemLabel(f.Item))));
    }

    private static LocalizedText FoundNote(IReadOnlyList<(Location Place, PlacedItem Item)> found)
    {
        var names = string.Join(", ", found.Select(f => GmPrompts.PlacedItemLabel(f.Item)));
        return new($"Découverte : {names}", $"Found: {names}");
    }

    /// <summary>Copies the mutable runtime state (character, dice) back into the session before it is saved.</summary>
    private void Sync()
    {
        Perceive();
        Session.Character = Character.Save();
        SyncCompanions();
        Session.Encounter = Encounter?.Save();
        Session.Random = _random.GetState();
    }

    /// <summary>
    /// Saves the companions and keeps their NPCs up to date: summary (hit points…), and death when the rules killed them (the
    /// NPC dies and leaves the party; the GM learns it from the encounter's report).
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
        }
    }

    private void Log(GameEvent gameEvent) => Session.Log.Add(gameEvent with { Turn = Session.Turn });

    /// <summary>The player is free to act (no pending roll, no encounter, alive): what was left for later is offered then.</summary>
    public bool AwaitsPlayer => Session.PendingRolls.Count == 0 && Encounter is null && !IsOver;

    /// <summary>The turn's outcome; shows what the GM left for later in the player's input once the player may act again.</summary>
    private TurnOutcome Finish(TurnOutputs outputs)
    {
        // The system's suggestions first (lighting a lamp in the dark…), unless the GM already made them.
        if (AwaitsPlayer)
        {
            Perceive();
            foreach (var suggested in Character.SuggestedInputs.Reverse())
                if (!Session.Suggestions.Any(s => World.WorldState.SameName(s, suggested[Language])))
                    Session.Suggestions.Insert(0, suggested[Language]);
        }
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
