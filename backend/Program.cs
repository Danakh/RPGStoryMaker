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
                ?? @"C:\\Users\\Antoine\\.lmstudio\\models\\lmstudio-community\\gemma-3-4b-it-GGUF";
builder.Services.AddSingleton(new LocalLlmService(modelPath));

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

app.MapPost("/api/message", async (MessageRequest? req, LocalLlmService llm) =>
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
app.MapGet("/api/llm/diagnostics", (LocalLlmService? llm) =>
{
    if (llm == null)
        return Results.Json(new { available = false, error = "LocalLlmService non enregistré." }, statusCode: 500);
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

/// <summary>
/// Service for generating text from a local GGUF model.
/// Primary attempt uses the LLamaSharp NuGet package. If not available or an error occurs,
/// it falls back to invoking a Python script (llm_infer.py) if present.
/// </summary>
public class LocalLlmService
{
    private readonly string _modelPath;
    // LLamaSharp types
    private readonly object _modelInstance;
    private readonly MethodInfo? _generateMethod;

    private readonly string? _initError;
    private readonly string? _assemblyDiagnostics;
    public bool IsInitialized => string.IsNullOrEmpty(_initError);
    public string? InitError => _initError;
    public string? AssemblyDiagnostics => _assemblyDiagnostics;

    public LocalLlmService(string modelPath)
    {
        _modelPath = modelPath;
        _initError = null;
        _assemblyDiagnostics = null;

        // Attempt to initialize but do not throw on failure. Save diagnostics for later.
        try
        {
            var asm = Assembly.Load("LLamaSharp");
            if (asm == null) throw new Exception("Impossible de charger l'assembly LLamaSharp.");

            // Search exported types for a candidate model type: class, non-abstract, with a ctor accepting string or parameterless
            Type? chosenType = null;
            ConstructorInfo? chosenCtor = null;
            MethodInfo? chosenStaticLoader = null;

            var genMethodNames = new[] { "Generate", "Infer", "Run", "CreateCompletion", "CreateCompletionAsync", "GenerateAsync", "Complete", "Predict" };

            foreach (var t in asm.GetExportedTypes())
            {
                if (!t.IsClass || t.IsAbstract) continue;

                var gen = t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
                    .FirstOrDefault(m => genMethodNames.Contains(m.Name, StringComparer.OrdinalIgnoreCase) && m.GetParameters().Length >= 1);

                if (gen == null) continue;

                var ctorWithString = t.GetConstructor(new[] { typeof(string) });
                var paramless = t.GetConstructor(Type.EmptyTypes);

                var staticLoader = t.GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .FirstOrDefault(m => m.ReturnType == t && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(string));

                if (ctorWithString != null || paramless != null || staticLoader != null)
                {
                    chosenType = t;
                    chosenCtor = ctorWithString ?? paramless;
                    chosenStaticLoader = staticLoader;
                    _generateMethod = gen;
                    break;
                }
            }

            if (chosenType == null || _generateMethod == null)
                throw new Exception("Type de modèle LLamaSharp introuvable ou incapable de générer du texte (vérifie la version du package).");

            // Instantiate model
            if (chosenCtor != null && chosenCtor.GetParameters().Length == 1 && chosenCtor.GetParameters()[0].ParameterType == typeof(string))
            {
                _modelInstance = chosenCtor.Invoke(new object[] { _modelPath });
            }
            else if (chosenStaticLoader != null)
            {
                _modelInstance = chosenStaticLoader.Invoke(null, new object[] { _modelPath })!;
            }
            else if (chosenCtor != null)
            {
                _modelInstance = chosenCtor.Invoke(Array.Empty<object>());
                var prop = chosenType.GetProperty("ModelPath") ?? chosenType.GetProperty("Path") ?? chosenType.GetProperty("Model");
                if (prop != null && prop.CanWrite)
                {
                    prop.SetValue(_modelInstance, _modelPath);
                }
                else
                {
                    var loadMethod = chosenType.GetMethod("Load", BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
                    if (loadMethod != null && loadMethod.GetParameters().Length == 1 && loadMethod.GetParameters()[0].ParameterType == typeof(string))
                    {
                        loadMethod.Invoke(_modelInstance, new object[] { _modelPath });
                    }
                }
            }
            else
            {
                throw new Exception("Impossible d'instancier le type modèle LLamaSharp.");
            }

            // success: leave _initError null
        }
        catch (Exception ex)
        {
            // collect diagnostics from assembly if possible
            try
            {
                var asm = Assembly.Load("LLamaSharp");
                var types = string.Join("; ", asm.GetExportedTypes().Select(t => t.FullName));
                _assemblyDiagnostics = types;
            }
            catch { _assemblyDiagnostics = null; }

            _initError = ex.Message + (string.IsNullOrEmpty(_assemblyDiagnostics) ? "" : "; available types: " + _assemblyDiagnostics);
        }
    }

    public async Task<string?> GenerateAsync(string prompt, int maxTokens = 256, int timeoutMs = 30000)
    {
        if (!string.IsNullOrEmpty(_initError))
        {
            throw new Exception("LLamaSharp non initialisé: " + _initError);
        }

        // Build parameters depending on method signature
        var mi = _generateMethod!;
        var pars = mi.GetParameters();
        object?[] args;

        if (pars.Length == 1 && pars[0].ParameterType == typeof(string))
        {
            args = new object?[] { prompt };
        }
        else
        {
            // Common signature: (string prompt, int maxTokens, float temperature)
            args = new object?[pars.Length];
            for (int i = 0; i < pars.Length; i++)
            {
                var p = pars[i];
                if (p.ParameterType == typeof(string)) args[i] = prompt;
                else if (p.ParameterType == typeof(int)) args[i] = maxTokens;
                else if (p.ParameterType == typeof(float) || p.ParameterType == typeof(double)) args[i] = 0.7f;
                else args[i] = Type.Missing;
            }
        }

        try
        {
            var result = mi.Invoke(_modelInstance, args);

            if (result is Task task)
            {
                // Await Task and try to extract Result property
                await task.WaitAsync(TimeSpan.FromMilliseconds(timeoutMs));
                var resProp = task.GetType().GetProperty("Result");
                var res = resProp?.GetValue(task);
                return res?.ToString();
            }

            return result?.ToString();
        }
        catch (TargetInvocationException tie)
        {
            throw new Exception("Erreur lors de l'appel à LLamaSharp: " + tie.InnerException?.Message, tie.InnerException);
        }
    }
}

