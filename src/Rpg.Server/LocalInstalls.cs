using System.Collections.Concurrent;
using Rpg.AI;
using Rpg.AI.Configuration;
using Rpg.Contracts;
using Rpg.Localization;

namespace Rpg.Server;

/// <summary>
/// The recommended local models of the assistant (local Soroto, Tools page) on this machine: where each one stands in LM Studio
/// (preferred when it answers and can fetch the model) or Ollama, downloading it, loading it — a model loaded from the assistant
/// is added to the machine's models when it is not there yet. Downloads run in LM Studio or Ollama; this keeps their progress.
/// </summary>
public sealed class LocalInstalls(HttpClient http, string lmStudioUrl, string ollamaUrl, LocalModules modules)
{
    private static readonly TimeSpan Probe = TimeSpan.FromSeconds(3);

    private readonly ConcurrentDictionary<string, Download> _downloads = new();

    private sealed class Download(string runtime)
    {
        public string Runtime { get; } = runtime;
        public string? LmStudioJob { get; init; }
        public LocalDownload Progress { get; set; } = new(null, null, false, null);
    }

    /// <summary>A local model of the recommendations, by name; null when there is none.</summary>
    public static RecommendedModel? Find(string? name) =>
        ModelRecommendations.Current.Tiers.SelectMany(t => t.Models).FirstOrDefault(m => m.Name == name);

    /// <summary>The chat models LM Studio and Ollama have on disk (those that answer within a few seconds), loaded ones first.</summary>
    public async Task<IReadOnlyList<LocalRuntimeModelDto>> PresentAsync(CancellationToken cancellationToken = default)
    {
        var lmStudio = TryAsync(() => LmStudioApi.ModelsAsync(http, lmStudioUrl, cancellationToken), cancellationToken);
        var ollama = TryAsync(() => OllamaApi.ModelsAsync(http, ollamaUrl, cancellationToken), cancellationToken);
        IEnumerable<LocalRuntimeModelDto> Of(string runtime, IReadOnlyList<LocalRuntimeModel>? models) =>
            (models ?? []).Select(m => new LocalRuntimeModelDto(runtime, m.Id, m.Loaded, m.MaxContext));
        return [.. Of("lmstudio", await lmStudio).Concat(Of("ollama", await ollama)).OrderByDescending(m => m.Loaded)];
    }

    public async Task<LocalModelStateDto> StateAsync(RecommendedModel model, Language language, CancellationToken cancellationToken = default)
    {
        if (_loads.TryGetValue(model.Name, out var load))
        {
            if (load.Task is not { IsCompleted: true })
                return new LocalModelStateDto(model.Name, load.Runtime, "loading");
            _loads.TryRemove(model.Name, out _);
            if (load.Error is { } error)
                return new LocalModelStateDto(model.Name, load.Runtime, "failed", Problem: error[language]);
        }
        if (await LmStudioModelsAsync(model, cancellationToken) is { } lmStudio)
            return await LmStudioStateAsync(model, lmStudio, language, cancellationToken);
        if (model.Ollama is { } tag && await TryAsync(() => OllamaApi.ModelsAsync(http, ollamaUrl, cancellationToken), cancellationToken) is { } ollama)
            return OllamaState(model, tag, ollama, language);
        return new LocalModelStateDto(model.Name, null, "no-runtime");
    }

