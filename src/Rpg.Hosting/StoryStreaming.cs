using System.Text.Json;
using Rpg.AI;
using Rpg.Contracts;
using Rpg.Localization;

namespace Rpg.Hosting;

/// <summary>
/// What is written or drawn as it comes (a story, portraits), sent as lines of JSON (<see cref="StoryEventDto"/>, <see cref="ContentPortraitLineDto"/>), by the server and by the API answered in
/// the page alike: once the first line is sent the answer is a success, so an error becomes the last line.
/// </summary>
public static class StoryStreaming
{
    public const string ContentType = "application/x-ndjson";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <param name="failed">The last line of a failure, from the player's text.</param>
    /// <param name="writeLine">Sends one line (without its line break) at once.</param>
    /// <param name="explain">The player's text for a failed model call.</param>
    /// <param name="report">Told of every error.</param>
    public static async Task WriteAsync<T>(IAsyncEnumerable<T> story, Func<string, T> failed, Func<string, Task> writeLine, Language language,
        Func<LlmException, LocalizedText> explain, Action<Exception>? report = null) where T : class
    {
        T? failure = null;
        try
        {
            await foreach (var line in story)
                await writeLine(JsonSerializer.Serialize(line, Json));
        }
        catch (OperationCanceledException)
        {
            // The reader went away (stopped by the player): nobody to tell.
            return;
        }
        catch (Exception ex)
        {
            report?.Invoke(ex);
            failure = failed(ex switch
            {
                LlmException model => explain(model)[language],
                LocalizedException localized => localized.Text[language],
                _ => language.Pick("Erreur inattendue : le travail s’est arrêté là.", "Unexpected error: the work stopped there."),
            });
        }
        if (failure is not null)
            await writeLine(JsonSerializer.Serialize(failure, Json));
    }
}
