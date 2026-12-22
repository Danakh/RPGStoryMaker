using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rpg.AI;

/// <summary>
/// stable-diffusion.cpp's own API (sd-server started with <c>--model-dir</c>). The models to choose from are its recipes whose
/// files are all named (<c>&lt;model dir&gt;/recipes/*.json</c> with a <c>models</c> object: <c>GET /sdcpp/v1/recipes</c>); each
/// carries its size, steps, CFG and sampler, which apply when a request leaves them out — so a request names its recipe and sends
/// no CFG nor sampler, and the steps only when the player set them. A drawing is a job: <c>POST /sdcpp/v1/img_gen</c>, then
/// <c>GET /sdcpp/v1/jobs/{id}</c> until it ends (cancelled with <c>POST …/cancel</c> when the caller gives up). No model chosen:
/// the one loaded now (<c>GET /sdcpp/v1/models/status</c>), else the first ready recipe. A server without these routes (an older
/// one, started with its model) is called through the web UI API instead.
/// </summary>
public sealed class StableDiffusionCppProvider(HttpClient http, ImageProviderOptions options) : IImageProvider
{
    private const string Server = "stable-diffusion.cpp";

    /// <summary>How often a running job is asked about (tests set it to nothing).</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(500);

    private string Root
    {
        get
        {
            var root = ImageProviders.Root(options.BaseUrl);
            foreach (var suffix in (string[])["/sdcpp/v1", "/sdapi/v1", "/v1"])
                if (root.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    return root[..^suffix.Length];
            return root;
        }
    }

    public async Task<GeneratedImage> GenerateAsync(ImageRequest request, CancellationToken cancellationToken = default)
    {
        var info = await DescribeNativeAsync(cancellationToken);
        if (info is null)
            return await new StableDiffusionWebUiProvider(http, options).GenerateAsync(request, cancellationToken);
        var recipe = string.IsNullOrWhiteSpace(options.Model) ? info.Current ?? info.Models.FirstOrDefault()?.Id : options.Model.Trim();
        if (recipe is null && !info.Configured)
            throw new LlmException(
                $"{Server} n’a aucun modèle prêt : ajoutez une recette avec ses fichiers dans le dossier recipes de ses modèles, ou lancez-le avec un modèle.",
                $"{Server} has no model ready: add a recipe naming its files in the recipes folder of its models, or start it with a model.",
                failure: LlmFailure.NotFound);
        var body = new JobRequest(request.Prompt, request.NegativePrompt ?? "", request.Width, request.Height, request.Seed ?? -1,
            options.Steps is { } steps ? new SampleParams(Math.Clamp(steps, 1, 150)) : null, recipe is null ? null : new ModelChoice(recipe));
        using var submit = new HttpRequestMessage(HttpMethod.Post, $"{Root}/sdcpp/v1/img_gen") { Content = JsonContent.Create(body, options: ImageProviders.Json) };
        Job job;
        using (var response = await ImageProviders.SendAsync(http, submit, Server, cancellationToken))
            job = await response.Content.ReadFromJsonAsync<Job>(ImageProviders.Json, cancellationToken)
                ?? throw new LlmException($"{Server} n’a pas créé le dessin.", $"{Server} did not create the drawing.");
        try
        {
            while (job.Status is not ("completed" or "failed" or "cancelled"))
            {
                await Task.Delay(PollInterval, cancellationToken);
                using var poll = new HttpRequestMessage(HttpMethod.Get, $"{Root}/sdcpp/v1/jobs/{Uri.EscapeDataString(job.Id)}");
                using var response = await ImageProviders.SendAsync(http, poll, Server, cancellationToken);
                job = await response.Content.ReadFromJsonAsync<Job>(ImageProviders.Json, cancellationToken) ?? job;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The server would go on drawing for nobody.
            try
            {
                using var cancel = new HttpRequestMessage(HttpMethod.Post, $"{Root}/sdcpp/v1/jobs/{Uri.EscapeDataString(job.Id)}/cancel");
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                using var _ = await http.SendAsync(cancel, timeout.Token);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
            {
            }
            throw;
        }
        if (job.Status != "completed")
            throw new LlmException($"{Server} n’a pas pu dessiner{Model(recipe)} : {job.Error?.Message ?? job.Status}.",
                $"{Server} could not draw{Model(recipe)}: {job.Error?.Message ?? job.Status}.");
        return ImageProviders.Decode(job.Result?.Images?.FirstOrDefault()?.B64Json, Server);
    }

    private static string Model(string? recipe) => recipe is null ? "" : $" ({recipe})";

    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) =>
        [.. (await DescribeAsync(cancellationToken)).Models.Select(m => m.Id)];

    public async Task<ImageServerInfo> DescribeAsync(CancellationToken cancellationToken = default) =>
        await DescribeNativeAsync(cancellationToken) is { } info ? new ImageServerInfo(info.Models, info.Current)
            : new ImageServerInfo([.. (await new StableDiffusionWebUiProvider(http, options).ListModelsAsync(cancellationToken)).Select(m => new ImageModelInfo(m, m))], null);

    private sealed record NativeInfo(IReadOnlyList<ImageModelInfo> Models, string? Current, bool Configured);

    /// <summary>The ready recipes and the model loaded now; null for a server without the native routes.</summary>
    private async Task<NativeInfo?> DescribeNativeAsync(CancellationToken cancellationToken)
    {
        RecipeList? recipes;
        using (var message = new HttpRequestMessage(HttpMethod.Get, $"{Root}/sdcpp/v1/recipes"))
        {
            try
            {
                using var response = await ImageProviders.SendAsync(http, message, Server, cancellationToken);
                recipes = await response.Content.ReadFromJsonAsync<RecipeList>(ImageProviders.Json, cancellationToken);
            }
            catch (LlmException ex) when (ex.Failure == LlmFailure.NotFound)
            {
                return null;
            }
            catch (JsonException)
            {
                return null;
            }
        }
        Status? status = null;
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Get, $"{Root}/sdcpp/v1/models/status");
            using var response = await ImageProviders.SendAsync(http, message, Server, cancellationToken);
            status = await response.Content.ReadFromJsonAsync<Status>(ImageProviders.Json, cancellationToken);
        }
        catch (Exception ex) when (ex is LlmException or JsonException)
        {
        }
        var ready = (recipes?.Recipes ?? []).Where(Ready).ToList();
        var models = ready.Select(r => new ImageModelInfo(r.Id, r.Name ?? r.Id, r.Description, r.Defaults?.Width, r.Defaults?.Height, r.Defaults?.Steps, r.ModelUrl)).ToList();
        var current = status?.Recipe is { } loaded && ready.Any(r => r.Id == loaded) ? loaded : null;
        return new NativeInfo(models, current, status?.State == "configured");
    }

