using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Rpg.AI;
using Rpg.Contracts;
using Rpg.Game;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.Storage;
using Rpg.Localization;
using Rpg.Server.Data;

namespace Rpg.Server;

/// <summary>
/// Runs games for the web client. Every request loads the game from its save, runs the engine and saves it back,
/// under a per-game lock (a GM call can take a minute): a failed model call leaves the save untouched.
/// Each instance works for one account (<see cref="GameHostFactory.For"/>): its games, characters and content are in
/// "&lt;saves&gt;/&lt;system id&gt;/accounts/&lt;account id&gt;/" (<see cref="AccountSaves"/>), so another account's game is simply unknown.
/// </summary>
public sealed partial class GameHost(IEnumerable<IGameRules> rules, IModelSet models, IConfiguration configuration,
    AdminSettingsStore admin, LlmTraceStore traces, int accountId, Func<AccountQuotas>? quotas = null, RecentErrors? errors = null)
{
    /// <summary>One lock per game file, shared by every instance (one per request).</summary>
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Locks = new();

    public int AccountId { get; } = accountId;

    /// <summary>Configuration "Saves", else RPG_SAVES_DIR, else "saves" (relative to the working directory, like the CLI).</summary>
    public string SavesDirectory { get; } = SavesOf(configuration);

    public static string SavesOf(IConfiguration configuration) =>
        configuration["Saves"] ?? Environment.GetEnvironmentVariable("RPG_SAVES_DIR") ?? "saves";

    public IGameRules Rules(string systemId) =>
        rules.FirstOrDefault(r => r.SystemId == systemId)
        ?? throw new LocalizedException($"Système inconnu ou non jouable : {systemId}.", $"Unknown or unplayable system: {systemId}.");

    /// <summary>The account's saves directory for the system (laid out like the CLI's system directory).</summary>
    private string SystemDirectory(string systemId) => AccountSaves.Directory(SavesDirectory, Rules(systemId).SystemId, AccountId);

    /// <summary>Limits of the account (set in ORACLE Server).</summary>
    private AccountQuotas Quotas => quotas?.Invoke() ?? new AccountQuotas();

    private static LocalizedException QuotaReached(int limit, string french, string english) => new(
        $"Limite atteinte : {limit} {french} au plus par compte. Supprimez-en pour en créer d’autres.",
        $"Limit reached: {limit} {english} at most per account. Delete some to create others.");

    /// <summary>The LLM traces are kept per account and game.</summary>
    private string TraceScope(string systemId) => $"{AccountId}/{Rules(systemId).SystemId}";

    /// <summary>Where the account keeps its games, characters and content for a system: the only place that decides it.</summary>
    private IDocumentStore Store(string systemId) => new FileDocumentStore(SystemDirectory(systemId));

    private GameRepository Games(string systemId) => new(Store(systemId));

    public IReadOnlyList<GameSummaryDto> List(string systemId)
    {
        var games = Games(systemId);
        var adventures = Rules(systemId).Adventures;
        return games.ListWithDates()
            .Select(saved =>
            {
                var g = saved.Game;
                return new GameSummaryDto(g.Id, g.Title, g.Language.Code(), g.Turn, g.Story.SceneCount, g.World.CurrentLocation?.Name,
                    saved.Updated,
                    g.Adventure is { } progress
                        ? (g.Setting?.FindAdventure(progress.AdventureId) ?? adventures.FirstOrDefault(a => a.Id == progress.AdventureId))?.Title[g.Language]
                        : null,
                    g.Setting?.Campaign?.Title[g.Language]);
            })
            .OrderByDescending(g => g.LastPlayed)
            .ToList();
    }

    public GameStateDto Create(string systemId, NewGameRequest request, Language requestLanguage)
    {
        var gameRules = Rules(systemId);
        if (List(systemId).Count >= Quotas.Games)
            throw QuotaReached(Quotas.Games, "parties", "games");
        var store = gameRules.Characters(Store(systemId));
        var character = store.Load(request.CharacterId);
        var companions = (request.Companions ?? []).Select(c => new NewCompanion(store.Load(c.CharacterId), string.IsNullOrWhiteSpace(c.Tactics) ? null : c.Tactics)).ToList();
        var language = request.Language is null ? requestLanguage
            : Languages.TryParse(request.Language, out var parsed) ? parsed
            : throw new LocalizedException($"Langue inconnue : {request.Language}.", $"Unknown language: {request.Language}.");
        var (setting, adventure) = Library(systemId).Setup(request.WorldId, request.CampaignId, request.AdventureId);
        var title = string.IsNullOrWhiteSpace(request.Title)
            ? setting?.Campaign?.Title[language] ?? adventure?.Title[language] ?? setting?.Adventures.FirstOrDefault()?.Title[language] ?? character.Name
            : request.Title.Trim();
        var games = Games(systemId);
        var session = GameSession.Create(games.NewId(title), title, gameRules, character, language,
            request.Seed ?? (ulong)Random.Shared.NextInt64(), string.IsNullOrWhiteSpace(request.Premise) ? null : request.Premise.Trim(), adventure, setting, companions);
        games.Save(session);
        return State(Engine(session, gameRules), requestLanguage, games);
    }

    public Task<GameStateDto> GetAsync(string systemId, string id, Language language) =>
        WithGameAsync(systemId, id, (engine, games) => Task.FromResult(State(engine, language, games)));

    /// <summary>The campaign glossary of the game: what the character knows of its places and NPCs.</summary>
    public Task<CampaignGlossaryDto> CampaignGlossaryAsync(string systemId, string id, Language language) =>
        WithGameAsync(systemId, id, (engine, _) => Task.FromResult(CampaignGlossary(Rpg.Game.World.CampaignGlossary.Of(engine.Session.World), language)));

    public void Delete(string systemId, string id)
    {
        var games = Games(systemId);
        games.Delete(games.Find(CheckId(id)));
        traces.Clear(TraceScope(systemId), id);
    }

    /// <summary>The model calls recorded for the game (administration), oldest turn first.</summary>
    public IReadOnlyList<LlmTraceTurnDto> LlmTrace(string systemId, string id, Language language) =>
        traces.Turns(TraceScope(systemId), CheckId(id)).Select(t => t.ToDto(language)).ToList();

    /// <summary>The GM narrates the opening scene of a new game.</summary>
    public Task<GameTurnResponse> StartAsync(string systemId, string id, Language language, CancellationToken ct, IGameObserver? observer = null) =>
        TurnAsync(systemId, id, language, observer, "start", null, engine => engine.StartAsync(ct));

    /// <summary>The player's input: a message to the GM, or a command during an encounter.</summary>
    public Task<GameTurnResponse> InputAsync(string systemId, string id, string text, Language language, CancellationToken ct, IGameObserver? observer = null) =>
        TurnAsync(systemId, id, language, observer, "input", text, engine => engine.Encounter is not null ? engine.ActAsync(text, ct) : engine.PlayAsync(text, ct));

    /// <summary>Rolls the pending rolls; the GM narrates the results.</summary>
    public Task<GameTurnResponse> RollAsync(string systemId, string id, Language language, CancellationToken ct, IGameObserver? observer = null) =>
        TurnAsync(systemId, id, language, observer, "roll", null, engine => engine.RollAsync(ct));

    /// <summary>The next question of the character's pending choices (e.g. after gaining a level).</summary>
    public Task<CreationStepDto> ChoiceStepAsync(string systemId, string id, IReadOnlyList<IReadOnlyList<string>> answers, Language language) =>
        WithGameAsync(systemId, id, (engine, _) => Task.FromResult(StepDto(
            (engine.Character.PendingChoices ?? throw new LocalizedException("Aucun choix à faire pour ce personnage.", "This character has no choice to make."))
                .Next(answers), language)));

    /// <summary>Applies the answers to the character's pending choices (no GM call).</summary>
    public Task<GameTurnResponse> ChooseAsync(string systemId, string id, IReadOnlyList<IReadOnlyList<string>> answers, Language language) =>
        TurnAsync(systemId, id, language, null, "choices", null, engine => Task.FromResult(engine.Choose(answers)));

    /// <summary>The ready-made tactics of the system's companions (empty: no companions).</summary>
    public IReadOnlyList<CompanionTacticsDto> CompanionTactics(string systemId, Language language) =>
        Rules(systemId).CompanionTactics.Select(t => new CompanionTacticsDto(t.Id, t.Name[language], t.Description[language])).ToList();

    /// <summary>Changes how a companion of the game fights (no GM call).</summary>
    public Task<GameStateDto> SetCompanionTacticsAsync(string systemId, string id, string companion, string tactics, Language language) =>
        WithGameAsync(systemId, id, (engine, games) =>
        {
            engine.SetCompanionTactics(companion, tactics);
            games.Save(engine.Session);
            return Task.FromResult(State(engine, language, games));
        });

    /// <summary>A command on the character outside encounters (equip an item…; no GM call).</summary>
    public Task<GameTurnResponse> CommandAsync(string systemId, string id, string command, Language language) =>
        TurnAsync(systemId, id, language, null, "command", command, engine => Task.FromResult(engine.CharacterCommand(command)));

    /// <summary>The engine moves a stalled adventure scene on (<see cref="GameEngine.ProgressOptions"/>), as the player asked.</summary>
    public Task<GameTurnResponse> ProgressAsync(string systemId, string id, string option, Language language, CancellationToken ct, IGameObserver? observer = null) =>
        TurnAsync(systemId, id, language, observer, "progress", option, engine => engine.ForceProgressAsync(option, ct));

    /// <summary>
    /// Undoes the game's last turn (the GM's last answer, a roll, a fight command…): state, dice and memory as they were
    /// before it. Possible any time, also once the game is over.
    /// </summary>
    public Task<UndoResponse> UndoAsync(string systemId, string id, Language language) =>
        WithGameAsync(systemId, id, (_, games) =>
        {
            var (session, input) = games.Undo(CheckId(id))
                ?? throw new LocalizedException("Rien à annuler dans cette partie.", "Nothing to undo in this game.");
            return Task.FromResult(new UndoResponse(State(Engine(session, Rules(systemId)), language, games), input));
        });

    /// <param name="observer">Follows the turn as it is played (streaming to the web client).</param>
    /// <param name="kind">What the turn is, for the record of the model calls (administration).</param>
    private Task<GameTurnResponse> TurnAsync(string systemId, string id, Language language, IGameObserver? observer,
        string kind, string? input, Func<GameEngine, Task<TurnOutcome>> turn) =>
        WithGameAsync(systemId, id, async (engine, games) =>
        {
            engine.Observer = observer;
            // The save before the turn, kept to undo it.
            var before = GameRepository.Serialize(engine.Session);
            int eventsBefore = engine.Session.Log.Count;
            TurnOutcome outcome;
            try
            {
                outcome = await turn(engine);
            }
            catch (InvalidOperationException ex)
            {
                // Engine state errors (game already started, no pending roll…): the client is out of date.
                throw new LocalizedException(
                    $"Action impossible dans l’état actuel de la partie ({ex.Message}). Rechargez la page.",
                    $"Not possible in the current state of the game ({ex.Message}). Reload the page.");
            }
            games.Save(engine.Session, before, eventsBefore);
            return new GameTurnResponse(Outputs(outcome.Outputs, language, engine.Rules), State(engine, language, games));
        }, kind, input);

    /// <param name="traceKind">Not null: a turn whose model calls are recorded when the administration asks for it.</param>
    private async Task<T> WithGameAsync<T>(string systemId, string id, Func<GameEngine, GameRepository, Task<T>> action,
        string? traceKind = null, string? traceInput = null)
    {
        var gameRules = Rules(systemId);
        var games = Games(systemId);
        var gameLock = Locks.GetOrAdd(Path.GetFullPath(Path.Combine(SystemDirectory(systemId), "games", CheckId(id))), _ => new SemaphoreSlim(1, 1));
        await gameLock.WaitAsync();
        var trace = traceKind is not null && admin.Current.ShowLlmTrace ? traces.Begin(TraceScope(systemId), id, traceKind, traceInput) : null;
        try
        {
            return await action(Engine(games.Find(id), gameRules, trace), games);
        }
        catch (Exception ex)
        {
            errors?.Add(AccountId, ex);
            if (trace is not null)
                trace.Error = ex;
            throw;
        }
        finally
        {
            if (trace is not null)
                traces.DropIfEmpty(TraceScope(systemId), id, trace);
            gameLock.Release();
        }
    }

    /// <summary>Configuration "Game:SuggestActions" (default true): the GM suggests 2 or 3 next actions in each answer;
    /// "Game:CheckSceneRewards" (default false): leaving an adventure scene, the GM applies its forgotten rewards;
    /// "Game:GenerateScenes" (default false): out of an adventure's frame, the author model writes a scene;
    /// "Game:Quality" (low or medium, default medium): how much the engine asks of the GM model (<see cref="GmQuality"/>).</summary>
    private readonly GameEngineOptions _engineOptions = new()
    {
        SuggestActions = configuration.GetValue("Game:SuggestActions", true),
        CheckSceneRewards = configuration.GetValue("Game:CheckSceneRewards", false),
        GenerateScenes = configuration.GetValue("Game:GenerateScenes", false),
        Quality = GmQualities.Parse(configuration.GetValue<string>("Game:Quality")) ?? GmQuality.Medium,
    };

    /// <param name="trace">Records the model calls of the turn.</param>
    private GameEngine Engine(GameSession session, IGameRules gameRules, LlmTraceTurn? trace = null)
    {
        if (trace is null)
            return new(session, gameRules, models, _engineOptions);
        // A summarizer sharing the game master's model is the same provider: its calls are traced with the game master's.
        var gm = models.For(ModelRole.GameMaster);
        var summarizer = models.For(ModelRole.Summarizer);
        return new(session, gameRules,
            new ModelSet(trace.Record(gm, "gm"), ReferenceEquals(summarizer, gm) ? null : trace.Record(summarizer, "summarizer")), _engineOptions);
    }

    /// <summary>Game ids are slugs: anything else could reach files outside the saves directory.</summary>
    private static string CheckId(string id) => IdPattern().IsMatch(id)
        ? id
        : throw new LocalizedException($"Identifiant de partie invalide : « {id} ».", $"Invalid game id: \"{id}\".");

    [GeneratedRegex(@"^[\p{Ll}\p{Lo}\p{Nd}][\p{Ll}\p{Lo}\p{Nd}-]{0,99}$")]
    private static partial Regex IdPattern();
}

/// <summary>Creates the <see cref="GameHost"/> of an account (registered scoped for the signed-in account of a request).</summary>
public sealed class GameHostFactory(IEnumerable<IGameRules> rules, IAccountModels models, IConfiguration configuration, ServerSettingsService serverSettings,
    AdminSettingsStore admin, LlmTraceStore traces, RecentErrors errors)
{
    public GameHost For(int accountId) => new(rules, models.For(accountId), configuration, admin, traces, accountId, serverSettings.Quotas, errors);
}
