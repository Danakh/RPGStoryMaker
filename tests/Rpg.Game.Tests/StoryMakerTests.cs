using System.Text.Json;
using Rpg.AI;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>The story maker: a story told without the player about the people of a game.</summary>
public class StoryMakerTests
{
    private static readonly FakeRules Rules = new();

    private static GameEngine NewEngine(ILlmProvider provider)
    {
        var hero = Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0)));
        var session = GameSession.Create("g", "G", Rules, hero, Language.French, seed: 1, premise: "Une fête au village.");
        session.World.Npcs.Add(new Npc { Id = "lea", Name = "Léa", Description = "La serveuse." });
        session.World.Npcs.Add(new Npc { Id = "pell", Name = "Pell", Description = "Un ménestrel.", Following = true });
        session.World.Npcs.Add(new Npc { Id = "grisk", Name = "Grisk", Description = "Un gobelin.", Status = NpcStatus.Dead });
        session.World.Npcs.Add(new Npc { Id = "ghost", Name = "Inconnu", Description = "Jamais vu.", Met = false });
        return new GameEngine(session, Rules, provider);
    }

    [Fact]
    public void TheCast_IsTheHeroAndFollowers_ThenTheLivingNpcsTheCharacterKnows()
    {
        var cast = StoryMaker.Cast(NewEngine(new ScriptedProvider([])));

        Assert.Equal(Language.French, cast.Language);
        Assert.Equal([("Ana", StoryPersonKind.Hero), ("Pell", StoryPersonKind.Follower)],
            cast.Party.Select(p => (p.Name, p.Kind)));
        // The dead and the never heard of stay out.
        Assert.Equal(["Léa"], cast.Npcs.Select(n => n.Name));
        Assert.Equal("La serveuse.", cast.Npcs[0].Description);
        Assert.Contains("Une fête au village.", cast.Context);
    }

    [Fact]
    public async Task TheStory_IsWrittenFromThePeopleTheFrameAndTheScene()
    {
        var writer = new ScriptedProvider(["```markdown\n# Le pari de Thorin\n\nThorin leva sa chope.\n\nLéa rit aux éclats.\n```"]);
        var commission = new StoryCommission(Language.French,
            [new("Ana", StoryPersonKind.Hero, "Humaine", "un peu soucieuse à cause des attaques orques"),
             new("Thorin", StoryPersonKind.Companion, "Nain", "veut égayer l’ambiance"),
             new("Léa", StoryPersonKind.Other, "serveuse de la taverne")],
            "Scène légère avec pas mal d’éclats de rire", "Thorin essaie de convaincre Léa de sortir avec le héros", 1500, "Lieu : la taverne.");

        var story = await StoryMaker.WriteAsync(writer, commission);

        Assert.Equal("Le pari de Thorin", story.Title);
        Assert.Equal("Thorin leva sa chope.\n\nLéa rit aux éclats.", story.Text);
        Assert.Equal(8, story.Words);
        var request = Assert.Single(writer.Requests);
        Assert.Contains("Environ 1500 mots", request.Messages[0].Content);
        var user = request.Messages[1].Content;
        Assert.Contains("- Ana (le héros) : Humaine — état d’esprit : un peu soucieuse à cause des attaques orques", user);
        Assert.Contains("- Léa (personnage de la scène) : serveuse de la taverne", user);
        Assert.Contains("Lieu : la taverne.", user);
        Assert.Contains("Scène légère", user);
        Assert.Contains("Thorin essaie de convaincre Léa", user);
    }

    [Fact]
    public async Task AStoryWithoutSceneOrPeople_IsRefusedBeforeAnyCall()
    {
        var writer = new ScriptedProvider([]);

        await Assert.ThrowsAsync<LocalizedException>(() => StoryMaker.WriteAsync(writer,
            new StoryCommission(Language.English, [new("Ana", StoryPersonKind.Hero, "")], null, " ", 2000)));
        await Assert.ThrowsAsync<LocalizedException>(() => StoryMaker.WriteAsync(writer,
            new StoryCommission(Language.English, [], null, "A night at the inn", 2000)));
        await Assert.ThrowsAsync<LocalizedException>(() => StoryMaker.WriteAsync(writer,
            new StoryCommission(Language.English, [new("Ana", StoryPersonKind.Hero, "")], null, "A night at the inn", 50)));
        Assert.Empty(writer.Requests);
    }

    [Fact]
    public void AnAnswerWithoutTitle_IsAllText_AndAReasoningBlockIsDropped()
    {
        var story = StoryMaker.Read("<think>plan</think>\nIt was a quiet night.");

        Assert.Null(story.Title);
        Assert.Equal("It was a quiet night.", story.Text);
        Assert.Throws<LlmException>(() => StoryMaker.Read("<think>…</think>"));
    }

    [Fact]
    public void WhileTheStoryIsWritten_ReasoningAndFenceAreNotShown()
    {
        Assert.Equal("", StoryMaker.Visible("<think>Let me pl"));
        Assert.Equal("# Title\n\nOnce", StoryMaker.Visible("<think>plan</think>\n```markdown\n# Title\n\nOnce"));
        Assert.Equal("# Title\n\nOnce upon a time.", StoryMaker.Visible("```\n# Title\n\nOnce upon a time.\n```"));
        Assert.Equal("", StoryMaker.Visible("```mark"));
    }
}
