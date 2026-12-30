using Rpg.Hosting;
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

        api.MapGet("/health", () => Results.Ok(new { status = "ok", version = SorotoVersion.Current })).AllowAnonymous();

        api.MapGet("/systems", (RuleSystemRegistry systems, IEnumerable<Rpg.Game.Rules.IGameRules> rules, HttpContext context) => ApiViews.Systems(systems, rules, LanguageOf(context)))
            .AllowAnonymous(); // the footer shows each system's license statement on every page, sign-in included

        // Sign-in, invitations, password, bridge tokens.
        api.MapAccounts();


        var games = api.MapGroup("/systems/{system}");
        games.MapGet("/characters", (string system, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.Characters(system, LanguageOf(context)))));
        games.MapPost("/characters/creation", (string system, CreationRequest request, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.CreationStep(system, request.Answers, LanguageOf(context)))));
        games.MapPost("/characters", (string system, CreationRequest request, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.CreateCharacter(system, request.Answers, LanguageOf(context), request.Portrait))));
        games.MapGet("/characters/{id}", (string system, string id, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.Character(system, id, LanguageOf(context)))));
        games.MapPost("/characters/{id}/choices", (string system, string id, CreationRequest request, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.RecreateCharacter(system, id, request.Answers, LanguageOf(context)))));
        games.MapPost("/characters/{id}/name", (string system, string id, CharacterNameRequest request, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.RenameCharacter(system, id, request.Name, LanguageOf(context)))));
        games.MapDelete("/characters/{id}", (string system, string id, GameHost host, HttpContext context) =>
            Run(context, () =>
            {
                host.DeleteCharacter(system, id);
                return Results.NoContent();
            }));
        // Portraits: drawn by the image model (none on the server yet: refused with what to do), kept apart from the saves.
        games.MapPost("/characters/creation/portrait", (string system, CreationPortraitRequest request, GameHost host, HttpContext context, CancellationToken ct) =>
            RunAsync(context, async () => Results.Ok(await host.DrawCreationPortraitAsync(system, request, LanguageOf(context), ct)))).RequireRateLimiting(Security.GenerationPolicy);
        games.MapGet("/characters/{id}/portrait", (string system, string id, GameHost host, HttpContext context) =>
            Run(context, () => host.CharacterPortrait(system, id) is { } portrait ? Results.Ok(portrait) : Results.NoContent()));
        games.MapPost("/characters/{id}/portrait", (string system, string id, PortraitRequest request, GameHost host, HttpContext context, CancellationToken ct) =>
            RunAsync(context, async () => Results.Ok(await host.DrawCharacterPortraitAsync(system, id, request, LanguageOf(context), ct)))).RequireRateLimiting(Security.GenerationPolicy);
        games.MapGet("/games/{id}/portraits", (string system, string id, GameHost host, HttpContext context) =>
            RunAsync(context, async () => Results.Ok(await host.GamePortraitsAsync(system, id))));
        games.MapGet("/games/{id}/portrait", (string system, string id, string? npc, GameHost host, HttpContext context) =>
            RunAsync(context, async () => await host.GamePortraitAsync(system, id, npc) is { } portrait ? Results.Ok(portrait) : Results.NoContent()));
        games.MapPost("/games/{id}/portrait", (string system, string id, PortraitRequest request, GameHost host, HttpContext context, CancellationToken ct) =>
            RunAsync(context, async () => Results.Ok(await host.DrawGamePortraitAsync(system, id, request, ct)))).RequireRateLimiting(Security.GenerationPolicy);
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
        // Glossary: the rule system's reference content (classes, spells, creatures…), articles one at a time.
        games.MapGet("/glossary", (string system, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.Glossary(system, LanguageOf(context)))));
        games.MapGet("/glossary/{category}/{id}", (string system, string category, string id, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.GlossaryArticle(system, category, id, LanguageOf(context)))));
        games.MapGet("/content", (string system, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.PlayerContent(system, LanguageOf(context)))));
        games.MapPost("/content/generate", (string system, AuthoringPromptRequest request, GameHost host, HttpContext context, CancellationToken ct) =>
            RunAsync(context, async () => Results.Ok(await host.GenerateContentAsync(system, request, LanguageOf(context), ct)))).RequireRateLimiting(Security.GenerationPolicy);
        games.MapPost("/content/prompt", (string system, AuthoringPromptRequest request, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.AuthoringPrompt(system, request, LanguageOf(context)))));
        games.MapPost("/content/import", (string system, ContentImportRequest request, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.ImportContent(system, request, LanguageOf(context), save: false))));
        games.MapPost("/content", (string system, ContentImportRequest request, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.ImportContent(system, request, LanguageOf(context), save: true))));
        games.MapPost("/content/campaigns/{id}/adventures", (string system, string id, CampaignAdventureRequest request, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.AddToCampaign(system, id, request, LanguageOf(context)))));
        // Export: a file to download (the player's content only); ?world=true adds the world of a campaign or an adventure.
        games.MapGet("/content/export", (string system, GameHost host, HttpContext context) =>
            Run(context, () => File(host.ExportContent(system, null, null, false))));
        games.MapGet("/content/export/{kind}/{id}", (string system, string kind, string id, bool? world, GameHost host, HttpContext context) =>
            Run(context, () => File(host.ExportContent(system, kind, id, world ?? false))));
        games.MapPost("/content/package/import", (string system, ContentPackageRequest request, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.ImportPackage(system, request, LanguageOf(context), save: false))));
        games.MapPost("/content/package", (string system, ContentPackageRequest request, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.ImportPackage(system, request, LanguageOf(context), save: true))));
        // Open campaigns written step by step; both model calls count as generations.
        games.MapGet("/campaign-drafts", (string system, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.CampaignDrafts(system, LanguageOf(context)))));
        games.MapPost("/campaign-drafts", (string system, NewCampaignDraftRequest request, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.NewCampaignDraft(system, request, LanguageOf(context)))));
        games.MapGet("/campaign-drafts/schema/{step}", (string system, string step, GameHost host, HttpContext context) =>
            Run(context, () => Results.Content(host.CampaignStepSchema(system, step), "application/json")));
        games.MapGet("/campaign-drafts/{id}", (string system, string id, string? reveal, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.CampaignDraft(system, id, reveal, LanguageOf(context)))));
        games.MapDelete("/campaign-drafts/{id}", (string system, string id, GameHost host, HttpContext context) =>
            Run(context, () =>
            {
                host.DeleteCampaignDraft(system, id);
                return Results.NoContent();
            }));
        games.MapPost("/campaign-drafts/{id}/ideas", (string system, string id, DraftStepRequest request, GameHost host, HttpContext context, CancellationToken ct) =>
            RunAsync(context, async () => Results.Ok(await host.CampaignStepIdeasAsync(system, id, request, LanguageOf(context), ct)))).RequireRateLimiting(Security.GenerationPolicy);
        games.MapPost("/campaign-drafts/{id}/steps", (string system, string id, DraftStepRequest request, GameHost host, HttpContext context, CancellationToken ct) =>
            RunAsync(context, async () => Results.Ok(await host.WriteCampaignStepAsync(system, id, request, LanguageOf(context), ct)))).RequireRateLimiting(Security.GenerationPolicy);
        games.MapPost("/campaign-drafts/{id}/finish", (string system, string id, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.FinishCampaignDraft(system, id, LanguageOf(context)))));
        games.MapGet("/content/references", (string system, string? world, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.ContentReferences(system, world, LanguageOf(context)))));
        games.MapGet("/content/schema/{kind}", (string system, string kind, GameHost host, HttpContext context) =>
            Run(context, () => Results.Content(host.ContentSchema(system, kind), "application/json")));
        games.MapGet("/content/{kind}/{id}/portraits", (string system, string kind, string id, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.ContentPortraits(system, kind, id, LanguageOf(context)))));
        games.MapPost("/content/{kind}/{id}/portraits/stream", (string system, string kind, string id, GameHost host, HttpContext context, CancellationToken ct) =>
            StreamLinesAsync(host, context, () =>
            {
                var people = host.PeopleToDraw(system, kind, id, LanguageOf(context));
                return host.StreamContentPortraitsAsync(system, kind, id, people, ct);
            }, error => new ContentPortraitLineDto(Error: error), ct)).RequireRateLimiting(Security.GenerationPolicy);
        games.MapGet("/content/{kind}/{id}/portraits/{npc}", (string system, string kind, string id, string npc, GameHost host, HttpContext context) =>
            Run(context, () => host.ContentPortrait(system, kind, id, npc) is { } portrait ? Results.Ok(portrait) : Results.NoContent()));
        games.MapPost("/content/{kind}/{id}/portraits/{npc}", (string system, string kind, string id, string npc, PortraitRequest request, GameHost host, HttpContext context, CancellationToken ct) =>
            RunAsync(context, async () => Results.Ok(await host.DrawContentPortraitAsync(system, kind, id, npc, request, LanguageOf(context), ct)))).RequireRateLimiting(Security.GenerationPolicy);
        games.MapPost("/content/{kind}/{id}/portraits/{npc}/picture", (string system, string kind, string id, string npc, PortraitDto portrait, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.SetContentPortrait(system, kind, id, npc, portrait, LanguageOf(context)))));
        games.MapDelete("/content/{kind}/{id}/portraits/{npc}", (string system, string kind, string id, string npc, GameHost host, HttpContext context) =>
            Run(context, () =>
            {
                host.DeleteContentPortrait(system, kind, id, npc);
                return Results.NoContent();
            }));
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
        games.MapGet("/games/{id}/glossary", (string system, string id, GameHost host, HttpContext context) =>
            RunAsync(context, async () => Results.Ok(await host.CampaignGlossaryAsync(system, id, LanguageOf(context)))));
        games.MapGet("/games/{id}/story-cast", (string system, string id, GameHost host, HttpContext context) =>
            RunAsync(context, async () => Results.Ok(await host.StoryCastAsync(system, id))));
        // A fight tried outside any game: no model, nothing of the games nor of the characters changed.
        games.MapGet("/games/{id}/fighters", (string system, string id, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.Practice(system, fights => fights.Fighters(id, LanguageOf(context))))));
        games.MapGet("/practice-fight/setup", (string system, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.Practice(system, fights => fights.Setup(LanguageOf(context))))));
        games.MapGet("/practice-fight", (string system, GameHost host, HttpContext context) =>
            Run(context, () => host.Practice(system, fights => fights.Current(LanguageOf(context))) is { } fight ? Results.Ok(fight) : Results.NoContent()));
        games.MapPost("/practice-fight", (string system, PracticeFightRequest request, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.Practice(system, fights => fights.Start(request, LanguageOf(context)))))).RequireRateLimiting(Security.TurnPolicy);
        games.MapPost("/practice-fight/command", (string system, PlayerInputRequest request, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.Practice(system, fights => fights.Act(InProcessApi.CheckInput(request.Text), LanguageOf(context)))))).RequireRateLimiting(Security.TurnPolicy);
        // The story maker: a whole story written by the author model, nothing of the game changed.
        api.MapPost("/stories", (StoryRequest request, GameHost host, HttpContext context, CancellationToken ct) =>
            RunAsync(context, async () => Results.Ok(await host.WriteStoryAsync(request, LanguageOf(context), ct)))).RequireRateLimiting(Security.GenerationPolicy);
        // The same, told as it comes: one JSON line per piece (StoryEventDto); a story that fails once started ends on an error line.
        api.MapPost("/stories/stream", (StoryRequest request, GameHost host, HttpContext context, CancellationToken ct) =>
            StreamStoryAsync(host, context, () =>
            {
                var commission = GameHost.StoryCommission(request, LanguageOf(context));
                return host.StreamStoryAsync(commission, ct);
            }, ct)).RequireRateLimiting(Security.GenerationPolicy);
        // The illustrations of a written story: where they go, then each picture once drawn.
        api.MapPost("/stories/illustrations/stream", (StoryIllustrationRequest request, GameHost host, HttpContext context, CancellationToken ct) =>
            StreamStoryAsync(host, context, () =>
            {
                var story = host.StoryToIllustrate(request, LanguageOf(context));
                return host.StreamIllustrationsAsync(story, ct);
            }, ct)).RequireRateLimiting(Security.GenerationPolicy);
        games.MapGet("/games/{id}/journal", (string system, string id, GameHost host, HttpContext context) =>
            RunAsync(context, async () => Results.Ok(await host.JournalAsync(system, id, LanguageOf(context)))));
        games.MapPost("/games/{id}/notes", (string system, string id, PlayerNoteRequest request, GameHost host, HttpContext context) =>
            RunAsync(context, async () => Results.Ok(await host.WriteNoteAsync(system, id, request, LanguageOf(context)))));
        games.MapGet("/games/{id}/map", (string system, string id, GameHost host, HttpContext context) =>
            RunAsync(context, async () => Results.Ok(await host.MapAsync(system, id, LanguageOf(context)))));
        games.MapGet("/games/{id}/merchants", (string system, string id, GameHost host, HttpContext context) =>
            RunAsync(context, async () => Results.Ok(await host.MerchantsAsync(system, id))));
        games.MapGet("/games/{id}/story", (string system, string id, bool? brief, string? format, GameHost host, HttpContext context) =>
            RunAsync(context, async () =>
            {
                bool html = string.Equals(format, "html", StringComparison.OrdinalIgnoreCase);
                var (name, text) = await host.StoryFileAsync(system, id, brief != true, html);
                return Results.File(System.Text.Encoding.UTF8.GetBytes(text), html ? "text/html; charset=utf-8" : "text/markdown; charset=utf-8", name);
            }));
        games.MapDelete("/games/{id}", (string system, string id, GameHost host, HttpContext context) =>
            Run(context, () => { host.Delete(system, id); return Results.NoContent(); }));
        games.MapPost("/games/{id}/start", (string system, string id, GameHost host, HttpContext context, CancellationToken ct) =>
            RunAsync(context, async () => Results.Ok(await host.StartAsync(system, id, LanguageOf(context), ct)))).RequireRateLimiting(Security.TurnPolicy);
        games.MapPost("/games/{id}/input", (string system, string id, PlayerInputRequest request, GameHost host, HttpContext context, CancellationToken ct) =>
            RunAsync(context, async () => string.IsNullOrWhiteSpace(request.Text)
                ? Results.BadRequest(new ErrorResponse(LanguageOf(context).Pick("Texte vide.", "Empty text.")))
                : request.Text.Length > Security.MaxInputLength ? TooLong(context)
                : Results.Ok(await host.InputAsync(system, id, request.Text, LanguageOf(context), ct)))).RequireRateLimiting(Security.TurnPolicy);
        games.MapPost("/games/{id}/choices", (string system, string id, CreationRequest request, GameHost host, HttpContext context) =>
            RunAsync(context, async () => Results.Ok(await host.ChoiceStepAsync(system, id, request.Answers, LanguageOf(context)))));
        games.MapPost("/games/{id}/choices/apply", (string system, string id, CreationRequest request, GameHost host, HttpContext context) =>
            RunAsync(context, async () => Results.Ok(await host.ChooseAsync(system, id, request.Answers, LanguageOf(context))))).RequireRateLimiting(Security.TurnPolicy);
        games.MapPost("/games/{id}/command", (string system, string id, PlayerInputRequest request, GameHost host, HttpContext context) =>
            RunAsync(context, async () => string.IsNullOrWhiteSpace(request.Text)
                ? Results.BadRequest(new ErrorResponse(LanguageOf(context).Pick("Commande vide.", "Empty command.")))
                : request.Text.Length > Security.MaxInputLength ? TooLong(context)
                : Results.Ok(await host.CommandAsync(system, id, request.Text, LanguageOf(context))))).RequireRateLimiting(Security.TurnPolicy);
        games.MapGet("/companion-tactics", (string system, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.CompanionTactics(system, LanguageOf(context)))));
        games.MapGet("/game-options", (string system, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.NewGameOptions(system, LanguageOf(context)))));
        games.MapPost("/games/{id}/options", (string system, string id, GameOptionRequest request, GameHost host, HttpContext context) =>
            RunAsync(context, async () => Results.Ok(await host.SetOptionAsync(system, id, request, LanguageOf(context)))));
        games.MapPost("/games/{id}/companions/{companion}/tactics", (string system, string id, string companion, CompanionTacticsRequest request, GameHost host, HttpContext context) =>
            RunAsync(context, async () => Results.Ok(await host.SetCompanionTacticsAsync(system, id, companion, request.Tactics, LanguageOf(context)))));
        games.MapPost("/games/{id}/progress", (string system, string id, ProgressRequest request, GameHost host, HttpContext context, CancellationToken ct) =>
            RunAsync(context, async () => Results.Ok(await host.ProgressAsync(system, id, request.Option ?? "", LanguageOf(context), ct)))).RequireRateLimiting(Security.TurnPolicy);
        games.MapPost("/games/{id}/goal", (string system, string id, PlayerInputRequest request, GameHost host, HttpContext context, CancellationToken ct) =>
            RunAsync(context, async () => string.IsNullOrWhiteSpace(request.Text)
                ? Results.BadRequest(new ErrorResponse(LanguageOf(context).Pick("Texte vide.", "Empty text.")))
                : request.Text.Length > Security.MaxInputLength ? TooLong(context)
                : Results.Ok(await host.GoalAsync(system, id, request.Text, LanguageOf(context), ct)))).RequireRateLimiting(Security.TurnPolicy);
        games.MapPost("/games/{id}/travel", (string system, string id, TravelRequest request, GameHost host, HttpContext context, CancellationToken ct) =>
            RunAsync(context, async () => Results.Ok(await host.TravelAsync(system, id, request.Journey ?? "", LanguageOf(context), ct)))).RequireRateLimiting(Security.TurnPolicy);
        games.MapGet("/games/{id}/points", (string system, string id, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.SavePoints(system, id))));
        games.MapPost("/games/{id}/points", (string system, string id, SavePointRequest request, GameHost host, HttpContext context) =>
            RunAsync(context, async () => Results.Ok(await host.MakeSavePointAsync(system, id, request))));
        games.MapDelete("/games/{id}/points/{number:int}", (string system, string id, int number, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.DeleteSavePoint(system, id, number))));
        games.MapPost("/games/{id}/branch", (string system, string id, BranchRequest request, GameHost host, HttpContext context) =>
            RunAsync(context, async () => Results.Ok(await host.BranchAsync(system, id, request))));
        games.MapGet("/games/{id}/memory", (string system, string id, GameHost host, HttpContext context) =>
            RunAsync(context, async () => Results.Ok(await host.MemoryAsync(system, id))));
        games.MapPost("/games/{id}/memory", (string system, string id, MemoryCorrectionRequest request, GameHost host, HttpContext context) =>
            RunAsync(context, async () => Results.Ok(await host.CorrectMemoryAsync(system, id, request))));
        games.MapPost("/games/{id}/rewrite", (string system, string id, RewriteRequest request, GameHost host, HttpContext context, CancellationToken ct) =>
            RunAsync(context, async () => Results.Ok(await host.RewriteAsync(system, id, request.XCard, LanguageOf(context), ct)))).RequireRateLimiting(Security.TurnPolicy);
        games.MapPost("/games/{id}/undo", (string system, string id, GameHost host, HttpContext context) =>
            RunAsync(context, async () => Results.Ok(await host.UndoAsync(system, id, LanguageOf(context))))).RequireRateLimiting(Security.TurnPolicy);
        // A game as a file: to keep, to move to another Soroto (local, server, demo), to attach to an issue.
        games.MapGet("/games/{id}/export", (string system, string id, GameHost host, HttpContext context) =>
            Run(context, () => File(host.ExportGameFile(system, id))));
        games.MapPost("/games/import", (string system, GameImportRequest request, GameHost host, HttpContext context) =>
            Run(context, () => Results.Ok(host.ImportGame(system, request.Json ?? ""))));
        games.MapPost("/games/{id}/roll", (string system, string id, GameHost host, HttpContext context, CancellationToken ct) =>
            RunAsync(context, async () => Results.Ok(await host.RollAsync(system, id, LanguageOf(context), ct)))).RequireRateLimiting(Security.TurnPolicy);

        // Administration: only for the server's own machine. Anywhere else the routes do not exist (same 404 as unknown routes).
        var admin = api.MapGroup("/admin").AllowAnonymous().AddEndpointFilter(LocalAccountOnly);
        admin.MapGet("/settings", (AdminSettingsStore store) => store.Current);
        admin.MapPost("/settings", (AdminSettingsDto settings, AdminSettingsStore store) =>
        {
            store.Update(settings);
            return store.Current;
        });
        // The game host is asked for inside the handler: it needs an account, which a remote client (404 by the filter) has not.
        admin.MapGet("/systems/{system}/games/{id}/diagnostic", (string system, string id, HttpContext context, AccountModels models,
                AccountService accounts, Rpg.Server.Data.ServerSettingsService serverSettings, IHttpClientFactory httpClients, IConfiguration configuration,
                RecentErrors errors, CancellationToken ct) =>
            Diagnostics.ExportAsync(system, id, context, context.RequestServices.GetRequiredService<GameHost>(), models, accounts, serverSettings,
                httpClients, configuration, errors, ct));
        admin.MapGet("/systems/{system}/games/{id}/llm-trace", (string system, string id, HttpContext context) =>
            Run(context, () => Results.Ok(context.RequestServices.GetRequiredService<GameHost>().LlmTrace(system, id, LanguageOf(context)))));

        // Soroto Server: state of the running server (local, with the management key; elsewhere unknown).
        api.MapGet("/manager/status", (HttpContext context, BridgeRegistry bridges, PlayerConnections players, RecentErrors errors, AdminSettingsStore admin) =>
            !ManagerAccess.IsManager(context) ? UnknownRoute(context)
            : Results.Ok(new ManagerStatusDto(players.StartedAt, players.Count,
                [.. bridges.All.Select(b => new ManagerBridgeDto(b.AccountId, b.MachineName, b.BridgeVersion, b.Modules.Count, b.ConnectedAt))],
                bridges.PendingCalls, errors.All, admin.Current.ShowLlmTrace)))
            .AllowAnonymous();
        // The record of the model calls (prompts and raw answers), off by default: turned on and read by Soroto Server.
        api.MapGet("/manager/trace", (HttpContext context, LlmTraceStore traces) =>
            !ManagerAccess.IsManager(context) ? UnknownRoute(context)
            : Results.Ok(traces.Recent(30).Select(e => e.Key.Split('/', 3) is [var account, var system, var game]
                ? new ManagerTraceDto(int.TryParse(account, out var a) ? a : 0, system, game, e.Turn.ToDto(Language.English))
                : null).OfType<ManagerTraceDto>().ToList()))
            .AllowAnonymous();
        api.MapPost("/manager/trace", (HttpContext context, AdminSettingsDto settings, AdminSettingsStore admin) =>
        {
            if (!ManagerAccess.IsManager(context))
                return UnknownRoute(context);
            admin.Update(admin.Current with { ShowLlmTrace = settings.ShowLlmTrace });
            return Results.Ok(admin.Current);
        }).AllowAnonymous();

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

    internal static IResult TooLong(HttpContext context) => Results.BadRequest(new ErrorResponse(LanguageOf(context).Pick(
        $"Texte trop long ({Security.MaxInputLength} caractères au plus).", $"Text too long ({Security.MaxInputLength} characters at most).")));

    private static IResult UnknownRoute(HttpContext context)
    {
        var path = context.Request.Path.Value;
        return Results.NotFound(new ErrorResponse(LanguageOf(context).Pick($"Route d’API inconnue : {path}", $"Unknown API route: {path}")));
    }

    /// <summary>"lang" query parameter, else the first supported Accept-Language, else English.</summary>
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

    private static bool SpoilersOf(HttpContext context) => FlagOf(context, "spoilers");

    private static bool FlagOf(HttpContext context, string name) => bool.TryParse(context.Request.Query[name], out var flag) && flag;

    private static IResult File((string FileName, string Json) file) =>
        Results.File(System.Text.Encoding.UTF8.GetBytes(file.Json), "application/json", file.FileName);

    private static Task StreamStoryAsync(GameHost host, HttpContext context, Func<IAsyncEnumerable<StoryEventDto>> start, CancellationToken ct) =>
        StreamLinesAsync(host, context, start, error => new StoryEventDto(Error: error), ct);

    /// <summary>Sends what is written or drawn as lines of JSON as it comes; <paramref name="start"/> refuses the request (400) before anything is sent.</summary>
    private static async Task StreamLinesAsync<T>(GameHost host, HttpContext context, Func<IAsyncEnumerable<T>> start, Func<string, T> failed, CancellationToken ct) where T : class
    {
        IAsyncEnumerable<T> events;
        try
        {
            events = start();
        }
        catch (LocalizedException ex)
        {
            await Error(context, ex).ExecuteAsync(context);
            return;
        }
        context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature>()?.DisableBuffering();
        context.Response.ContentType = StoryStreaming.ContentType + "; charset=utf-8";
        context.Response.Headers.CacheControl = "no-cache";
        await StoryStreaming.WriteAsync(events, failed, async line =>
        {
            await context.Response.WriteAsync(line + "\n", ct);
            await context.Response.Body.FlushAsync(ct);
        }, LanguageOf(context), model => LlmErrors.Explain(model, viaBridge: true, inGame: false), host.Space.ReportError);
    }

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

    /// <summary>Model errors → 502, other user-facing errors (unknown game, invalid input…) → 400.</summary>
    private static IResult Error(HttpContext context, LocalizedException ex) => Results.Json(
        new ErrorResponse((ex is LlmException model ? LlmErrors.Explain(model, viaBridge: true, inGame: context.Request.Path.Value?.Contains("/games/", StringComparison.Ordinal) == true) : ex.Text)[LanguageOf(context)]),
        statusCode: ex is LlmException ? StatusCodes.Status502BadGateway : StatusCodes.Status400BadRequest);

    /// <summary>
    /// URL of the LM Studio behind "Server Test Model": always on the server's machine (config "ServerTestModelUrl" — tests point it
    /// elsewhere —, else the URL set in Soroto Server, else the LM Studio preset's).
    /// </summary>
    internal static string ServerTestUrl(IConfiguration configuration, ServerSettingsService? settings = null) =>
        configuration["ServerTestModelUrl"] is { Length: > 0 } url ? url
        : settings?.ServerTestModel().Url is { Length: > 0 } saved ? saved
        : LlmPresets.ServerTestModel.BaseUrl;
}
