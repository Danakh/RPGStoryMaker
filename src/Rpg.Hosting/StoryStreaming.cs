using System.Text.Json;
using Rpg.AI;
using Rpg.Contracts;
using Rpg.Localization;

namespace Rpg.Hosting;

/// <summary>
/// A story written as it comes, sent as lines of JSON (<see cref="StoryEventDto"/>), by the server and by the API answered in
/// the page alike: once the first line is sent the answer is a success, so an error becomes the last line.
/// </summary>
public static class StoryStreaming
{
    public const string ContentType = "application/x-ndjson";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <param name="writeLine">Sends one line (without its line break) at once.</param>
    /// <param name="explain">The player's text for a failed model call.</param>
    /// <param name="report">Told of every error.</param>
    public static async Task WriteAsync(IAsyncEnumerable<StoryEventDto> story, Func<string, Task> writeLine, Language language,
        Func<LlmException, LocalizedText> explain, Action<Exception>? report = null)
    {
        StoryEventDto? failure = null;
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
            failure = new StoryEventDto(Error: ex switch
            {
                LlmException model => explain(model)[language],
                LocalizedException localized => localized.Text[language],
                _ => language.Pick("Erreur pendant l’écriture de l’histoire.", "Error while writing the story."),
            });
        }
        if (failure is not null)
            await writeLine(JsonSerializer.Serialize(failure, Json));
    }
}
