using System.Diagnostics;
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

    /// <summary>Has the author model write a story.</summary>
    public async Task<StoryDto> WriteStoryAsync(StoryRequest request, Language l, CancellationToken ct)
    {
        var language = request.Language is null ? l
            : Languages.TryParse(request.Language, out var parsed) ? parsed
            : throw new LocalizedException($"Langue inconnue : {request.Language}.", $"Unknown language: {request.Language}.");
        var commission = new StoryCommission(language,
            [.. (request.People ?? []).Select(p => new StoryPerson(p.Name ?? "", PersonKind(p.Kind), p.Description ?? "", p.Mood))],
            request.Frame, request.Scene ?? "", request.Words ?? StoryMaker.DefaultWords, request.Context);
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
