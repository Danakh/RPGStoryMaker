using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Rpg.Contracts;
using Rpg.Game;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Localization;
using Rpg.Server.Data;

namespace Rpg.Server;

/// <summary>
/// Runs games for the web client. Every request loads the game from its save, runs the engine and saves it back,
/// under a per-game lock (a GM call can take a minute): a failed model call leaves the save untouched.
/// Each instance works for one account (<see cref="GameHostFactory.For"/>): its games, characters and content are in
/// "&lt;saves&gt;/&lt;system id&gt;/accounts/&lt;account id&gt;/" (<see cref="AccountSaves"/>), so another account's game is simply unknown.
/// </summary>
public sealed partial class GameHost(IEnumerable<IGameRules> rules, IGameMasterModels models, IConfiguration configuration,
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

    private static void CheckContentSize(string? text)
    {
        if (text is { Length: > Security.MaxContentLength })
            throw new LocalizedException($"Contenu trop long ({Security.MaxContentLength:N0} caractères au plus).", $"Content too long ({Security.MaxContentLength:N0} characters at most).");
    }

    private void CheckContentQuota(SettingLibrary library, int added)
    {
        if (added > 0 && library.PlayerContent.Count + added > Quotas.Contents)
            throw QuotaReached(Quotas.Contents, "mondes, campagnes et aventures", "worlds, campaigns and adventures");
    }

    /// <summary>The LLM traces are kept per account and game.</summary>
    private string TraceScope(string systemId) => $"{AccountId}/{Rules(systemId).SystemId}";

    private GameRepository Games(string systemId) => new(SystemDirectory(systemId));

    public IReadOnlyList<CharacterSummaryDto> Characters(string systemId, Language language) =>
        Rules(systemId).Characters(SystemDirectory(systemId)).List()
            .Select(c => new CharacterSummaryDto(c.Id, c.Name, c.Summary[language], c.Pregenerated))
            .ToList();

    private ICharacterCreator Creator(string systemId) =>
        Rules(systemId).Characters(SystemDirectory(systemId)).Creator
        ?? throw new LocalizedException($"Le système {systemId} ne propose pas de création de personnage dans l’interface web.",
            $"The {systemId} system has no character creation in the web interface.");

    public CreationStepDto CreationStep(string systemId, IReadOnlyList<IReadOnlyList<string>> answers, Language l) =>
        StepDto(Creator(systemId).Next(answers), l);

    private static CreationStepDto StepDto(CreationStep step, Language l)
    {
        var question = step.Question is { } q
            ? new CreationQuestionDto(q.Section[l], q.Prompt[l], q.Kind.ToString().ToLowerInvariant(),
                q.Options.Select(o => new CreationOptionDto(o.Id, o.Label[l], o.Description?[l])).ToList(),
                q.Count, q.Values, q.Minimum, q.Maximum, q.Help?[l])
            : null;
        return new CreationStepDto(step.AnswerIndex, question, step.Error?[l], step.Preview is { } preview ? Sheet(preview, l) : null);
    }

    public CharacterSummaryDto CreateCharacter(string systemId, IReadOnlyList<IReadOnlyList<string>> answers, Language l)
    {
        if (Rules(systemId).Characters(SystemDirectory(systemId)).List().Count >= Quotas.Characters)
            throw QuotaReached(Quotas.Characters, "personnages", "characters");
        var created = Creator(systemId).Create(answers);
        return new CharacterSummaryDto(created.Id, created.Name, created.Summary[l]);
    }

    /// <summary>The system's worlds, campaigns and adventures, then the player's own (in the system's saves directory).</summary>
    public SettingLibrary Library(string systemId) => new(Rules(systemId), SystemDirectory(systemId));

    public IReadOnlyList<AdventureSummaryDto> Adventures(string systemId, Language l) =>
        Library(systemId).Adventures
            .Select(a => new AdventureSummaryDto(a.Id, a.Title[l], a.Summary[l], a.Level, a.Scenes.Count, a.Language?.Code()))
            .ToList();

    public IReadOnlyList<WorldSummaryDto> Worlds(string systemId, Language l) =>
        Library(systemId).Worlds
            .Select(w => new WorldSummaryDto(w.Id, w.Title[l], w.Summary[l], w.Language?.Code(), w.Locations.Count, w.Npcs.Count, w.Version))
            .ToList();

    public IReadOnlyList<CampaignSummaryDto> Campaigns(string systemId, Language l)
    {
        var library = Library(systemId);
        return library.Campaigns
            .Select(c => new CampaignSummaryDto(c.Id, c.Title[l], c.Summary[l], c.World, library.FindWorld(c.World).Title[l], c.Level, c.Language?.Code(),
                [.. c.Adventures.Select(a => library.FindAdventure(a).Title[l])], c.Version, c.WorldVersion))
            .ToList();
    }

    public WorldDetailDto World(string systemId, string id, Language l, bool spoilers) => ContentViews.World(Library(systemId), Rules(systemId), id, l, spoilers);

    public CampaignDetailDto Campaign(string systemId, string id, Language l, bool spoilers) => ContentViews.Campaign(Library(systemId), Rules(systemId), id, l, spoilers);

    public AdventureDetailDto Adventure(string systemId, string id, Language l, bool spoilers) => ContentViews.Adventure(Library(systemId), Rules(systemId), id, l, spoilers);

    public PlayerContentListDto PlayerContent(string systemId, Language l)
    {
        var library = Library(systemId);
        return new PlayerContentListDto(
            [.. library.PlayerContent.Select(c => PlayerContentDto(library, c.Kind, c.Id, c.Title[l], c.Language))],
            library.Errors);
    }

    private static PlayerContentDto PlayerContentDto(SettingLibrary library, ContentKind kind, string id, string title, Language language)
    {
        var (version, world) = kind switch
        {
            ContentKind.World => (library.Worlds.First(w => w.Id == id).Version, null),
            ContentKind.Campaign => library.Campaigns.First(c => c.Id == id) is var c ? (c.Version, c.World) : default,
            _ => (null, library.Adventures.First(a => a.Id == id).World),
        };
        return new(kind.ToString().ToLowerInvariant(), id, title, language.Code(), version,
            world is not null && library.IsPlayerContent(ContentKind.World, world));
    }

    /// <summary>A piece of the player's content (with <paramref name="withWorld"/>: its world too, when it is the player's), or all of it: file name and JSON.</summary>
    public (string FileName, string Json) ExportContent(string systemId, string? kind, string? id, bool withWorld)
    {
        var library = Library(systemId);
        if (kind is null || id is null)
            return ($"{systemId}-content.json", ContentPackages.ExportAll(library, systemId).ToJson());
        var contentKind = Kind(kind);
        var package = ContentPackages.Export(library, systemId, contentKind, id, withWorld);
        return (ContentPackages.FileName(package, contentKind, id), package.ToJson());
    }

    /// <param name="save">Saves everything when every piece of content is valid (nothing otherwise).</param>
    public ContentPackageImportDto ImportPackage(string systemId, ContentPackageRequest request, Language l, bool save)
    {
        var library = Library(systemId);
        CheckContentSize(request.Text);
        var import = ContentPackages.Import(request.Text, systemId, ContentLanguage(request.Language, l), Rules(systemId), library);
        if (save && import.IsValid)
            CheckContentQuota(library, import.Items.Count(i => !i.Replaces));
        var saved = save && import.IsValid;
        if (saved)
            ContentPackages.Save(import, library);
        return new ContentPackageImportDto(import.IsValid, saved, [.. import.Errors.Select(e => e[l])], [.. import.Items.Select(i => ImportDto(i, saved, l))]);
    }

    public AuthoringPromptDto AuthoringPrompt(string systemId, AuthoringPromptRequest request, Language l) =>
        new(ContentAuthoring.Prompt(
            new AuthoringRequest(Kind(request.Kind), ContentLanguage(request.Language, l), request.Request, request.WorldId, request.CampaignId, request.Example, request.ReviseId),
            Rules(systemId), Library(systemId)));

    /// <param name="save">Saves the content when it is valid.</param>
    public ContentImportDto ImportContent(string systemId, ContentImportRequest request, Language l, bool save)
    {
        var library = Library(systemId);
        CheckContentSize(request.Text);
        var kind = request.Kind is { Length: > 0 } given ? Kind(given) : ContentAuthoring.GuessKind(request.Text) ?? ContentKind.World;
        var import = ContentAuthoring.Import(kind, request.Text, ContentLanguage(request.Language, l), Rules(systemId), library);
        if (save && import.IsValid && !import.Replaces)
            CheckContentQuota(library, 1);
        var saved = save && import.IsValid;
        if (saved)
            ContentAuthoring.Save(import, library);
        return ImportDto(import, saved, l);
    }

    /// <summary>The author model writes the content (errors sent back to it); nothing is saved.</summary>
    public async Task<ContentGenerationDto> GenerateContentAsync(string systemId, AuthoringPromptRequest request, Language l, CancellationToken ct)
    {
        var authoring = new AuthoringRequest(Kind(request.Kind), ContentLanguage(request.Language, l), request.Request, request.WorldId, request.CampaignId, request.Example, request.ReviseId);
        var generation = await ContentGenerator.GenerateAsync(models.Author(), authoring, Rules(systemId), Library(systemId), cancellationToken: ct);
        return new ContentGenerationDto(generation.Text, generation.Attempts, ImportDto(generation.Import, saved: false, l));
    }

    private static ContentImportDto ImportDto(ContentImport import, bool saved, Language l) =>
        new(import.Kind.ToString().ToLowerInvariant(), import.IsValid, import.Id, import.Title, import.Errors, import.Correction, import.Replaces,
            import.Summary?[l], saved, [.. import.Changes.Select(c => c[l])], [.. import.Warnings.Select(w => w[l])]);

    public void DeleteContent(string systemId, string kind, string id) => Library(systemId).Delete(Kind(kind), id);

    /// <summary>JSON schema of a kind of content (texts as plain strings), for the form editor.</summary>
    public static string ContentSchema(string kind) => ContentAuthoring.Schema(Kind(kind)).ToJsonString();

    /// <summary>One of the player's own pieces of content as written in its file.</summary>
    public ContentFileDto ContentFile(string systemId, string kind, string id)
    {
        var library = Library(systemId);
        var contentKind = Kind(kind);
        var entry = library.PlayerContent.FirstOrDefault(c => c.Kind == contentKind && c.Id == id);
        if (entry.Id is null)
            throw new LocalizedException($"Aucun contenu à vous avec l'id « {id} ».", $"No content of yours with the id \"{id}\".");
        object content = contentKind switch
        {
            ContentKind.World => library.FindWorld(id),
            ContentKind.Campaign => library.FindCampaign(id),
            _ => library.FindAdventure(id),
        };
        return new ContentFileDto(kind, id, entry.Language.Code(),
            System.Text.Json.JsonSerializer.Serialize(content, content.GetType(), Rpg.Game.Adventures.Adventure.PlayerJsonOptions));
    }

    private static ContentKind Kind(string text) => ContentKinds.TryParse(text, out var kind)
        ? kind
        : throw new LocalizedException($"Type de contenu inconnu : {text}.", $"Unknown content type: {text}.");

    private static Language ContentLanguage(string? text, Language fallback) =>
        text is null ? fallback
        : Languages.TryParse(text, out var parsed) ? parsed
        : throw new LocalizedException($"Langue inconnue : {text}.", $"Unknown language: {text}.");

    public IReadOnlyList<GameSummaryDto> List(string systemId)
    {
        var games = Games(systemId);
        var adventures = Rules(systemId).Adventures;
        return games.List()
            .Select(g => new GameSummaryDto(g.Id, g.Title, g.Language.Code(), g.Turn, g.Story.SceneCount, g.World.CurrentLocation?.Name,
                File.GetLastWriteTimeUtc(Path.Combine(games.Directory, g.Id + ".json")),
                g.Adventure is { } progress
                    ? (g.Setting?.FindAdventure(progress.AdventureId) ?? adventures.FirstOrDefault(a => a.Id == progress.AdventureId))?.Title[g.Language]
                    : null,
                g.Setting?.Campaign?.Title[g.Language]))
            .OrderByDescending(g => g.LastPlayed)
            .ToList();
    }

    public GameStateDto Create(string systemId, NewGameRequest request, Language requestLanguage)
    {
        var gameRules = Rules(systemId);
        if (List(systemId).Count >= Quotas.Games)
            throw QuotaReached(Quotas.Games, "parties", "games");
        var store = gameRules.Characters(SystemDirectory(systemId));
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
        return State(Engine(session, gameRules), requestLanguage);
    }

    public Task<GameStateDto> GetAsync(string systemId, string id, Language language) =>
        WithGameAsync(systemId, id, (engine, _) => Task.FromResult(State(engine, language)));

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
            return Task.FromResult(State(engine, language));
        });

    /// <summary>A command on the character outside encounters (equip an item…; no GM call).</summary>
    public Task<GameTurnResponse> CommandAsync(string systemId, string id, string command, Language language) =>
        TurnAsync(systemId, id, language, null, "command", command, engine => Task.FromResult(engine.CharacterCommand(command)));

    /// <param name="observer">Follows the turn as it is played (streaming to the web client).</param>
    /// <param name="kind">What the turn is, for the record of the model calls (administration).</param>
    private Task<GameTurnResponse> TurnAsync(string systemId, string id, Language language, IGameObserver? observer,
        string kind, string? input, Func<GameEngine, Task<TurnOutcome>> turn) =>
        WithGameAsync(systemId, id, async (engine, games) =>
        {
            engine.Observer = observer;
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
            games.Save(engine.Session);
            return new GameTurnResponse(Outputs(outcome.Outputs, language), State(engine, language));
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
    /// "Game:CheckSceneRewards" (default false): leaving an adventure scene, the GM applies its forgotten rewards.</summary>
    private readonly GameEngineOptions _engineOptions = new()
    {
        SuggestActions = configuration.GetValue("Game:SuggestActions", true),
        CheckSceneRewards = configuration.GetValue("Game:CheckSceneRewards", false),
    };

    /// <param name="trace">Records the model calls of the turn.</param>
    private GameEngine Engine(GameSession session, IGameRules gameRules, LlmTraceTurn? trace = null)
    {
        var gm = models.GameMaster();
        var summarizer = models.Summarizer();
        if (trace is not null)
        {
            gm = trace.Record(gm, "gm");
            summarizer = summarizer is null ? null : trace.Record(summarizer, "summarizer");
        }
        return new(session, gameRules, gm, summarizer, _engineOptions);
    }

    private static GameStateDto State(GameEngine engine, Language language)
    {
        var session = engine.Session;
        return new GameStateDto(
            session.SystemId,
            session.Id,
            session.Title,
            session.Language.Code(),
            session.IsStarted,
            engine.Character.Name,
            engine.Character.Describe()[language],
            Sheet(engine.Character.View(), language),
            session.World.CurrentLocation?.Name,
            Outputs(GameHistory.Replay(session), language),
            session.PendingRolls.Select(r => r.Description[language]).ToList(),
            engine.Encounter is { } encounter ? Encounter(encounter, language) : null,
            engine.Adventure is { } adventure && session.Adventure is { } progress
                ? new AdventureProgressDto(adventure.Title[language], progress.Visited.Count, adventure.Scenes.Count, progress.Completed,
                    session.Setting?.CampaignPosition(adventure.Id)?.Number, session.Setting?.CampaignPosition(adventure.Id)?.Count)
                : null,
            engine.IsOver,
            engine.AwaitsPlayer ? [.. session.Remaining] : [],
            engine.AwaitsPlayer ? [.. session.Suggestions] : [],
            engine.IsOver ? null : engine.Character.PendingChoices?.Title[language],
            engine.Companions.Count == 0 ? null : engine.Companions.Select(c => new CompanionDto(c.Id, c.Character.Name, c.Character.Summary[language], c.Tactics,
                TacticsName(engine, c.Tactics, language), c.Character.IsDead)).ToList(),
            Rpg.Game.World.GameTime.Describe(session.Story.Time)[language]);
    }

    /// <summary>A companion's tactics in words: the preset's name, "custom", or the default preset's name.</summary>
    private static string TacticsName(GameEngine engine, string? tactics, Language language)
    {
        var presets = engine.Rules.CompanionTactics;
        return (tactics is null ? presets.FirstOrDefault() : presets.FirstOrDefault(p => p.Id == tactics))?.Name[language]
            ?? language.Pick("personnalisée", "custom");
    }

    internal static CharacterViewDto Sheet(CharacterView view, Language l) => new(
        view.Subtitle[l],
        view.Gauges.Select(g => new GaugeDto(g.Label[l], g.Value, g.Maximum)).ToList(),
        Entries(view.Stats, l),
        view.Sections.Select(s => new SheetSectionDto(s.Title[l], Entries(s.Entries, l))).ToList());

    private static List<SheetEntryDto> Entries(IEnumerable<SheetEntry> entries, Language l) =>
        entries.Select(e => new SheetEntryDto(e.Label[l], e.Value[l], e.Hint?[l],
            e.Commands.Count == 0 ? null : [.. e.Commands.Select(c => new SheetCommandDto(c.Label[l], c.Command, c.Hint?[l], ColorName(c.Color)))])).ToList();

    internal static EncounterDto Encounter(IEncounter encounter, Language l)
    {
        var view = encounter.View;
        return new EncounterDto(
            encounter.Status[l],
            encounter.Help[l],
            view.Title[l],
            view.Participants.Select(p => new EncounterParticipantDto(p.Name[l], p.IsPlayer, p.HitPoints, p.MaxHitPoints, p.State[l], p.IsActive, p.IsDown)).ToList(),
            Entries(view.Resources, l),
            view.Commands.Select(g => new EncounterCommandGroupDto(g.Title[l],
                g.Commands.Select(c => new EncounterCommandDto(c.Label[l], c.Command, c.Hint?[l], ColorName(c.Color))).ToList())).ToList());
    }

    private static string? ColorName(CommandColor color) => color == CommandColor.None ? null : color.ToString().ToLowerInvariant();

    private static List<GameOutputDto> Outputs(IEnumerable<GameOutput> outputs, Language language) =>
        outputs.Select(o => new GameOutputDto(o.Kind.ToString().ToLowerInvariant(), o.Text[language])).ToList();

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
