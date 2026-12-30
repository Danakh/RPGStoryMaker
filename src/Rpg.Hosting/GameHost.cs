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

namespace Rpg.Hosting;

/// <summary>
/// Runs the games of one player for an interface (the web server's endpoints and hub, the browser demo). Every request loads
/// the game from its save, runs the engine and saves it back, under a per-game lock (a GM call can take a minute): a failed
/// model call leaves the save untouched. Where the player's games, characters and content are kept, their limits and whether
/// model calls are recorded come from <paramref name="space"/> (an account of the server: its spaces of the saves database),
/// so another player's game is simply unknown.
/// </summary>
/// <param name="traces">Where the recorded model calls go (administration); null: never recorded.</param>
/// <param name="images">The image model (portraits); null: none, portraits cannot be drawn.</param>
public sealed partial class GameHost(IEnumerable<IGameRules> rules, IModelSet models, IPlayerSpace space, GameEngineOptions? engineOptions = null,
    LlmTraceStore? traces = null, IImageModels? images = null)
{
    /// <summary>One lock per game, shared by every instance (one per request).</summary>
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Locks = new();

    /// <summary>The longest content text accepted (characters).</summary>
    public const int MaxContentLength = 2_000_000;

    public IPlayerSpace Space => space;

    /// <summary>The rules of every system of this build.</summary>
    public IEnumerable<IGameRules> AllRules => rules;

    public IGameRules Rules(string systemId) =>
        rules.FirstOrDefault(r => r.SystemId == systemId)
        ?? throw new LocalizedException($"Système inconnu ou non jouable : {systemId}.", $"Unknown or unplayable system: {systemId}.");

    /// <summary>Limits of the player.</summary>
    private HostQuotas Quotas => space.Quotas;

    private static LocalizedException QuotaReached(int limit, string french, string english) => new(
        $"Limite atteinte : {limit} {french} au plus par compte. Supprimez-en pour en créer d’autres.",
        $"Limit reached: {limit} {english} at most per account. Delete some to create others.");

    /// <summary>The LLM traces are kept per player and game.</summary>
    private string TraceScope(string systemId) => $"{space.Id}/{Rules(systemId).SystemId}";

    /// <summary>Where the player keeps their games, characters and content for a system.</summary>
    private IDocumentStore Store(string systemId) => space.Store(Rules(systemId).SystemId);

    private GameRepository Games(string systemId) => new(Store(systemId));

    public IReadOnlyList<GameSummaryDto> List(string systemId)
    {
        var games = Games(systemId);
        var adventures = Rules(systemId).Adventures;
        return games.List()
            .Select(saved =>
            {
                var g = saved.Header;
                return new GameSummaryDto(saved.Id, g.Title, g.Language.Code(), g.Turn, g.Scenes, g.Location, saved.Updated,
                    g.Adventure ?? (g.AdventureId is { } adventureId ? adventures.FirstOrDefault(a => a.Id == adventureId)?.Title[g.Language] : null),
                    g.Campaign);
            })
            .OrderByDescending(g => g.LastPlayed)
            .ToList();
    }

    public GameStateDto Create(string systemId, NewGameRequest request, Language requestLanguage)
    {
        var gameRules = Rules(systemId);
        if (List(systemId).Count >= Quotas.Games)
            throw QuotaReached(Quotas.Games, "parties", "games");
        GameSession.CheckStartingCompanions(gameRules, request.Companions?.Count ?? 0);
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
            request.Seed ?? (ulong)Random.Shared.NextInt64(), string.IsNullOrWhiteSpace(request.Premise) ? null : request.Premise.Trim(), adventure, setting, companions,
            GameOptions.With(request.Options ?? [], request.OptionsAttested));
        games.Save(session);
        CopyPortraits(systemId, request, session);
        return State(Engine(session, gameRules), requestLanguage, games);
    }

    /// <summary>The game as it stands; waits for the end of the turn being played.</summary>
    public Task<GameStateDto> GetAsync(string systemId, string id, Language language) =>
        WithGameAsync(systemId, id, (engine, games) => Task.FromResult(State(engine, language, games)));

    /// <summary>The campaign glossary of the game: what the character knows of its places and NPCs.</summary>
    public Task<CampaignGlossaryDto> CampaignGlossaryAsync(string systemId, string id, Language language) =>
        ReadGameAsync(systemId, id, (engine, _) => CampaignGlossary(Rpg.Game.World.CampaignGlossary.Of(engine.Session.World), language));

    /// <summary>The player's journal of the game: glossary, quests, story, notes.</summary>
    public Task<JournalDto> JournalAsync(string systemId, string id, Language language) =>
        ReadGameAsync(systemId, id, (engine, _) => PlayerViews.Journal(PlayerKnowledge.Journal(engine.Session), language));

    /// <summary>Writes a note of the player's journal (no GM call, no undo point): the notes after.</summary>
    public Task<IReadOnlyList<PlayerNoteDto>> WriteNoteAsync(string systemId, string id, PlayerNoteRequest request, Language language) =>
        WithGameAsync(systemId, id, (engine, games) =>
        {
            var notes = PlayerKnowledge.WriteNote(engine.Session, request.Index, request.Text);
            games.Save(engine.Session);
            return Task.FromResult(PlayerViews.Notes(notes, language));
        });

    /// <summary>The world map as the player knows it.</summary>
    public Task<WorldMapDto> MapAsync(string systemId, string id, Language language) =>
        ReadGameAsync(systemId, id, (engine, _) => PlayerViews.Map(engine, language));

    /// <summary>The merchants the character can trade with now, with their stock at the system's prices (empty: none, or no trade).</summary>
    public Task<IReadOnlyList<MerchantDto>> MerchantsAsync(string systemId, string id) =>
        ReadGameAsync(systemId, id, (engine, _) => PlayerViews.Merchants(engine));

    /// <summary>
    /// The game as a story to read or share (<see cref="PlayerKnowledge.Story"/>, with the system's attribution): a Markdown
    /// file <c>&lt;id&gt;.md</c>, or with <paramref name="html"/> a page <c>&lt;id&gt;.html</c> to read or print.
    /// </summary>
    public Task<(string FileName, string Text)> StoryFileAsync(string systemId, string id, bool details, bool html = false) =>
        WithGameAsync(systemId, id, (engine, _) =>
        {
            var story = PlayerKnowledge.Story(engine.Session, engine.Character.Name, details, Rules(systemId).Attribution);
            return Task.FromResult(html ? ($"{engine.Session.Id}.html", story.ToHtml()) : ($"{engine.Session.Id}.md", story.ToMarkdown()));
        });

    public void Delete(string systemId, string id)
    {
        var games = Games(systemId);
        games.Delete(games.Find(CheckId(id)));
        traces?.Clear(TraceScope(systemId), id);
        PortraitsOf(systemId).DeleteGame(id);
    }

    /// <summary>The whole game as one JSON text (<see cref="GameRepository.Serialize"/>): a file to keep or move, a diagnostic.</summary>
    public string ExportGame(string systemId, string id) => GameRepository.Serialize(Games(systemId).Find(CheckId(id)));

    /// <summary>The game as a file to download (<c>&lt;id&gt;.soroto-game.json</c>).</summary>
    public (string FileName, string Json) ExportGameFile(string systemId, string id) => ($"{CheckId(id)}.soroto-game.json", ExportGame(systemId, id));

    /// <summary>A game file (<see cref="ExportGame"/>) added as a new game of the player, under the quota.</summary>
    public GameSummaryDto ImportGame(string systemId, string json)
    {
        var gameRules = Rules(systemId);
        if (List(systemId).Count >= Quotas.Games)
            throw QuotaReached(Quotas.Games, "parties", "games");
        if (json.Length > MaxGameFileLength)
            throw new LocalizedException("Fichier de partie trop gros.", "Game file too large.");
        GameSession session;
        try
        {
            session = Games(systemId).Import(json, gameRules.SystemId);
        }
        catch (InvalidDataException)
        {
            throw new LocalizedException("Ce fichier n’est pas une partie Soroto (ou il est abîmé).", "This file is not a Soroto game (or it is damaged).");
        }
        return List(systemId).First(g => g.Id == session.Id);
    }

    /// <summary>The save points of a game (option branches), oldest first.</summary>
    public IReadOnlyList<SavePointDto> SavePoints(string systemId, string id) =>
        [.. Games(systemId).SavePoints(CheckId(id)).Select(p => new SavePointDto(p.Number, p.Name, p.Turn, p.Location, p.Created))];

    /// <summary>Keeps the game as it is now under a name (option branches): the points after.</summary>
    public Task<IReadOnlyList<SavePointDto>> MakeSavePointAsync(string systemId, string id, SavePointRequest request) =>
        WithGameAsync(systemId, id, (engine, games) =>
        {
            games.MakeSavePoint(engine.Session, request.Name);
            return Task.FromResult(SavePoints(systemId, id));
        });

    /// <summary>Forgets a save point: the points after.</summary>
    public IReadOnlyList<SavePointDto> DeleteSavePoint(string systemId, string id, int number)
    {
        if (!Games(systemId).DeleteSavePoint(CheckId(id), number))
            throw new LocalizedException($"Point de sauvegarde inconnu : {number}.", $"Unknown save point: {number}.");
        return SavePoints(systemId, id);
    }

    /// <summary>A new game going on from this one, now or from a save point (option branches), under the quota.</summary>
    public Task<GameSummaryDto> BranchAsync(string systemId, string id, BranchRequest request) =>
        WithGameAsync(systemId, id, (engine, games) =>
        {
            if (List(systemId).Count >= Quotas.Games)
                throw QuotaReached(Quotas.Games, "parties", "games");
            var branch = games.Branch(engine.Session, request.Title, request.Point);
            return Task.FromResult(List(systemId).First(g => g.Id == branch.Id));
        });

    /// <summary>A game file at most (characters): a long campaign weighs a few megabytes.</summary>
    public const int MaxGameFileLength = 30_000_000;

    /// <summary>The model calls recorded for the game (administration), oldest turn first.</summary>
    public IReadOnlyList<LlmTraceTurnDto> LlmTrace(string systemId, string id, Language language) =>
        (traces?.Turns(TraceScope(systemId), CheckId(id)) ?? []).Select(t => t.ToDto(language)).ToList();

    /// <summary>The GM narrates the opening scene of a new game.</summary>
    public Task<GameTurnResponse> StartAsync(string systemId, string id, Language language, CancellationToken ct, IGameObserver? observer = null) =>
        TurnAsync(systemId, id, language, observer, "start", null, engine => engine.StartAsync(ct));

    /// <summary>The player's input: a message to the GM, or a command during an encounter.</summary>
    public Task<GameTurnResponse> InputAsync(string systemId, string id, string text, Language language, CancellationToken ct, IGameObserver? observer = null) =>
        TurnAsync(systemId, id, language, observer, "input", text, engine => engine.Encounter is not null ? engine.ActAsync(text, ct) : engine.PlayAsync(text, ct));

    /// <summary>Rolls the pending rolls; the GM narrates the results.</summary>
    public Task<GameTurnResponse> RollAsync(string systemId, string id, Language language, CancellationToken ct, IGameObserver? observer = null) =>
        TurnAsync(systemId, id, language, observer, "roll", null, engine => engine.RollAsync(ct));

    /// <summary>One of the turns the web client plays (<paramref name="argument"/>: the input's text, the progress option, the journey, the goal).</summary>
    public Task<GameTurnResponse> PlayAsync(GameTurnKind kind, string systemId, string id, string? argument, Language language, CancellationToken ct,
        IGameObserver? observer = null) => kind switch
    {
        GameTurnKind.Start => StartAsync(systemId, id, language, ct, observer),
        GameTurnKind.Input => InputAsync(systemId, id, argument ?? "", language, ct, observer),
        GameTurnKind.Roll => RollAsync(systemId, id, language, ct, observer),
        GameTurnKind.Progress => ProgressAsync(systemId, id, argument ?? "", language, ct, observer),
        GameTurnKind.Travel => TravelAsync(systemId, id, argument ?? "", language, ct, observer),
        GameTurnKind.Goal => GoalAsync(systemId, id, argument ?? "", language, ct, observer),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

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

    /// <summary>The options a new game of this system may turn on (all off), for the new game form.</summary>
    public IReadOnlyList<GameOptionDto> NewGameOptions(string systemId, Language language) => OptionViews(new GameOptions(), Rules(systemId), language);

    /// <summary>Turns an option of the game on or off (no GM call, no undo point: it is logged and can be changed back).</summary>
    public Task<GameStateDto> SetOptionAsync(string systemId, string id, GameOptionRequest request, Language language) =>
        WithGameAsync(systemId, id, (engine, games) =>
        {
            engine.SetOption(request.Option, request.Value ?? (request.Enabled ? GameOptions.On : GameOptions.Off), request.Attested);
            games.Save(engine.Session);
            return Task.FromResult(State(engine, language, games));
        });

    /// <summary>What the GM remembers of the game (option memory-editing).</summary>
    public Task<IReadOnlyList<MemoryEntryDto>> MemoryAsync(string systemId, string id) =>
        ReadGameAsync(systemId, id, (engine, _) => MemoryViews(engine));

    /// <summary>Corrects what the GM remembers (no GM call, no undo point): the memory as it is after.</summary>
    public Task<IReadOnlyList<MemoryEntryDto>> CorrectMemoryAsync(string systemId, string id, MemoryCorrectionRequest request) =>
        WithGameAsync(systemId, id, (engine, games) =>
        {
            engine.CorrectMemory(request.Id, request.Text);
            games.Save(engine.Session);
            return Task.FromResult(MemoryViews(engine));
        });

    private static IReadOnlyList<MemoryEntryDto> MemoryViews(GameEngine engine) =>
        [.. engine.Memory().Select(e => new MemoryEntryDto(e.Id, char.ToLowerInvariant(e.Kind.ToString()[0]) + e.Kind.ToString()[1..], e.Label, e.Text, e.Removable))];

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

    /// <summary>The player sets their character a goal of their own, or corrects the one they were shown (<see cref="GameEngine.SetGoalAsync"/>).</summary>
    public Task<GameTurnResponse> GoalAsync(string systemId, string id, string text, Language language, CancellationToken ct, IGameObserver? observer = null) =>
        TurnAsync(systemId, id, language, observer, "goal", text, engine => engine.SetGoalAsync(text, ct));

    /// <summary>The player sets out on a journey of their map (<see cref="GameEngine.JourneyOffers"/>).</summary>
    public Task<GameTurnResponse> TravelAsync(string systemId, string id, string journey, Language language, CancellationToken ct, IGameObserver? observer = null) =>
        TurnAsync(systemId, id, language, observer, "travel", journey, engine => engine.TravelAsync(journey, ct));

    /// <summary>Tells the GM's last narration again (<see cref="GameEngine.RewriteNarrationAsync"/>): the X card, or another telling.</summary>
    public Task<GameTurnResponse> RewriteAsync(string systemId, string id, bool xCard, Language language, CancellationToken ct) =>
        TurnAsync(systemId, id, language, null, xCard ? "x-card" : "rewrite", null, engine => engine.RewriteNarrationAsync(xCard, ct));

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
            var before = games.Checkpoint(engine.Session);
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
            catch (Rpg.AI.LlmException ex) when (ex.Failure == Rpg.AI.LlmFailure.Refused && input is { Length: > 0 })
            {
                // The model declined this input: the turn changed nothing, but the game remembers so that it is never
                // offered again (sending the same text to the same model is declined again). The player decides what next.
                var fresh = Engine(games.Find(CheckId(id)), Rules(systemId));
                fresh.RecordRefusedInput(input);
                games.Save(fresh.Session);
                throw;
            }
            games.Save(engine.Session, before);
            return new GameTurnResponse(Outputs(outcome.Outputs, language, engine.Rules), State(engine, language, games));
        }, kind, input);

    /// <summary>
    /// Reads the game as last saved, without its lock: a turn being played (it can take a minute) does not hold back what the
    /// player looks at meanwhile. The engine is not announced to <see cref="EngineCreated"/>: it does not play.
    /// </summary>
    private Task<T> ReadGameAsync<T>(string systemId, string id, Func<GameEngine, GameRepository, T> read)
    {
        try
        {
            var games = Games(systemId);
            return Task.FromResult(read(NewEngine(games.Find(CheckId(id)), Rules(systemId)), games));
        }
        catch (Exception ex)
        {
            space.ReportError(ex);
            return Task.FromException<T>(ex);
        }
    }

    /// <param name="traceKind">Not null: a turn whose model calls are recorded when the administration asks for it.</param>
    private async Task<T> WithGameAsync<T>(string systemId, string id, Func<GameEngine, GameRepository, Task<T>> action,
        string? traceKind = null, string? traceInput = null)
    {
        var gameRules = Rules(systemId);
        var games = Games(systemId);
        var gameLock = Locks.GetOrAdd($"{space.Id}/{gameRules.SystemId}/{CheckId(id)}", _ => new SemaphoreSlim(1, 1));
        await gameLock.WaitAsync();
        var trace = traceKind is not null && traces is not null && space.RecordModelCalls ? traces.Begin(TraceScope(systemId), id, traceKind, traceInput) : null;
        try
        {
            return await action(Engine(games.Find(id), gameRules, trace), games);
        }
        catch (Exception ex)
        {
            space.ReportError(ex);
            if (trace is not null)
                trace.Error = ex;
            throw;
        }
        finally
        {
            if (trace is not null)
                traces!.DropIfEmpty(TraceScope(systemId), id, trace);
            gameLock.Release();
        }
    }

    /// <summary>The player's practice fight for a system (<see cref="PracticeFights"/>), one call at a time.</summary>
    public T Practice<T>(string systemId, Func<PracticeFights, T> call)
    {
        lock (PracticeLocks.GetOrAdd(TraceScope(systemId), _ => new object()))
        {
            try
            {
                return call(new PracticeFights(Rules(systemId), Store(systemId)));
            }
            catch (Exception ex)
            {
                space.ReportError(ex);
                throw;
            }
        }
    }

    private static readonly ConcurrentDictionary<string, object> PracticeLocks = new();

    private readonly GameEngineOptions _engineOptions = engineOptions ?? new();

    /// <summary>Called with each engine the host creates (a game master without model reads the engine it plays for).</summary>
    public Action<GameEngine>? EngineCreated { get; init; }

    /// <param name="trace">Records the model calls of the turn.</param>
    private GameEngine Engine(GameSession session, IGameRules gameRules, LlmTraceTurn? trace = null)
    {
        var engine = NewEngine(session, gameRules, trace);
        EngineCreated?.Invoke(engine);
        return engine;
    }

    private GameEngine NewEngine(GameSession session, IGameRules gameRules, LlmTraceTurn? trace = null) =>
        new(session, gameRules, trace?.Record(models) ?? models, _engineOptions);

    /// <summary>Game ids are slugs: anything else could reach files outside the saves directory.</summary>
    internal static string CheckId(string id) => IdPattern().IsMatch(id)
        ? id
        : throw new LocalizedException($"Identifiant de partie invalide : « {id} ».", $"Invalid game id: \"{id}\".");

    [GeneratedRegex(@"^[\p{Ll}\p{Lo}\p{Nd}][\p{Ll}\p{Lo}\p{Nd}-]{0,99}$")]
    private static partial Regex IdPattern();
}

