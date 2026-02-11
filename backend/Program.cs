using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using System.Linq;

var builder = WebApplication.CreateBuilder(args);

// Allow frontend to call this API from any origin (adjust for production)
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy => policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod());
});


// Configure model paths (override with env vars if needed)
var modelPath = Environment.GetEnvironmentVariable("LLM_MODEL_PATH")
                ?? @"C:\\Users\\Antoine\\.lmstudio\\models\\DavidAU\\Llama-3.2-8X3B-MOE-Dark-Champion-Instruct-uncensored-abliterated-18.4B-GGUF";
builder.Services.AddSingleton(new LlamaService(modelPath));

builder.Services.AddEndpointsApiExplorer();

var app = builder.Build();

app.UseCors();

// If a sibling `frontend` folder exists, serve it as static files so the
// page can call the backend using the same origin (fetch('/api/message')).
var frontendPath = Path.Combine(builder.Environment.ContentRootPath, "..", "frontend");
if (Directory.Exists(frontendPath))
{
    var provider = new PhysicalFileProvider(frontendPath);
    app.UseFileServer(new FileServerOptions { FileProvider = provider, EnableDefaultFiles = true, EnableDirectoryBrowsing = false });
}

// Swagger not configured to avoid adding external package references here.

app.MapPost("/api/message", async (MessageRequest? req, LlamaService llm) =>
{
    if (req is null || string.IsNullOrWhiteSpace(req.Text))
        return Results.BadRequest(new { error = "Le champ 'text' est requis." });

    try
    {
        var reply = await llm.GenerateAsync(req.Text, maxTokens: 256, timeoutMs: 60_000);
        var response = new MessageResponse { Reply = reply ?? "Réponse vide du modèle.", ReceivedAt = DateTime.UtcNow };
        return Results.Ok(response);
    }
    catch (Exception ex)
    {
        return Results.Json(new { error = "Erreur LLM: " + ex.Message }, statusCode: StatusCodes.Status500InternalServerError);
    }
});

// Diagnostics endpoint to inspect LLamaSharp initialization
app.MapGet("/api/llm/diagnostics", (LlamaService? llm) =>
{
    if (llm == null)
        return Results.Json(new { available = false, error = "LlamaService non enregistré." }, statusCode: 500);
    return Results.Json(new { available = llm.IsInitialized, error = llm.InitError, types = llm.AssemblyDiagnostics });
});

app.Run();

public class MessageRequest
{
    public string? Text { get; set; }
}

public class MessageResponse
{
    public string? Reply { get; set; }
    public DateTime ReceivedAt { get; set; }
}
// LocalLlmService moved to backend/LlamaService.cs to allow multiple model integrations.

