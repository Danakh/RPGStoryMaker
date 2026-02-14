using System.IO;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.FileProviders;
using Microsoft.AspNetCore.Http;
using StoryMaker;

public static class FrontendConnection
{
    // Register static file serving and API endpoints for the frontend.
    public static void Register(WebApplication app)
    {
        var frontendPath = Path.Combine(app.Environment.ContentRootPath, "..", "frontend");
        if (Directory.Exists(frontendPath))
        {
            var provider = new PhysicalFileProvider(frontendPath);
            app.UseFileServer(new FileServerOptions { FileProvider = provider, EnableDefaultFiles = true, EnableDirectoryBrowsing = false });
        }

        // Message endpoint
        app.MapPost("/api/message", async (MessageRequest? req, LLMManager manager) =>
        {
            if (req is null || string.IsNullOrWhiteSpace(req.Text))
                return Results.BadRequest(new { error = "Le champ 'text' est requis." });

            try
            {
                var reply = await manager.GenerateAnswer(req.Text, maxTokens: 256);
                var response = new MessageResponse { Reply = reply ?? "Réponse vide du modèle.", ReceivedAt = System.DateTime.UtcNow };
                return Results.Ok(response);
            }
            catch (System.Exception ex)
            {
                return Results.Json(new { error = "Erreur LLM: " + ex.Message }, statusCode: StatusCodes.Status500InternalServerError);
            }
        });

        // Diagnostics endpoint
        app.MapGet("/api/llm/diagnostics", (LLMManager? manager) =>
        {
            if (manager == null || manager.Wrapper == null)
                return Results.Json(new { available = false, error = "LlamaService non enregistré." }, statusCode: 500);
            var llm = manager.Wrapper;
            return Results.Json(new { available = llm.IsInitialized, error = llm.InitError, types = llm.AssemblyDiagnostics });
        });
    }

    public class MessageRequest
    {
        public string? Text { get; set; }
    }

    public class MessageResponse
    {
        public string? Reply { get; set; }
        public DateTime ReceivedAt { get; set; }
    }
}
