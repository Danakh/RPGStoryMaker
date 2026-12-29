using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using Rpg.AI;
using Rpg.Contracts;
using Rpg.Game;
using Rpg.Game.Images;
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
        var commission = new StoryCommission(StoryLanguage(request.Language, l), People(request.People),
            request.Frame, request.Scene ?? "", request.Words ?? StoryMaker.DefaultWords, request.Context);
        StoryMaker.Check(commission);
        return commission;
    }

    private static Language StoryLanguage(string? code, Language l) =>
        code is null ? l
        : Languages.TryParse(code, out var parsed) ? parsed
        : throw new LocalizedException($"Langue inconnue : {code}.", $"Unknown language: {code}.");

    private static List<StoryPerson> People(IReadOnlyList<StoryPersonDto>? people) =>
        [.. (people ?? []).Select(p => new StoryPerson(p.Name ?? "", PersonKind(p.Kind), p.Description ?? "", p.Mood))];

    /// <summary>The story to illustrate, checked, an image model being set up: throws <see cref="LocalizedException"/> before any model call.</summary>
    public StoryToIllustrate StoryToIllustrate(StoryIllustrationRequest request, Language l)
    {
        ImageModel();
        var story = new StoryToIllustrate(StoryLanguage(request.Language, l), request.Title, request.Text ?? "", request.Count, People(request.People), request.Context);
        StoryIllustrations.Check(story);
        return request is { SystemId: { } systemId, GameId: { } gameId } ? story with { People = WithPortraits(story.People, systemId, gameId) } : story;
    }

    /// <summary>
    /// The people of a game with the prompts of their portraits as they are now; made-up people, and portraits without a prompt
    /// (shipped with a character), are left as they are. A story outlives its game: one deleted since gives nothing.
    /// </summary>
    private IReadOnlyList<StoryPerson> WithPortraits(IReadOnlyList<StoryPerson> people, string systemId, string gameId)
    {
        GameEngine engine;
        try
        {
            engine = NewEngine(Games(systemId).Find(CheckId(gameId)), Rules(systemId));
        }
        catch (LocalizedException)
        {
            return people;
        }
        var (portraits, npcs) = (PortraitsOf(systemId), NpcPortraitsOf(systemId));
        var id = engine.Session.Id;
        string? Prompt(StoryPerson person) => person.Kind switch
        {
            StoryPersonKind.Other => null,
            StoryPersonKind.Hero => person.Name == engine.Character.Name ? portraits.Read(PortraitStore.GameHero(id))?.Prompt : null,
            _ => engine.Companions.FirstOrDefault(c => c.Character.Name == person.Name)?.NpcId is var member
                && engine.Session.World.Npcs.FirstOrDefault(n => member is null ? n.Name == person.Name : n.Id == member) is { } npc ? npcs.Of(engine.Session, npc)?.Prompt : null,
        };
        return [.. people.Select(p => Prompt(p) is { } prompt ? p with { Portrait = prompt } : p)];
    }

    /// <summary>Has the author model choose the moments of a story to draw (first event), then draws them: an event for each, as it comes.</summary>
    public async IAsyncEnumerable<StoryEventDto> StreamIllustrationsAsync(StoryToIllustrate story, [EnumeratorCancellation] CancellationToken ct)
    {
        var model = ImageModel();
        var plan = await StoryIllustrations.PlanAsync(story, models.For(ModelRole.Author), ct);
        yield return new StoryEventDto(Plan: [.. plan.Select(p => new StoryIllustrationDto(p.After, p.Caption, p.Prompt))]);
        await foreach (var image in StoryIllustrations.DrawAsync(plan, model.Provider, model.Style, model.Width, model.Height, ct))
            yield return new StoryEventDto(Picture: new StoryPictureDto(image.MediaType, Convert.ToBase64String(image.Bytes)));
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