    public async Task<LocalModelStateDto> DownloadAsync(RecommendedModel model, Language language, CancellationToken cancellationToken = default)
    {
        var state = await StateAsync(model, language, cancellationToken);
        if (state.Status is not ("missing" or "failed"))
            return state;
        try
        {
            if (state.Runtime == "lmstudio")
            {
                var job = await LmStudioApi.DownloadAsync(http, lmStudioUrl, model.LmStudioDownload!, model.LmStudioQuantization, cancellationToken);
                if (job is not null)
                    _downloads[model.Name] = new Download("lmstudio") { LmStudioJob = job };
            }
            else
            {
                var download = new Download("ollama");
                _downloads[model.Name] = download;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await OllamaApi.PullAsync(http, ollamaUrl, model.Ollama!, p => download.Progress = p);
                        download.Progress = download.Progress with { Done = true };
                    }
                    catch (Exception ex) when (ex is HttpRequestException or LlmException or IOException or TaskCanceledException or System.Text.Json.JsonException)
                    {
                        download.Progress = download.Progress with { Done = true, Error = ex is LocalizedException localized ? localized.Text.English : ex.Message };
                    }
                }, CancellationToken.None);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or LlmException)
        {
            return state with { Status = "failed", Problem = Message(ex, language) };
        }
        return await StateAsync(model, language, cancellationToken);
    }

    /// <summary>
    /// Starts loading the model (LM Studio: after unloading the others, with the recommended context) and adds it to the machine's
    /// models; the state says "loading" until it is done (a large model takes a minute or more).
    /// </summary>
    public async Task<LocalModelStateDto> LoadAsync(RecommendedModel model, Language language, CancellationToken cancellationToken = default)
    {
        var state = await StateAsync(model, language, cancellationToken);
        if (state.Status is not ("present" or "loaded") || state.ModelId is not { } id)
            return state;
        if (state.Status == "loaded")
        {
            await AddAsync(model, state.Runtime!, id);
            return state;
        }
        var load = new Load(state.Runtime!);
        _loads[model.Name] = load;
        load.Task = Task.Run(async () =>
        {
            try
            {
                if (load.Runtime == "lmstudio")
                    await LmStudioApi.LoadAsync(http, lmStudioUrl, id, model.Context);
                else
                    await OllamaApi.LoadAsync(http, ollamaUrl, id);
                await AddAsync(model, load.Runtime, id);
            }
            catch (Exception ex) when (ex is HttpRequestException or LlmException or TaskCanceledException)
            {
                load.Error = ex is LocalizedException localized ? localized.Text : new LocalizedText(ex.Message, ex.Message);
            }
        }, CancellationToken.None);
        return await StateAsync(model, language, cancellationToken);
    }

    private readonly ConcurrentDictionary<string, Load> _loads = new();

    private sealed class Load(string runtime)
    {
        public string Runtime { get; } = runtime;
        public Task? Task { get; set; }
        public LocalizedText? Error { get; set; }
    }

    /// <summary>Adds the loaded model to the machine's models unless it is there already (same type and id).</summary>
    private async Task AddAsync(RecommendedModel model, string runtime, string id)
    {
        var preset = runtime == "lmstudio" ? LlmPresets.LmStudio : LlmPresets.Ollama;
        if (modules.Settings.All(m => !(m.Preset == preset.Id && string.Equals(m.Model, id, StringComparison.OrdinalIgnoreCase))))
        {
            await modules.AddAsync(new ModelSettings
            {
                Name = $"{preset.DisplayName} — {model.Name}",
                Preset = preset.Id,
                BaseUrl = preset.BaseUrl,
                Model = id,
                TimeoutSeconds = 300,
                ContextTokens = model.Context,
            });
        }
    }

    /// <summary>LM Studio's models when it answers and has or can fetch this one; else null (Ollama's turn).</summary>
    private async Task<IReadOnlyList<LocalRuntimeModel>?> LmStudioModelsAsync(RecommendedModel model, CancellationToken cancellationToken)
    {
        if (model.LmStudio is null && model.LmStudioDownload is null)
            return null;
        var models = await TryAsync(() => LmStudioApi.ModelsAsync(http, lmStudioUrl, cancellationToken), cancellationToken);
        return models is not null && (model.LmStudioDownload is not null || LmStudioMatch(model, models) is not null || model.Ollama is null) ? models : null;
    }

    private async Task<LocalModelStateDto> LmStudioStateAsync(RecommendedModel model, IReadOnlyList<LocalRuntimeModel> models, Language language,
        CancellationToken cancellationToken)
    {
        if (_downloads.TryGetValue(model.Name, out var download) && download.LmStudioJob is { } job)
        {
            try
            {
                download.Progress = await LmStudioApi.DownloadStatusAsync(http, lmStudioUrl, job, cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or LlmException)
            {
                download.Progress = download.Progress with { Done = true, Error = Message(ex, language) };
            }
            if (Downloading(model, download, "lmstudio") is { } state)
                return state;
            models = await TryAsync(() => LmStudioApi.ModelsAsync(http, lmStudioUrl, cancellationToken), cancellationToken) ?? models;
        }
        if (LmStudioMatch(model, models) is { } found)
            return new LocalModelStateDto(model.Name, "lmstudio", found.Loaded ? "loaded" : "present", found.Id);
        return model.LmStudioDownload is null
            ? new LocalModelStateDto(model.Name, "lmstudio", "no-runtime", Problem: LocalizedText.Create(l => l.Pick(
                $"Cherchez « {model.LmStudio} » dans LM Studio pour le télécharger.", $"Search \"{model.LmStudio}\" in LM Studio to download it."))[language])
            : new LocalModelStateDto(model.Name, "lmstudio", "missing");
    }

    private LocalModelStateDto OllamaState(RecommendedModel model, string tag, IReadOnlyList<LocalRuntimeModel> models, Language language)
    {
        if (_downloads.TryGetValue(model.Name, out var download) && download.Runtime == "ollama" && Downloading(model, download, "ollama") is { } state)
            return state;
        return models.FirstOrDefault(m => OllamaApi.Same(m.Id, tag)) is { } found
            ? new LocalModelStateDto(model.Name, "ollama", found.Loaded ? "loaded" : "present", found.Id)
            : new LocalModelStateDto(model.Name, "ollama", "missing");
    }

    /// <summary>The state while a download runs or after it failed (then forgotten: the next try starts over); null once it is done.</summary>
    private LocalModelStateDto? Downloading(RecommendedModel model, Download download, string runtime)
    {
        var progress = download.Progress;
        if (!progress.Done)
            return new LocalModelStateDto(model.Name, runtime, "downloading", DownloadedBytes: progress.Downloaded, TotalBytes: progress.Total);
        _downloads.TryRemove(model.Name, out _);
        return progress.Error is { } error ? new LocalModelStateDto(model.Name, runtime, "failed", Problem: error) : null;
    }

    /// <summary>The LM Studio model holding the search term: a loaded one first, then the exact id, then any.</summary>
    private static LocalRuntimeModel? LmStudioMatch(RecommendedModel model, IReadOnlyList<LocalRuntimeModel> models)
    {
        if (model.LmStudio is not { } search)
            return null;
        var matching = models.Where(m => m.Id.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
        return matching.FirstOrDefault(m => m.Loaded) ?? matching.FirstOrDefault(m => LmStudioApi.Same(m.Id, search)) ?? matching.FirstOrDefault();
    }

    /// <summary>The runtime's answer, or null when it does not answer within a few seconds.</summary>
    private static async Task<T?> TryAsync<T>(Func<Task<T>> call, CancellationToken cancellationToken) where T : class
    {
        try
        {
            return await call().WaitAsync(Probe, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or LlmException or TimeoutException or System.Text.Json.JsonException
            || ex is TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    private static string Message(Exception ex, Language language) => ex is LocalizedException localized ? localized.Text[language] : ex.Message;
}
