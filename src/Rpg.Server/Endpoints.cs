using System.Diagnostics;
using Rpg.AI;
using Rpg.Contracts;
using Rpg.Localization;
using Rpg.Core.Dice;
using Rpg.Core.Systems;
using Rpg.Server.Data;

namespace Rpg.Server;

public static class Endpoints
{
    public static void MapApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();

        api.MapGet("/systems", (RuleSystemRegistry systems, HttpContext context) =>
        {
            var language = LanguageOf(context);
            return systems.All.Select(s => new RuleSystemDto(
                s.Id,
                s.Name[language],
                s.Description[language],
                s.Attribution[language],
                s == systems.Default,
                s.Documents.Select(d => new ReferenceDocumentDto(d.Language.Code(), d.Title[language], d.Path)).ToList()));
        }).AllowAnonymous(); // the footer shows each system's license statement on every page, sign-in included

        // Sign-in, invitations, password, bridge tokens.
        api.MapAccounts();

        api.MapPost("/dice/roll", RollDice);

        var llm = api.MapGroup("/llm");
        llm.MapGet("/presets", ListLlmPresets);
        // State of every model role (missing settings, connection), for the web client's warning banner.
        llm.MapGet("/status", (LlmSettingsStore store, IHttpClientFactory httpClients, HttpContext context, CancellationToken ct) =>
            LlmStatus.CheckAsync(store, httpClients, LanguageOf(context), ct));
        // Model settings and tests: only from the server's own machine. A Claude Code "URL" is a command the server runs and
        // an OpenAI-compatible one is a URL it calls: a remote visitor must never set them (elsewhere: unknown routes).
        var llmSettings = llm.MapGroup("").AllowAnonymous().AddEndpointFilter(LocalAccountOnly);
        llmSettings.MapGet("/settings", (LlmSettingsStore store, HttpContext context) =>
            Run(context, () => Results.Ok(ToView(store, RoleOf(context)))));
        llmSettings.MapPost("/settings", UpdateLlmSettings);
        llmSettings.MapPost("/ping", PingLlm);
        llmSettings.MapPost("/chat", ChatLlm);
        // The same check for settings typed in the Tools page and not saved yet: the banner follows the form.
        llmSettings.MapPost("/status", CheckLlmDraft);

