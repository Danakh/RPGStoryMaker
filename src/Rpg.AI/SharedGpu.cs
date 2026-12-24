namespace Rpg.AI;

/// <summary>
/// One graphics card for the chat models and the image model: any number of chat calls at once, or one picture alone. A picture
/// waits for the chat calls under way to end; the chat calls asked for meanwhile wait for the picture (and for the chat models
/// to be loaded again).
/// </summary>
public sealed class GpuGate
{
    private readonly object _lock = new();
    private int _chats;
    private bool _image;
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>True while a picture holds the card.</summary>
    public bool Drawing
    {
        get
        {
            lock (_lock)
                return _image;
        }
    }

    /// <summary>A chat call: waits while a picture is drawn; dispose at the end of the call.</summary>
    public Task<IDisposable> ChatAsync(CancellationToken cancellationToken = default) => EnterAsync(image: false, cancellationToken);

    /// <summary>A picture: waits for the chat calls under way; dispose once the chat models are back.</summary>
    public Task<IDisposable> ImageAsync(CancellationToken cancellationToken = default) => EnterAsync(image: true, cancellationToken);

    private async Task<IDisposable> EnterAsync(bool image, CancellationToken cancellationToken)
    {
        while (true)
        {
            Task wait;
            lock (_lock)
            {
                if (!_image && (!image || _chats == 0))
                {
                    if (image)
                        _image = true;
                    else
                        _chats++;
                    return new Lease(this, image);
                }
                wait = _changed.Task;
            }
            await wait.WaitAsync(cancellationToken);
        }
    }

    private void Leave(bool image)
    {
        TaskCompletionSource changed;
        lock (_lock)
        {
            if (image)
                _image = false;
            else
                _chats--;
            changed = _changed;
            _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        changed.TrySetResult();
    }

    private sealed class Lease(GpuGate gate, bool image) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                gate.Leave(image);
        }
    }
}

/// <summary>The local runtimes whose chat models give the graphics card up while a picture is drawn.</summary>
public enum LocalRuntimeKind
{
    LmStudio,
    Ollama,
}

/// <summary>A local runtime of chat models, by its OpenAI-compatible address.</summary>
public sealed record LocalChatRuntime(LocalRuntimeKind Kind, string BaseUrl);

/// <summary>
/// Draws a picture on the graphics card of the chat models: the chat models of <paramref name="runtimes"/> loaded now are
/// unloaded first, the picture drawn, then they are loaded again (with the context they had) in the background, the chat calls
/// waiting meanwhile through <paramref name="gate"/>. A runtime that does not answer is left alone: the picture is tried anyway.
/// </summary>
public sealed class SharedGpuImageProvider(IImageProvider inner, GpuGate gate, IReadOnlyList<LocalChatRuntime> runtimes, HttpClient http) : IImageProvider
{
    /// <summary>The reload in the background of the last picture (tests wait for it).</summary>
    public Task Reloaded { get; private set; } = Task.CompletedTask;

    public async Task<GeneratedImage> GenerateAsync(ImageRequest request, CancellationToken cancellationToken = default)
    {
        var lease = await gate.ImageAsync(cancellationToken);
        var reloads = new List<Func<Task>>();
        try
        {
            foreach (var runtime in runtimes)
                reloads.AddRange(await PauseAsync(runtime, cancellationToken));
            var image = await inner.GenerateAsync(request, cancellationToken);
            Reloaded = ReloadAsync(reloads, lease);
            return image;
        }
        catch
        {
            Reloaded = ReloadAsync(reloads, lease);
            throw;
        }
    }

    /// <summary>The card is held for the whole series: the chat models are unloaded and loaded again once, not for each picture.</summary>
    public async IAsyncEnumerable<GeneratedImage> GenerateAllAsync(IReadOnlyList<ImageRequest> requests,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var lease = await gate.ImageAsync(cancellationToken);
        var reloads = new List<Func<Task>>();
        try
        {
            foreach (var runtime in runtimes)
                reloads.AddRange(await PauseAsync(runtime, cancellationToken));
            await foreach (var image in inner.GenerateAllAsync(requests, cancellationToken))
                yield return image;
        }
        finally
        {
            Reloaded = ReloadAsync(reloads, lease);
        }
    }

    /// <summary>Unloads the runtime's models loaded now: what loads them again.</summary>
    private async Task<IReadOnlyList<Func<Task>>> PauseAsync(LocalChatRuntime runtime, CancellationToken cancellationToken)
    {
        var reloads = new List<Func<Task>>();
        try
        {
            if (runtime.Kind == LocalRuntimeKind.LmStudio)
                foreach (var instance in await LmStudioApi.LoadedAsync(http, runtime.BaseUrl, cancellationToken))
                {
                    await LmStudioApi.UnloadAsync(http, runtime.BaseUrl, instance.Id, cancellationToken);
                    reloads.Add(() => LmStudioApi.ReloadAsync(http, runtime.BaseUrl, instance.Model, instance.ContextTokens));
                }
            else
                foreach (var model in await OllamaApi.RunningAsync(http, runtime.BaseUrl, cancellationToken))
                {
                    await OllamaApi.UnloadAsync(http, runtime.BaseUrl, model, cancellationToken);
                    reloads.Add(() => OllamaApi.LoadAsync(http, runtime.BaseUrl, model));
                }
        }
        catch (Exception ex) when (ex is HttpRequestException or LlmException or System.Text.Json.JsonException or NotSupportedException
            || ex is TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            // Not running, or not this runtime: nothing to free.
        }
        return reloads;
    }

    private static async Task ReloadAsync(IReadOnlyList<Func<Task>> reloads, IDisposable lease)
    {
        await Task.Yield();
        try
        {
            foreach (var reload in reloads)
                try
                {
                    await reload();
                }
                catch (Exception ex) when (ex is HttpRequestException or LlmException or TaskCanceledException)
                {
                    // The runtime loads the model itself at the next call when it can (LM Studio's just-in-time loading, Ollama).
                }
        }
        finally
        {
            lease.Dispose();
        }
    }

    public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => inner.ListModelsAsync(cancellationToken);

    public Task<ImageServerInfo> DescribeAsync(CancellationToken cancellationToken = default) => inner.DescribeAsync(cancellationToken);
}

/// <summary>A chat model whose calls wait while a picture holds the graphics card (<see cref="GpuGate"/>), stream included.</summary>
public sealed class GpuGatedProvider(ILlmProvider inner, GpuGate gate) : ILlmProvider
{
    /// <summary>The model called once the graphics card is free.</summary>
    public ILlmProvider Inner => inner;

    public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
    {
        using var lease = await gate.ChatAsync(cancellationToken);
        return await inner.CompleteAsync(request, cancellationToken);
    }

    public async IAsyncEnumerable<string> StreamAsync(LlmRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var lease = await gate.ChatAsync(cancellationToken);
        await foreach (var chunk in inner.StreamAsync(request, cancellationToken).WithCancellation(cancellationToken))
            yield return chunk;
    }

    public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => inner.ListModelsAsync(cancellationToken);

    public Task<int?> ContextTokensAsync(CancellationToken cancellationToken = default) => inner.ContextTokensAsync(cancellationToken);

    public bool AllowsAdultContent => inner.AllowsAdultContent;
}
