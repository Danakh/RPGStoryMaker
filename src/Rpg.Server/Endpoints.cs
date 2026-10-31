using System.Diagnostics;
using Rpg.AI;
using Rpg.Contracts;
using Rpg.Localization;
using Rpg.Core.Dice;
using Rpg.Core.Systems;

namespace Rpg.Server;

public static class Endpoints
{
    public static void MapApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/health", () => Results.Ok(new { status = "ok" }));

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
        });

        api.MapPost("/dice/roll", RollDice);

        var llm = api.MapGroup("/llm");
        llm.MapGet("/presets", () => LlmPresets.All
            .Select(p => new LlmPresetDto(p.Id, p.DisplayName, p.BaseUrl, p.IsLocal, p.RequiresApiKey)));
        llm.MapGet("/settings", (LlmSettingsStore store) => ToView(store.Current));
        llm.MapPost("/settings", UpdateLlmSettings);
        llm.MapPost("/ping", PingLlm);
        llm.MapPost("/chat", ChatLlm);

        // Unknown API routes must not fall through to the SPA's index.html.
        api.Map("{**path}", (string path, HttpContext context) => Results.NotFound(new ErrorResponse(
            LanguageOf(context).Pick($"Route d’API inconnue : /api/{path}", $"Unknown API route: /api/{path}"))));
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

    private static IResult UpdateLlmSettings(LlmSettingsUpdate update, LlmSettingsStore store, HttpContext context)
    {
        var language = LanguageOf(context);
        if (!Uri.TryCreate(update.BaseUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            return Results.BadRequest(new ErrorResponse(language.Pick(
                "L’URL du serveur LLM doit être une URL http(s) absolue.", "The LLM server URL must be an absolute http(s) URL.")));
        if (update.TimeoutSeconds is < 5 or > 3600)
            return Results.BadRequest(new ErrorResponse(language.Pick(
                "Le délai doit être compris entre 5 et 3600 secondes.", "The timeout must be between 5 and 3600 seconds.")));

        var current = store.Current;
        store.Update(current with
        {
            BaseUrl = update.BaseUrl.Trim(),
            Model = update.Model.Trim(),
            ApiKey = update.ApiKey switch
            {
                null => current.ApiKey,
                "" => null,
                var key => key.Trim(),
            },
            Timeout = TimeSpan.FromSeconds(update.TimeoutSeconds),
        });
        return Results.Ok(ToView(store.Current));
    }

    private static async Task<LlmPingResponse> PingLlm(LlmSettingsStore store, IHttpClientFactory httpClients, HttpContext context, CancellationToken ct)
    {
        try
        {
            var provider = LlmProviderFactory.Create(store.Current, httpClients.CreateClient());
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
            var provider = LlmProviderFactory.Create(store.Current, httpClients.CreateClient());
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

    private static LlmSettingsView ToView(LlmProviderOptions options) =>
        new(options.BaseUrl, options.Model, !string.IsNullOrEmpty(options.ApiKey), (int)options.Timeout.TotalSeconds);
}