        var games = api.MapGroup("/systems/{system}");
        games.MapGet("/characters", (string system, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.Characters(system, LanguageOf(context)))));
        games.MapPost("/characters/creation", (string system, CreationRequest request, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.CreationStep(system, request.Answers, LanguageOf(context)))));
        games.MapPost("/characters", (string system, CreationRequest request, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.CreateCharacter(system, request.Answers, LanguageOf(context)))));
        games.MapGet("/adventures", (string system, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.Adventures(system, LanguageOf(context)))));
        games.MapGet("/worlds", (string system, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.Worlds(system, LanguageOf(context)))));
        games.MapGet("/campaigns", (string system, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.Campaigns(system, LanguageOf(context)))));
        // Detailed views for the library pages; secrets and scenes only with ?spoilers=true.
        games.MapGet("/worlds/{id}", (string system, string id, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.World(system, id, LanguageOf(context), SpoilersOf(context)))));
        games.MapGet("/campaigns/{id}", (string system, string id, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.Campaign(system, id, LanguageOf(context), SpoilersOf(context)))));
        games.MapGet("/adventures/{id}", (string system, string id, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.Adventure(system, id, LanguageOf(context), SpoilersOf(context)))));
        games.MapGet("/content", (string system, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.PlayerContent(system, LanguageOf(context)))));
        games.MapPost("/content/generate", (string system, AuthoringPromptRequest request, GameHost host, HttpContext context, CancellationToken ct) =>
            RunAsync(context, async () => Results.Ok(await host.GenerateContentAsync(system, request, LanguageOf(context), ct))));
        games.MapPost("/content/prompt", (string system, AuthoringPromptRequest request, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.AuthoringPrompt(system, request, LanguageOf(context)))));
        games.MapPost("/content/import", (string system, ContentImportRequest request, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.ImportContent(system, request, LanguageOf(context), save: false))));
        games.MapPost("/content", (string system, ContentImportRequest request, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.ImportContent(system, request, LanguageOf(context), save: true))));
        // Export: a file to download (the player's content only); ?world=true adds the world of a campaign or an adventure.
        games.MapGet("/content/export", (string system, GameHost host, HttpContext context) =>
            Run(context, () => File(host.ExportContent(system, null, null, false))));
        games.MapGet("/content/export/{kind}/{id}", (string system, string kind, string id, bool? world, GameHost host, HttpContext context) =>
            Run(context, () => File(host.ExportContent(system, kind, id, world ?? false))));
        games.MapPost("/content/package/import", (string system, ContentPackageRequest request, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.ImportPackage(system, request, LanguageOf(context), save: false))));
        games.MapPost("/content/package", (string system, ContentPackageRequest request, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.ImportPackage(system, request, LanguageOf(context), save: true))));
        games.MapGet("/content/schema/{kind}", (string kind, HttpContext context) =>
            Run(context, () => Results.Content(GameHost.ContentSchema(kind), "application/json")));
        games.MapGet("/content/{kind}/{id}", (string system, string kind, string id, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.ContentFile(system, kind, id))));
        games.MapDelete("/content/{kind}/{id}", (string system, string kind, string id, GameHost host, HttpContext context) =>
            Run(context, () =>
            {
                host.DeleteContent(system, kind, id);
                return Results.NoContent();
            }));
        games.MapGet("/games", (string system, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.List(system))));
        games.MapPost("/games", (string system, NewGameRequest request, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.Create(system, request, LanguageOf(context)))));
        games.MapGet("/games/{id}", (string system, string id, GameHost host, HttpContext context) =>
            RunAsync(context, async () => Results.Ok(await host.GetAsync(system, id, LanguageOf(context)))));
        games.MapDelete("/games/{id}", (string system, string id, GameHost host, HttpContext context) =>
            Run(context, () => { host.Delete(system, id); return Results.NoContent(); }));
        games.MapPost("/games/{id}/start", (string system, string id, GameHost host, HttpContext context, CancellationToken ct) =>
            RunAsync(context, async () => Results.Ok(await host.StartAsync(system, id, LanguageOf(context), ct))));
        games.MapPost("/games/{id}/input", (string system, string id, PlayerInputRequest request, GameHost host, HttpContext context, CancellationToken ct) =>
            RunAsync(context, async () => string.IsNullOrWhiteSpace(request.Text)
                ? Results.BadRequest(new ErrorResponse(LanguageOf(context).Pick("Texte vide.", "Empty text.")))
                : Results.Ok(await host.InputAsync(system, id, request.Text, LanguageOf(context), ct))));
        games.MapPost("/games/{id}/choices", (string system, string id, CreationRequest request, GameHost host, HttpContext context) =>
            RunAsync(context, async () => Results.Ok(await host.ChoiceStepAsync(system, id, request.Answers, LanguageOf(context)))));
        games.MapPost("/games/{id}/choices/apply", (string system, string id, CreationRequest request, GameHost host, HttpContext context) =>
            RunAsync(context, async () => Results.Ok(await host.ChooseAsync(system, id, request.Answers, LanguageOf(context)))));
        games.MapPost("/games/{id}/command", (string system, string id, PlayerInputRequest request, GameHost host, HttpContext context) =>
            RunAsync(context, async () => string.IsNullOrWhiteSpace(request.Text)
                ? Results.BadRequest(new ErrorResponse(LanguageOf(context).Pick("Commande vide.", "Empty command.")))
                : Results.Ok(await host.CommandAsync(system, id, request.Text, LanguageOf(context)))));
        games.MapPost("/games/{id}/roll", (string system, string id, GameHost host, HttpContext context, CancellationToken ct) =>
            RunAsync(context, async () => Results.Ok(await host.RollAsync(system, id, LanguageOf(context), ct))));

        // Administration: only for the server's own machine. Anywhere else the routes do not exist (same 404 as unknown routes).
        var admin = api.MapGroup("/admin").AllowAnonymous().AddEndpointFilter(LocalAccountOnly);
        admin.MapGet("/settings", (AdminSettingsStore store) => store.Current);
        admin.MapPost("/settings", (AdminSettingsDto settings, AdminSettingsStore store) =>
        {
            store.Update(settings);
            return store.Current;
        });
        admin.MapGet("/systems/{system}/games/{id}/llm-trace", (string system, string id, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.LlmTrace(system, id, LanguageOf(context)))));

        // ORACLE Server: state of the running server (local, with the management key; elsewhere unknown).
        api.MapGet("/manager/status", (HttpContext context, BridgeRegistry bridges, PlayerConnections players) =>
            !ManagerAccess.IsManager(context) ? UnknownRoute(context)
            : Results.Ok(new ManagerStatusDto(players.StartedAt, players.Count,
                [.. bridges.All.Select(b => new ManagerBridgeDto(b.AccountId, b.MachineName, b.BridgeVersion, b.Modules.Count, b.ConnectedAt))])))
            .AllowAnonymous();

        // Unknown API routes must not fall through to the SPA's index.html.
        api.Map("{**path}", (HttpContext context) => UnknownRoute(context)).AllowAnonymous();
    }

    /// <summary>
    /// Endpoint filter: the route only exists for clients on the server's own machine (<see cref="AdminAccess.IsLocal"/>), and
    /// requires an account there too. Checked here rather than by the authorization middleware, so that a remote client gets
    /// the same 404 as an unknown route whether it is signed in or not.
    /// </summary>
    private static async ValueTask<object?> LocalAccountOnly(EndpointFilterInvocationContext filter, EndpointFilterDelegate next) =>
        !AdminAccess.IsLocal(filter.HttpContext) ? UnknownRoute(filter.HttpContext)
        : filter.HttpContext.User.Identity?.IsAuthenticated != true ? Results.Unauthorized()
        : await next(filter);

    private static IResult UnknownRoute(HttpContext context)
    {
        var path = context.Request.Path.Value;
        return Results.NotFound(new ErrorResponse(LanguageOf(context).Pick($"Route d’API inconnue : {path}", $"Unknown API route: {path}")));
    }

    /// <summary>"lang" query parameter, else the first supported Accept-Language, else French.</summary>
    public static Language LanguageOf(HttpContext context)
    {
        if (Languages.TryParse(context.Request.Query["lang"], out var fromQuery))
            return fromQuery;
        var accepted = context.Request.GetTypedHeaders().AcceptLanguage
            .OrderByDescending(h => h.Quality ?? 1)
            .Select(h => h.Value.Value);
        foreach (var tag in accepted)
        {
            if (Languages.TryParse(tag, out var language))
                return language;
        }
        return Languages.Default;
    }

    private static bool SpoilersOf(HttpContext context) => bool.TryParse(context.Request.Query["spoilers"], out var spoilers) && spoilers;

    /// <summary>Model errors → 502, other user-facing errors (unknown game, invalid input…) → 400.</summary>
    private static IResult File((string FileName, string Json) file) =>
        Results.File(System.Text.Encoding.UTF8.GetBytes(file.Json), "application/json", file.FileName);

    private static IResult Run(HttpContext context, Func<IResult> action)
    {
        try
        {
            return action();
        }
        catch (LocalizedException ex)
        {
            return Error(context, ex);
        }
    }

    private static async Task<IResult> RunAsync(HttpContext context, Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (LocalizedException ex)
        {
            return Error(context, ex);
        }
    }

    private static IResult Error(HttpContext context, LocalizedException ex) => Results.Json(
        new ErrorResponse(ex.Text[LanguageOf(context)]),
        statusCode: ex is LlmException ? StatusCodes.Status502BadGateway : StatusCodes.Status400BadRequest);

    private static IResult RollDice(DiceRollRequest request, HttpContext context)
    {
        var language = LanguageOf(context);
        if (!DiceExpression.TryParse(request.Expression, out var expression, out var error))
            return Results.BadRequest(new ErrorResponse(error![language]));
        if (!RollModes.TryParse(request.Mode, out var mode))
            return Results.BadRequest(new ErrorResponse(language.Pick($"Mode de jet inconnu : {request.Mode}.", $"Unknown roll mode: {request.Mode}.")));

        var random = request.Seed is { } seed ? new SeededRandomSource(seed) : SeededRandomSource.CreateRandom();
        DiceRollResult result;
        try
        {
            result = new DiceRoller(random).Roll(expression, mode);
        }
        catch (LocalizedException ex)
        {
            return Results.BadRequest(new ErrorResponse(ex.Text[language]));
        }

        return Results.Ok(new DiceRollResponse(
            result.Expression.ToString(),
            result.Mode.ToString().ToLowerInvariant(),
            result.Total,
            result.NaturalD20,
            result.Describe(language),
            result.Terms.Select(t => new DiceTermDto(
                t.Term.ToString()!,
                t.Term.Sign,
                t.Dice.Select(d => new DieDto(d.Sides, d.Value, d.Kept)).ToList(),
                t.Value)).ToList()));
    }

    /// <summary>"role" query parameter: "gm" (default), "summarizer" or "author".</summary>
    /// <summary>How long the presets list waits for LM Studio on this machine before leaving "Server Test Model" out.</summary>
    private static readonly TimeSpan ServerTestProbeTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    /// URL of the LM Studio behind "Server Test Model": always on the server's machine (config "ServerTestModelUrl" — tests point it
    /// elsewhere —, else the URL set in ORACLE Server, else the LM Studio preset's),
    /// whatever the form sends.
    /// </summary>
    internal static string ServerTestUrl(IConfiguration configuration, ServerSettingsService? settings = null) =>
        configuration["ServerTestModelUrl"] is { Length: > 0 } url ? url
        : settings?.ServerTestModel().Url is { Length: > 0 } saved ? saved
        : LlmPresets.ServerTestModel.BaseUrl;

    /// <summary>The presets; "Server Test Model" only while LM Studio runs on the server's machine with a model loaded.</summary>
    private static async Task<IReadOnlyList<LlmPresetDto>> ListLlmPresets(IHttpClientFactory httpClients, IConfiguration configuration,
        ServerSettingsService serverSettings, CancellationToken ct)
    {
        var presets = new List<LlmPresetDto>();
        foreach (var preset in LlmPresets.All)
        {
            if (preset.Kind != LlmProviderKind.ServerTestModel)
            {
                presets.Add(new LlmPresetDto(preset.Id, preset.DisplayName, preset.BaseUrl, preset.IsLocal, preset.RequiresApiKey, preset.Kind.ToString()));
                continue;
            }
            // Offered only when ORACLE Server leaves it on for everyone.
            if (!serverSettings.ServerTestModel().Enabled)
                continue;
            var url = ServerTestUrl(configuration, serverSettings);
            if (await LoadedServerTestModelAsync(httpClients, url, ct) is { } model)
                presets.Add(new LlmPresetDto(preset.Id, preset.DisplayName, url, preset.IsLocal, preset.RequiresApiKey, preset.Kind.ToString(), model));
        }
        return presets;
    }

    private static async Task<string?> LoadedServerTestModelAsync(IHttpClientFactory httpClients, string url, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ServerTestProbeTimeout);
        var http = httpClients.CreateClient();
        http.Timeout = ServerTestProbeTimeout;
        try
        {
            return (await ServerTestModelProvider.LoadedModelsAsync(http, url, timeout.Token)).FirstOrDefault();
        }
        catch (Exception ex) when (ex is LlmException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private static ModelRole RoleOf(HttpContext context) => context.Request.Query["role"].ToString().ToLowerInvariant() switch
    {
        "" or "gm" => ModelRole.GameMaster,
        "summarizer" => ModelRole.Summarizer,
        "author" => ModelRole.Author,
        var role => throw new LocalizedException($"Rôle de modèle inconnu : {role} (gm, summarizer ou author).", $"Unknown model role: {role} (gm, summarizer or author)."),
    };

    private static IResult UpdateLlmSettings(LlmSettingsUpdate update, LlmSettingsStore store, IConfiguration configuration, HttpContext context) =>
        Run(context, () => UpdateRoleSettings(update, store, RoleOf(context), configuration, context));

    private static IResult UpdateRoleSettings(LlmSettingsUpdate update, LlmSettingsStore store, ModelRole role, IConfiguration configuration, HttpContext context)
    {
        var language = LanguageOf(context);
        if (role != ModelRole.GameMaster && update.SameAsGameMaster)
        {
            store.Update(role, null);
            return Results.Ok(ToView(store, role));
        }
        var options = OptionsOf(update, store.Get(role), configuration, language, out var error);
        if (options is null)
            return Results.BadRequest(new ErrorResponse(error!));
        store.Update(role, options);
        return Results.Ok(ToView(store, role));
    }

    /// <summary>New settings of a role from the form, or null with the <paramref name="error"/> to show.</summary>
    private static LlmProviderOptions? OptionsOf(LlmSettingsUpdate update, LlmProviderOptions current, IConfiguration configuration, Language language, out string? error)
    {
        error = null;
        if (!Enum.TryParse<LlmProviderKind>(update.Kind, ignoreCase: true, out var kind) || !Enum.IsDefined(kind))
            error = language.Pick($"Type de fournisseur LLM inconnu : {update.Kind}.", $"Unknown LLM provider kind: {update.Kind}.");
        else if (kind == LlmProviderKind.ServerTestModel)
            // The server's own LM Studio, with whatever model it has loaded: nothing to choose.
            update = update with { BaseUrl = ServerTestUrl(configuration), Model = "", ApiKey = "" };
        else if (kind == LlmProviderKind.ClaudeCode
                ? string.IsNullOrWhiteSpace(update.BaseUrl)
                : !Uri.TryCreate(update.BaseUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            error = kind == LlmProviderKind.ClaudeCode
                ? language.Pick("Indiquez la commande de Claude Code (« claude » ou le chemin de l’exécutable).", "Give the Claude Code command (\"claude\" or the executable's path).")
                : language.Pick("L’URL du serveur LLM doit être une URL http(s) absolue.", "The LLM server URL must be an absolute http(s) URL.");
        else if (update.TimeoutSeconds is < 5 or > 3600)
            error = language.Pick("Le délai doit être compris entre 5 et 3600 secondes.", "The timeout must be between 5 and 3600 seconds.");
        if (error is not null)
            return null;

        return current with
        {
            Kind = kind,
            BaseUrl = update.BaseUrl.Trim(),
            Model = update.Model.Trim(),
            ApiKey = update.ApiKey switch
            {
                null => current.ApiKey,
                "" => null,
                var key => key.Trim(),
            },
            Timeout = TimeSpan.FromSeconds(update.TimeoutSeconds),
        };
    }

    private static Task<IResult> CheckLlmDraft(LlmSettingsUpdate update, LlmSettingsStore store, IHttpClientFactory httpClients, IConfiguration configuration,
        HttpContext context, CancellationToken ct) =>
        RunAsync(context, async () =>
        {
            var (role, language) = (RoleOf(context), LanguageOf(context));
            var gameMaster = store.Get(ModelRole.GameMaster);
            // A role switched to "use the GM's model" is checked with the GM's settings.
            if (role != ModelRole.GameMaster && update.SameAsGameMaster)
                return Results.Ok(await LlmStatus.CheckDraftAsync(gameMaster, null, gameMaster, role, httpClients, language, ct));
            var saved = store.UsesGameMaster(role) ? null : store.Get(role);
            var options = OptionsOf(update, store.Get(role), configuration, language, out var error);
            return Results.Ok(await LlmStatus.CheckDraftAsync(options, error, saved, role, httpClients, language, ct));
        });

    private static async Task<LlmPingResponse> PingLlm(LlmSettingsStore store, IHttpClientFactory httpClients, HttpContext context, CancellationToken ct)
    {
        try
        {
            var provider = LlmProviderFactory.Create(store.Get(RoleOf(context)), httpClients.CreateClient());
            return new LlmPingResponse(true, await provider.ListModelsAsync(ct), null);
        }
        catch (LocalizedException ex)
        {
            return new LlmPingResponse(false, [], ex.Text[LanguageOf(context)]);
        }
    }

    private static async Task<LlmChatResponse> ChatLlm(LlmChatRequest request, LlmSettingsStore store, IHttpClientFactory httpClients, HttpContext context, CancellationToken ct)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var provider = LlmProviderFactory.Create(store.Get(RoleOf(context)), httpClients.CreateClient());
            var messages = new List<LlmMessage>();
            if (!string.IsNullOrWhiteSpace(request.System))
                messages.Add(LlmMessage.System(request.System));
            messages.Add(LlmMessage.User(request.Prompt));

            var response = await provider.CompleteAsync(new LlmRequest(messages), ct);
            return new LlmChatResponse(true, response.Content, null,
                response.Usage?.PromptTokens, response.Usage?.CompletionTokens, stopwatch.Elapsed.TotalSeconds);
        }
        catch (LocalizedException ex)
        {
            return new LlmChatResponse(false, null, ex.Text[LanguageOf(context)], null, null, stopwatch.Elapsed.TotalSeconds);
        }
    }

    private static LlmSettingsView ToView(LlmSettingsStore store, ModelRole role)
    {
        var options = store.Get(role);
        return new(options.BaseUrl, options.Model, !string.IsNullOrEmpty(options.ApiKey), (int)options.Timeout.TotalSeconds, store.UsesGameMaster(role), options.Kind.ToString());
    }
}
