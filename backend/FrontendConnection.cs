using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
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

        // ── Diagnostics / freeform chat ───────────────────────────────────────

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

        // ── Worlds ────────────────────────────────────────────────────────────

        app.MapGet("/api/worlds", (DataStore store) => Results.Ok(store.GetWorlds()));

        app.MapPost("/api/worlds", (WorldData world, DataStore store) =>
        {
            if (string.IsNullOrWhiteSpace(world.Name))
                return Results.BadRequest(new { error = "Le nom du monde est requis." });
            return Results.Ok(store.SaveWorld(world));
        });

        app.MapDelete("/api/worlds/{id}", (string id, DataStore store) =>
            store.DeleteWorld(id) ? Results.Ok() : Results.NotFound());

        // ── Characters ────────────────────────────────────────────────────────

        app.MapGet("/api/characters", (DataStore store) => Results.Ok(store.GetCharacters()));

        app.MapPost("/api/characters", (CharacterData character, DataStore store) =>
        {
            if (string.IsNullOrWhiteSpace(character.Name))
                return Results.BadRequest(new { error = "Le nom du personnage est requis." });
            return Results.Ok(store.SaveCharacter(character));
        });

        app.MapDelete("/api/characters/{id}", (string id, DataStore store) =>
            store.DeleteCharacter(id) ? Results.Ok() : Results.NotFound());

        // Default scene types offered when creating a story (the player can edit them).
        app.MapGet("/api/scene-types/defaults", (LocalizedStrings localized) =>
            Results.Ok(localized.DefaultSceneTypes));

        // ── Stories ───────────────────────────────────────────────────────────

        app.MapGet("/api/stories", (DataStore store) =>
            Results.Ok(store.GetStories().Select(s => new
            {
                s.Id,
                s.Title,
                WorldName = s.World.Name,
                ProtagonistName = s.Protagonist.Name,
                Companions = s.Companions.Select(c => c.Name).ToList(),
                ChapterCount = s.Chapters.Count,
                s.UpdatedAt
            })));

        app.MapPost("/api/stories", (CreateStoryRequest req, DataStore store, LocalizedStrings localized) =>
        {
            var world = store.GetWorld(req.WorldId);
            if (world == null)
                return Results.BadRequest(new { error = "Monde introuvable." });
            var protagonist = store.GetCharacter(req.ProtagonistId);
            if (protagonist == null)
                return Results.BadRequest(new { error = "Protagoniste introuvable." });

            var companions = req.CompanionIds
                .Select(store.GetCharacter)
                .Where(c => c != null && c.Id != protagonist.Id)
                .Select(c => c!)
                .ToList();

            var story = new StoryData
            {
                Title = string.IsNullOrWhiteSpace(req.Title) ? localized.DefaultFirstSceneTitle : req.Title,
                World = world,
                Protagonist = protagonist,
                Companions = companions,
                Traits = req.Traits.Where(t => !string.IsNullOrWhiteSpace(t)).ToList(),
                SceneTypes = req.SceneTypes.Count > 0 ? req.SceneTypes : localized.DefaultSceneTypes,
                ProtagonistControlledByHuman = req.ProtagonistControlledByHuman
            };
            store.SaveStory(story);
            return Results.Ok(new { story.Id });
        });

        app.MapGet("/api/stories/{id}", (string id, DataStore store) =>
        {
            var story = store.GetStory(id);
            return story == null ? Results.NotFound() : Results.Ok(story);
        });

        app.MapDelete("/api/stories/{id}", (string id, DataStore store) =>
            store.DeleteStory(id) ? Results.Ok() : Results.NotFound());

        // Opens a story for play (generates the opening narration if it is new).
        app.MapPost("/api/stories/{id}/open", async (string id, GameSession session, LLMManager manager) =>
        {
            if (!manager.IsInitialized)
                return Results.Json(new { error = "Le modèle LLM n'est pas encore chargé." }, statusCode: 503);
            return await Guard(async () => Results.Ok(await session.OpenStory(id, manager.Model)));
        });

        // ── Active game ───────────────────────────────────────────────────────

        app.MapGet("/api/game/state", (GameSession session) =>
            GuardSync(() => Results.Ok(session.GetState())));

        app.MapPost("/api/game/advance", async (GameSession session) =>
            await Guard(async () => Results.Ok(await session.Advance())));

        app.MapPost("/api/game/action", (HumanActionRequest req, GameSession session) =>
        {
            if (string.IsNullOrWhiteSpace(req.Action))
                return Results.BadRequest(new { error = "L'action ne peut pas être vide." });
            return GuardSync(() => Results.Ok(session.SubmitHumanAction(req.Action)));
        });

        app.MapPost("/api/game/control", (ControlRequest req, GameSession session) =>
            GuardSync(() => Results.Ok(session.SetProtagonistControl(req.ControlledByHuman))));

        app.MapPost("/api/game/skip-scene", async (GameSession session) =>
            await Guard(async () => Results.Ok(await session.SkipScene())));

        app.MapPost("/api/game/next-scene", async (NextSceneRequest req, GameSession session) =>
            await Guard(async () => Results.Ok(await session.StartNextScene(req.SceneType, req.SceneTitle))));
    }

    private static async Task<IResult> Guard(Func<Task<IResult>> action)
    {
        try { return await action(); }
        catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
        catch (Exception ex) { return Results.Json(new { error = ex.Message }, statusCode: 500); }
    }

    private static IResult GuardSync(Func<IResult> action)
    {
        try { return action(); }
        catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
        catch (Exception ex) { return Results.Json(new { error = ex.Message }, statusCode: 500); }
    }

    public record MessageRequest(string? Text);

    public class MessageResponse
    {
        public string? Reply { get; init; }
        public DateTime ReceivedAt { get; init; }
    }
}
