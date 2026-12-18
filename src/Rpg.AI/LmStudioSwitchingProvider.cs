using System.Runtime.CompilerServices;

namespace Rpg.AI;

/// <summary>
/// An LM Studio model used by turns with another LM Studio model, on one graphics card that holds a single one: before each call
/// it has LM Studio load its model (with its context) after unloading the others (<see cref="LmStudioApi.LoadAsync"/>). The calls
/// of every such provider wait for each other, so that one call never sees its model unloaded under it.
/// </summary>
public sealed class LmStudioSwitchingProvider(ILlmProvider inner, HttpClient control, string baseUrl, string model, int? contextTokens) : ILlmProvider
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            await LoadAsync(cancellationToken);
            return await inner.CompleteAsync(request, cancellationToken);
        }
        finally
        {
            Gate.Release();
        }
    }

    public async IAsyncEnumerable<string> StreamAsync(LlmRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            await LoadAsync(cancellationToken);
            await foreach (var chunk in inner.StreamAsync(request, cancellationToken))
                yield return chunk;
        }
        finally
        {
            Gate.Release();
        }
    }

    public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => inner.ListModelsAsync(cancellationToken);

    public Task<int?> ContextTokensAsync(CancellationToken cancellationToken = default) =>
        contextTokens is { } set ? Task.FromResult<int?>(set) : inner.ContextTokensAsync(cancellationToken);

    public bool AllowsAdultContent => inner.AllowsAdultContent;

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            await LmStudioApi.LoadAsync(control, baseUrl, model, contextTokens, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new LlmException($"Impossible de faire charger {model} par LM Studio : {ex.Message}", $"Cannot have LM Studio load {model}: {ex.Message}", ex, LlmFailure.Unreachable);
        }
    }
}
