using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;

namespace Rpg.AI;

/// <summary>One call to a model as it happened: the request, the raw answer text (before any processing) and the failure.</summary>
/// <param name="Source">Who made the call (e.g. "gm", "summarizer").</param>
/// <param name="Response">The answer's text; for an interrupted stream, what had arrived.</param>
/// <param name="Error">The failure (an <see cref="LlmException"/>, a cancellation…), null when the answer came whole.</param>
public sealed record LlmCallRecord(string Source, LlmRequest Request, string Response, Exception? Error, bool Streamed,
    DateTimeOffset Started, TimeSpan Duration);

/// <summary>Passes every call on to another provider and reports it (request, raw answer, failure) once it is over.</summary>
public sealed class RecordingProvider(ILlmProvider inner, string source, Action<LlmCallRecord> record) : ILlmProvider
{
    public bool AllowsAdultContent => inner.AllowsAdultContent;

    public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
    {
        var started = DateTimeOffset.Now;
        var watch = Stopwatch.StartNew();
        try
        {
            var response = await inner.CompleteAsync(request, cancellationToken);
            record(new LlmCallRecord(source, request, response.Content, null, false, started, watch.Elapsed));
            return response;
        }
        catch (Exception ex)
        {
            record(new LlmCallRecord(source, request, "", ex, false, started, watch.Elapsed));
            throw;
        }
    }

    public async IAsyncEnumerable<string> StreamAsync(LlmRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var started = DateTimeOffset.Now;
        var watch = Stopwatch.StartNew();
        var text = new StringBuilder();
        bool recorded = false;
        await using var chunks = inner.StreamAsync(request, cancellationToken).GetAsyncEnumerator(cancellationToken);
        try
        {
            while (true)
            {
                try
                {
                    if (!await chunks.MoveNextAsync())
                        break;
                }
                catch (Exception ex)
                {
                    recorded = true;
                    record(new LlmCallRecord(source, request, text.ToString(), ex, true, started, watch.Elapsed));
                    throw;
                }
                text.Append(chunks.Current);
                yield return chunks.Current;
            }
            recorded = true;
            record(new LlmCallRecord(source, request, text.ToString(), null, true, started, watch.Elapsed));
        }
        finally
        {
            // The caller stopped reading before the end.
            if (!recorded)
                record(new LlmCallRecord(source, request, text.ToString(), new OperationCanceledException("Stream not read to the end."), true, started, watch.Elapsed));
        }
    }

    public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => inner.ListModelsAsync(cancellationToken);

    public Task<int?> ContextTokensAsync(CancellationToken cancellationToken = default) => inner.ContextTokensAsync(cancellationToken);
}