    /// <summary>A recipe whose files are named: every required slot, and one of each "one of these" group.</summary>
    private static bool Ready(Recipe recipe)
    {
        var named = recipe.Models?.Where(m => !string.IsNullOrEmpty(m.Value)).Select(m => m.Key).ToHashSet() ?? [];
        return named.Count > 0
            && (recipe.Slots ?? []).Where(s => s.Required).All(s => named.Contains(s.Id))
            && (recipe.RequiredAny ?? []).All(group => group.Any(named.Contains));
    }

    private sealed record JobRequest(
        string Prompt,
        [property: JsonPropertyName("negative_prompt")] string NegativePrompt,
        int Width,
        int Height,
        long Seed,
        [property: JsonPropertyName("sample_params")] SampleParams? SampleParams,
        ModelChoice? Model);

    private sealed record SampleParams([property: JsonPropertyName("sample_steps")] int SampleSteps);

    private sealed record ModelChoice(string Recipe);

    private sealed record Job(string Id, string Status, JobResult? Result, JobError? Error);

    private sealed record JobResult(List<JobImage>? Images);

    private sealed record JobImage([property: JsonPropertyName("b64_json")] string? B64Json);

    private sealed record JobError(string? Code, string? Message);

    private sealed record RecipeList(List<Recipe>? Recipes);

    private sealed record Recipe(
        string Id,
        string? Name,
        string? Description,
        [property: JsonPropertyName("model_url")] string? ModelUrl,
        List<Slot>? Slots,
        [property: JsonPropertyName("required_any")] List<List<string>>? RequiredAny,
        Dictionary<string, string?>? Models,
        RecipeDefaults? Defaults);

    private sealed record Slot(string Id, bool Required);

    private sealed record RecipeDefaults(int? Width, int? Height, int? Steps);

    private sealed record Status(string? State, string? Recipe);
}
