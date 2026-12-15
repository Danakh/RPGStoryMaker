using System.Runtime.CompilerServices;

namespace Rpg.AI;

/// <summary>
/// Fake model returning pre-recorded answers in order. Used by tests and scripted CLI runs
/// so that game logic can be exercised without any real model.
/// </summary>
public sealed class ScriptedProvider(IEnumerable<string> responses) : ILlmProvider
{
    private readonly Queue<string> _responses = new(responses);
    private readonly List<LlmRequest> _requests = [];

    /// <summary>For tests: whether the scripted model counts as declared fit for adult content.</summary>
    public bool AllowsAdultContent { get; init; }

    /// <summary>Every request received, in order, for assertions.</summary>
    public IReadOnlyList<LlmRequest> Requests => _requests;

    public int RemainingResponses => _responses.Count;

    /// <summary>The context the provider says its model holds (<see cref="ILlmProvider.ContextTokensAsync"/>); null: unknown.</summary>
    public int? ContextTokens { get; init; }

    /// <summary>The prompt tokens reported for a request (<see cref="LlmRequest.OnUsage"/>); null: no usage reported.</summary>
    public Func<LlmRequest, int>? PromptTokens { get; init; }

    public Task<int?> ContextTokensAsync(CancellationToken cancellationToken = default) => Task.FromResult(ContextTokens);

    public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(new LlmResponse(Next(request), "stop", null));

    public async IAsyncEnumerable<string> StreamAsync(LlmRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var content = Next(request);
        // Split on spaces (keeping them) to mimic token-by-token streaming.
        int start = 0;
        while (start < content.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int next = content.IndexOf(' ', start + 1);
            int end = next < 0 ? content.Length : next;
            yield return content[start..end];
            start = end;
            await Task.Yield();
        }
    }

    public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<string>>(["scripted"]);

    private string Next(LlmRequest request)
    {
        _requests.Add(request);
        if (PromptTokens is { } count)
            request.OnUsage?.Invoke(new LlmUsage(count(request), 10));
        if (!_responses.TryDequeue(out var response))
            throw new LlmException("ScriptedProvider : plus aucune réponse préenregistrée.", "ScriptedProvider: no more recorded responses.");
        return response;
    }
}
