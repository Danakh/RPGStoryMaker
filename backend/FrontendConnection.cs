using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using StoryMaker.Games;
using StoryMaker.Localization;
using StoryMaker.RawData;

public static class FrontendConnection
{
    public static void Register(WebApplication app)
    {
        var frontendPath = Path.Combine(app.Environment.ContentRootPath, "..", "frontend");
        if (Directory.Exists(frontendPath))
        {
            app.UseFileServer(new FileServerOptions
            {
                FileProvider = new PhysicalFileProvider(frontendPath),
                EnableDefaultFiles = true,
                EnableDirectoryBrowsing = false
            });
        }

        app.MapPost("/api/message", async (MessageRequest? req, LLMManager manager) =>
        {
            if (req is null || string.IsNullOrWhiteSpace(req.Text))
                return Results.BadRequest(new { error = "Le champ 'text' est requis." });
            try
            {
                var reply = await manager.GenerateAnswer(req.Text, maxTokens: 256);
                return Results.Ok(new MessageResponse { Reply = reply, ReceivedAt = DateTime.UtcNow });
            }
            catch (Exception ex)
            {
                return Results.Json(new { error = "Erreur LLM: " + ex.Message }, statusCode: 500);
            }
        });

        app.MapGet("/api/llm/diagnostics", (LLMManager manager) =>
            Results.Json(new { available = manager.IsInitialized }));

        app.MapPost("/api/worlds", (WorldData worldData, GameService gameService) =>
        {
            if (string.IsNullOrWhiteSpace(worldData.Name))
                return Results.BadRequest(new { error = "Le nom du monde est requis." });
            var world = gameService.CreateWorld(worldData);
            return Results.Ok(world);
        });

        app.MapPost("/api/characters", (CharacterData characterData, LLMManager manager, GameService gameService, LocalizedStrings localized) =>
        {
            if (string.IsNullOrWhiteSpace(characterData.Name))
                return Results.BadRequest(new { error = "Le nom du personnage est requis." });
            var player = gameService.CreateAgentPlayer(characterData, manager.Model, localized);
            return Results.Ok(new { player.Name, player.Description, player.Class });
        });

        // ── Game endpoints ────────────────────────────────────────────────────

        app.MapPost("/api/game/start", async (GameStartRequest req, GameSession session, LLMManager manager, LocalizedStrings localized) =>
        {
            if (string.IsNullOrWhiteSpace(req.World.Name))
                return Results.BadRequest(new { error = "Le nom du monde est requis." });
            if (!req.Characters.Any())
                return Results.BadRequest(new { error = "Au moins un personnage est requis." });
            if (!manager.IsInitialized)
                return Results.Json(new { error = "Le modèle LLM n'est pas encore chargé." }, statusCode: 503);
            try
            {
                var result = await session.StartGame(req, manager.Model, localized);
                return Results.Ok(result);
            }
            catch (Exception ex)
            {
                return Results.Json(new { error = ex.Message }, statusCode: 500);
            }
        });

        app.MapPost("/api/game/advance", async (GameSession session) =>
        {
            if (!session.IsActive)
                return Results.BadRequest(new { error = "Aucune partie en cours." });
            try
            {
                var result = await session.Advance();
                return Results.Ok(result);
            }
            catch (Exception ex)
            {
                return Results.Json(new { error = ex.Message }, statusCode: 500);
            }
        });

        app.MapPost("/api/game/action", (HumanActionRequest req, GameSession session) =>
        {
            if (!session.IsActive)
                return Results.BadRequest(new { error = "Aucune partie en cours." });
            if (string.IsNullOrWhiteSpace(req.Action))
                return Results.BadRequest(new { error = "L'action ne peut pas être vide." });
            try
            {
                var result = session.SubmitHumanAction(req.Action);
                return Results.Ok(result);
            }
            catch (Exception ex)
            {
                return Results.Json(new { error = ex.Message }, statusCode: 500);
            }
        });

        app.MapPost("/api/game/fast-end", async (GameSession session) =>
        {
            if (!session.IsActive)
                return Results.BadRequest(new { error = "Aucune partie en cours." });
            try
            {
                var result = await session.FastEndScene();
                return Results.Ok(result);
            }
            catch (Exception ex)
            {
                return Results.Json(new { error = ex.Message }, statusCode: 500);
            }
        });

        app.MapPost("/api/game/next-scene", async (NextSceneRequest req, GameSession session) =>
        {
            if (!session.IsActive)
                return Results.BadRequest(new { error = "Aucune partie en cours." });
            try
            {
                var result = await session.StartNextScene(req.SceneType, req.SceneTitle);
                return Results.Ok(result);
            }
            catch (Exception ex)
            {
                return Results.Json(new { error = ex.Message }, statusCode: 500);
            }
        });
    }

    public record MessageRequest(string? Text);

    public class MessageResponse
    {
        public string? Reply { get; init; }
        public DateTime ReceivedAt { get; init; }
    }
}
