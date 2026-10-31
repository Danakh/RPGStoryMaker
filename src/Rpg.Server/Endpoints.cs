using System.Diagnostics;
using Rpg.AI;
using Rpg.Contracts;
using Rpg.Rules.Dice;

namespace Rpg.Server;

public static class Endpoints
{
    public static void MapApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/health", () => Results.Ok(new { status = "ok" }));

        api.MapPost("/dice/roll", RollDice);

        var llm = api.MapGroup("/llm");
        llm.MapGet("/presets", () => LlmPresets.All
            .Select(p => new LlmPresetDto(p.Id, p.DisplayName, p.BaseUrl, p.IsLocal, p.RequiresApiKey)));
        llm.MapGet("/settings", (LlmSettingsStore store) => ToView(store.Current));
        llm.MapPost("/settings", UpdateLlmSettings);
        llm.MapPost("/ping", PingLlm);
        llm.MapPost("/chat", ChatLlm);

        // Unknown API routes must not fall through to the SPA's index.html.
        api.Map("{**path}", (string path) => Results.NotFound(new ErrorResponse($"Route d'API inconnue : /api/{path}")));
    }

    private static IResult RollDice(DiceRollRequest request)
    {
        if (!DiceExpression.TryParse(request.Expression, out var expression, out var error))
            return Results.BadRequest(new ErrorResponse(error!));
        if (!RollModes.TryParse(request.Mode, out var mode))
            return Results.BadRequest(new ErrorResponse($"Mode de jet inconnu : {request.Mode}."));

        var random = request.Seed is { } seed ? new SeededRandomSource(seed) : SeededRandomSource.CreateRandom();
        DiceRollResult result;
        try
        {
            result = new DiceRoller(random).Roll(expression, mode);
        }
        catch (InvalidOperationException ex)
        {
            return Results.BadRequest(new ErrorResponse(ex.Message));
        }

        return Results.Ok(new DiceRollResponse(
            result.Expression.ToString(),
            result.Mode.ToString().ToLowerInvariant(),
            result.Total,
            result.NaturalD20,
            result.Describe(),
            result.Terms.Select(t => new DiceTermDto(
                t.Term.ToString()!,
                t.Term.Sign,
                t.Dice.Select(d => new DieDto(d.Sides, d.Value, d.Kept)).ToList(),
                t.Value)).ToList()));
    }

    private static IResult UpdateLlmSettings(LlmSettingsUpdate update, LlmSettingsStore store)
    {
        if (!Uri.TryCreate(update.BaseUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            return Results.BadRequest(new ErrorResponse("L'URL du serveur LLM doit être une URL http(s) absolue."));
        if (update.TimeoutSeconds is < 5 or > 3600)
            return Results.BadRequest(new ErrorResponse("Le délai doit être compris entre 5 et 3600 secondes."));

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

    private static async Task<LlmPingResponse> PingLlm(LlmSettingsStore store, IHttpClientFactory httpClients, CancellationToken ct)
    {
        try
        {
            var provider = LlmProviderFactory.Create(store.Current, httpClients.CreateClient());
            return new LlmPingResponse(true, await provider.ListModelsAsync(ct), null);
        }
        catch (LlmException ex)
        {
            return new LlmPingResponse(false, [], ex.Message);
        }
    }

    private static async Task<LlmChatResponse> ChatLlm(LlmChatRequest request, LlmSettingsStore store, IHttpClientFactory httpClients, CancellationToken ct)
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
        catch (LlmException ex)
        {
            return new LlmChatResponse(false, null, ex.Message, null, null, stopwatch.Elapsed.TotalSeconds);
        }
    }

    private static LlmSettingsView ToView(LlmProviderOptions options) =>
        new(options.BaseUrl, options.Model, !string.IsNullOrEmpty(options.ApiKey), (int)options.Timeout.TotalSeconds);
}
