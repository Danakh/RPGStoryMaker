using Rpg.AI;

namespace Rpg.AI.Configuration;

/// <summary>
/// Looks for models usable on this machine: Claude Code or Codex installed (and its version answers), LM Studio running with models
/// loaded, Ollama running with models installed. Each finding is a ready-made <see cref="ModelSettings"/>.
/// </summary>
public static class ModelDetection
{
    public static async Task<IReadOnlyList<ModelSettings>> DetectAsync(Func<HttpClient> httpClient, CancellationToken cancellationToken = default)
    {
        var claude = DetectClaudeCodeAsync(cancellationToken);
        var codex = DetectCodexAsync(cancellationToken);
        var lmStudio = DetectLmStudioAsync(httpClient(), cancellationToken);
        var ollama = DetectOllamaAsync(httpClient(), cancellationToken);
        await Task.WhenAll(claude, codex, lmStudio, ollama);
        return [.. claude.Result, .. codex.Result, .. lmStudio.Result, .. ollama.Result];
    }

    private static async Task<IReadOnlyList<ModelSettings>> DetectClaudeCodeAsync(CancellationToken cancellationToken)
    {
        try
        {
            var provider = new ClaudeCodeProvider(new LlmProviderOptions { Kind = LlmProviderKind.ClaudeCode, BaseUrl = ClaudeCodeProvider.DefaultCommand, Timeout = TimeSpan.FromSeconds(15) });
            await provider.ListModelsAsync(cancellationToken);
            return [new ModelSettings { Name = "Claude Code — Sonnet", Preset = LlmPresets.ClaudeCode.Id, BaseUrl = ClaudeCodeProvider.DefaultCommand, Model = "sonnet", TimeoutSeconds = 600 }];
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return [];
        }
    }

    private static async Task<IReadOnlyList<ModelSettings>> DetectCodexAsync(CancellationToken cancellationToken)
    {
        try
        {
            var provider = new CodexProvider(new LlmProviderOptions { Kind = LlmProviderKind.Codex, BaseUrl = CodexProvider.DefaultCommand, Timeout = TimeSpan.FromSeconds(15) });
            await provider.ListModelsAsync(cancellationToken);
            return [new ModelSettings { Name = "Codex", Preset = LlmPresets.Codex.Id, BaseUrl = CodexProvider.DefaultCommand, Model = "", TimeoutSeconds = 600 }];
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return [];
        }
    }

    private static async Task<IReadOnlyList<ModelSettings>> DetectLmStudioAsync(HttpClient http, CancellationToken cancellationToken)
    {
        using (http)
        {
            http.Timeout = TimeSpan.FromSeconds(5);
            try
            {
                // The loaded models; with none loaded (LM Studio loads a model on the first request), the first one downloaded:
                // the model can be changed afterwards, among LM Studio's.
                var models = await ServerTestModelProvider.ChatModelsAsync(http, LlmPresets.LmStudio.BaseUrl, cancellationToken);
                var loaded = models.Where(m => m.Loaded).Select(m => m.Id).ToList();
                if (loaded.Count == 0 && models.Count > 0)
                    loaded.Add(models[0].Id);
                return [.. loaded.Select(model => new ModelSettings { Name = $"LM Studio — {model}", Preset = LlmPresets.LmStudio.Id, BaseUrl = LlmPresets.LmStudio.BaseUrl, Model = model })];
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                return [];
            }
        }
    }

    private static async Task<IReadOnlyList<ModelSettings>> DetectOllamaAsync(HttpClient http, CancellationToken cancellationToken)
    {
        using (http)
        {
            try
            {
                var provider = LlmProviderFactory.Create(new LlmProviderOptions { BaseUrl = LlmPresets.Ollama.BaseUrl, Timeout = TimeSpan.FromSeconds(5) }, http);
                var models = await provider.ListModelsAsync(cancellationToken);
                return [.. models.Select(model => new ModelSettings { Name = $"Ollama — {model}", Preset = LlmPresets.Ollama.Id, BaseUrl = LlmPresets.Ollama.BaseUrl, Model = model })];
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                return [];
            }
        }
    }
}
