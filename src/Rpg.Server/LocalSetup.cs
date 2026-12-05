using Rpg.AI;
using Rpg.AI.Configuration;
using Rpg.Contracts;
using Rpg.Localization;

namespace Rpg.Server;

/// <summary>
/// The first-run assistant of local Soroto (Tools page): what the machine can run (<see cref="VideoMemory"/>), the models
/// recommended for it (<see cref="ModelRecommendations"/>), and setting models up from the browser — the browser is on the same
/// machine, so an API key typed there stays on it. Mapped in local mode only: the public server has no such routes.
/// </summary>
public static class LocalSetup
{
    private static readonly Lazy<VideoMemory?> Memory = new(VideoMemory.Detect);

    public static void MapLocalSetup(this WebApplication app)
    {
        if (!LocalMode.IsOn(app.Configuration))
            return;
        var api = app.MapGroup("/api/local");
        api.MapGet("/setup", (HttpContext context, IConfiguration configuration) => Describe(Memory.Value, Endpoints.LanguageOf(context), DemoUrl(configuration)));
        api.MapGet("/update", (IServiceProvider services, IConfiguration configuration) => services.GetService<UpdateCheck>() is { } updates
            ? new UpdateDto(updates.CurrentVersion, updates.Available?.Version, updates.Available?.Url, updates.Enabled, IssuesUrl(configuration))
            : new UpdateDto(SorotoVersion.Current, null, null, false, IssuesUrl(configuration)));
        api.MapPost("/models/detect", async (LocalModules modules, CancellationToken ct) =>
        {
            var (found, added) = await modules.DetectAsync(ct);
            return new LocalDetectResultDto(found, added);
        });
        api.MapPost("/models", async (LocalModelRequest request, HttpContext context, LocalModules modules) =>
        {
            var language = Endpoints.LanguageOf(context);
            if (Validate(request) is { } error)
                return Results.BadRequest(new ErrorResponse(error[language]));
            var preset = LlmPresets.Find(request.Preset)!;
            // A recommended LM Studio model is named by a search term: the model LM Studio has (loaded first) whose id holds it.
            if (preset.Id == LlmPresets.LmStudio.Id && await LmStudioModelAsync(request.Model.Trim()) is { } found)
                request = request with { Model = found };
            var module = new ModelSettings
            {
                Name = request.Name?.Trim() is { Length: > 0 } name ? name : request.Model.Trim().Length > 0 ? $"{preset.DisplayName} — {request.Model.Trim()}" : preset.DisplayName,
                Preset = preset.Id,
                BaseUrl = preset.BaseUrl,
                Model = request.Model.Trim(),
                ProtectedApiKey = request.ApiKey is { Length: > 0 } key ? modules.Secrets.Protect(key) : "",
                TimeoutSeconds = preset.Kind is LlmProviderKind.ClaudeCode or LlmProviderKind.Codex ? 600 : 300,
                ContextTokens = request.ContextTokens is > 0 ? request.ContextTokens : null,
            };
            await modules.AddAsync(module);
            var (ready, problem) = modules.Readiness(module.Id) ?? (true, null);
            return Results.Ok(new ModelOptionDto(module.Id, module.DisplayName, module.Preset, module.Model, ready, problem));
        });
    }

    /// <summary>The id of the LM Studio model whose id holds <paramref name="search"/> (loaded ones first); null when LM Studio does not answer or has none.</summary>
    private static async Task<string?> LmStudioModelAsync(string search)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            var models = await ServerTestModelProvider.ChatModelsAsync(http, LlmPresets.LmStudio.BaseUrl);
            return models.FirstOrDefault(m => string.Equals(m.Id, search, StringComparison.OrdinalIgnoreCase))?.Id
                ?? models.FirstOrDefault(m => m.Id.Contains(search, StringComparison.OrdinalIgnoreCase))?.Id;
        }
        catch (Exception ex) when (ex is LlmException or HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    /// <summary>Where testers report a problem: a new issue of configuration "Repository" (owner/name).</summary>
    public static string? IssuesUrl(IConfiguration configuration) =>
        configuration["Repository"] is { Length: > 0 } repository && repository.Contains('/') ? $"https://github.com/{repository}/issues/new/choose" : null;

    /// <summary>The demo's address: configuration "DemoUrl", else the GitHub Pages of configuration "Repository" (owner/name).</summary>
    public static string? DemoUrl(IConfiguration configuration) =>
        configuration["DemoUrl"] is { Length: > 0 } url ? url
        : configuration["Repository"]?.Split('/') is [var owner, var name] && owner.Length > 0 && name.Length > 0
            ? $"https://{owner.ToLowerInvariant()}.github.io/{name}/"
            : null;

    public static ModelSetupDto Describe(VideoMemory? memory, Language language, string? demoUrl)
    {
        var recommendations = ModelRecommendations.Current;
        RecommendedModelDto Dto(RecommendedModel m) => new(m.Name, m.Preset, m.Model, m.Ollama, m.LmStudio, m.Context, m.Score, m.Link, m.NeedsKey, m.Note[language]);
        return new ModelSetupDto(memory?.Gigabytes, memory?.Gpu, memory?.Unified ?? false, recommendations.Updated,
            [.. recommendations.Hosted.Select(Dto)],
            [.. recommendations.Tiers.OrderByDescending(t => t.MinVideoMemoryGb).Select(t => new RecommendedTierDto(t.MinVideoMemoryGb, [.. t.Models.Select(Dto)]))],
            demoUrl);
    }

    private static LocalizedText? Validate(LocalModelRequest request)
    {
        if (LlmPresets.Find(request.Preset ?? "") is not { } preset || ModelSettings.PlayerPresets.All(p => p.Id != preset.Id))
            return new($"Type de modèle inconnu : {request.Preset}.", $"Unknown model type: {request.Preset}.");
        if (request.Model is null || request.Model.Length > 200 || request.Name is { Length: > 200 })
            return new("Nom de modèle manquant ou trop long.", "Model name missing or too long.");
        if (request.ApiKey is { Length: > 1000 })
            return new("Clé d’API trop longue.", "API key too long.");
        if (preset.RequiresApiKey && string.IsNullOrWhiteSpace(request.ApiKey))
            return new($"{preset.DisplayName} demande une clé d’API.", $"{preset.DisplayName} needs an API key.");
        if (request.ContextTokens is < 0 or > 10_000_000)
            return new("Contexte invalide.", "Invalid context.");
        return null;
    }
}
