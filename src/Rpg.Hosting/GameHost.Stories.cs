using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using Rpg.AI;
using Rpg.Contracts;
using Rpg.Game.Story;
using Rpg.Localization;

namespace Rpg.Hosting;

/// <summary>The story maker (<see cref="StoryMaker"/>): stories told without the player, nothing of the game changed.</summary>
public sealed partial class GameHost
{
    /// <summary>The people and context a game offers to a story.</summary>
    public Task<StoryCastDto> StoryCastAsync(string systemId, string id) =>
        WithGameAsync(systemId, id, (engine, _) =>
        {
            var cast = StoryMaker.Cast(engine);
            return Task.FromResult(new StoryCastDto(cast.Language.Code(), [.. cast.Party.Select(Person)], [.. cast.Npcs.Select(Person)], cast.Context));
        });

    /// <summary>The story a request asks for, checked: throws <see cref="LocalizedException"/> before any model call.</summary>
    public static StoryCommission StoryCommission(StoryRequest request, Language l)
    {
        var language = request.Language is null ? l
            : Languages.TryParse(request.Language, out var parsed) ? parsed
            : throw new LocalizedException($"Langue inconnue : {request.Language}.", $"Unknown language: {request.Language}.");
        var commission = new StoryCommission(language,
            [.. (request.People ?? []).Select(p => new StoryPerson(p.Name ?? "", PersonKind(p.Kind), p.Description ?? "", p.Mood))],
            request.Frame, request.Scene ?? "", request.Words ?? StoryMaker.DefaultWords, request.Context);
        StoryMaker.Check(commission);
        return commission;
    }

    /// <summary>
    /// Has the author model write a story, told as it comes: the text to add after each piece of the answer (or the whole text
    /// so far when what is shown changed otherwise: a reasoning block closed), then the finished story.
    /// </summary>
    public async IAsyncEnumerable<StoryEventDto> StreamStoryAsync(StoryCommission commission, [EnumeratorCancellation] CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        var answer = new StringBuilder();
        var shown = "";
        await foreach (var piece in models.For(ModelRole.Author).StreamAsync(StoryMaker.Prompt(commission), ct))
        {
            answer.Append(piece);
            var visible = StoryMaker.Visible(answer.ToString());
            if (visible == shown)
                continue;
            yield return visible.StartsWith(shown, StringComparison.Ordinal)
                ? new StoryEventDto(visible[shown.Length..])
                : new StoryEventDto(visible, Replace: true);
            shown = visible;
        }
        var story = StoryMaker.Read(answer.ToString());
        yield return new StoryEventDto(Story: new StoryDto(story.Title, story.Text, story.Words, Math.Round(watch.Elapsed.TotalSeconds, 1)));
    }

    /// <summary>Has the author model write a story, given whole once written.</summary>
    public async Task<StoryDto> WriteStoryAsync(StoryRequest request, Language l, CancellationToken ct)
    {
        var commission = StoryCommission(request, l);
        var watch = Stopwatch.StartNew();
        try
        {
            var story = await StoryMaker.WriteAsync(models.For(ModelRole.Author), commission, ct);
            return new StoryDto(story.Title, story.Text, story.Words, Math.Round(watch.Elapsed.TotalSeconds, 1));
        }
        catch (Exception ex) when (ex is not LocalizedException || ex is LlmException)
        {
            space.ReportError(ex);
            throw;
        }
    }

    private static StoryPersonDto Person(StoryPerson person) =>
        new(person.Name, person.Kind.ToString().ToLowerInvariant(), person.Description, person.Mood);

    private static StoryPersonKind PersonKind(string? kind) =>
        Enum.TryParse<StoryPersonKind>(kind, ignoreCase: true, out var parsed) ? parsed : StoryPersonKind.Other;
}
