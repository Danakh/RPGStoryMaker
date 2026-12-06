using System.Text.Json;
using Rpg.AI;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>
/// The game counts as started once the opening has been played, whatever it produced: an opening that requests a roll or
/// starts a fight has its narration dropped, and must not be played again when the game is continued.
/// </summary>
public class OpeningTests
{
    private static string Gm(string narration, params object[] actions) =>
        JsonSerializer.Serialize(new { narration, actions, remaining = Array.Empty<string>(), suggestions = Array.Empty<string>() });

    private static GameEngine Engine(IGameRules rules, JsonElement character, params string[] answers) =>
        new(GameSession.Create("test", "Test", rules, rules.LoadCharacter(character), Language.French, seed: 7), rules, new ScriptedProvider(answers));

    /// <summary>What <c>rpg play continue</c> and the web do: reload the save, open it only when not started.</summary>
    private static async Task AssertStartedAfterReloadAsync(GameEngine engine, IGameRules rules)
    {
        Assert.True(engine.Session.IsStarted);
        var reloaded = GameRepository.Deserialize(GameRepository.Serialize(engine.Session));
        Assert.True(reloaded.IsStarted);
        var again = new GameEngine(reloaded, rules, new ScriptedProvider([Gm("Encore l'ouverture.")]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => again.StartAsync());
    }

    [Fact]
    public void NewGame_IsNotStarted()
    {
        var rules = new FakeRules();
        var engine = Engine(rules, JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0)));

        Assert.False(engine.Session.IsStarted);
    }

    [Fact]
    public async Task OpeningThatStartsAFight_StartsTheGame()
    {
        var rules = new AutoRules();
        var engine = Engine(rules, JsonSerializer.SerializeToElement(new AutoCharacter.State("Ana")),
            Gm("Un loup surgit !", new { type = "fight", turns = 2 }), Gm("Le loup vous prend de vitesse."));

        var outcome = await engine.StartAsync();

        Assert.True(outcome.InEncounter);
        // The answer that starts the fight loses its narration; the GM then tells what happens up to the player's first turn.
        Assert.Equal("Le loup vous prend de vitesse.", Assert.Single(engine.Session.Log.OfType<GmNarrated>()).Narration);
        await AssertStartedAfterReloadAsync(engine, rules);
    }

    [Fact]
    public async Task OpeningThatRequestsARoll_StartsTheGame()
    {
        var rules = new FakeRules();
        var engine = Engine(rules, JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0)),
            Gm("Le pont craque sous vos pieds…", new { type = "roll", dc = 12 }));

        var outcome = await engine.StartAsync();

        Assert.Single(outcome.PendingRolls);
        await AssertStartedAfterReloadAsync(engine, rules);
    }

    [Fact]
    public void OldSave_WithEventsButNoNarration_IsStarted()
    {
        var rules = new FakeRules();
        var session = Engine(rules, JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))).Session;
        session.Log.Add(new EncounterStarted([LocalizedText.Invariant("Un loup")], []));

        Assert.True(GameRepository.Deserialize(GameRepository.Serialize(session)).IsStarted);
    }

    [Fact]
    public void RejectedAnswersAndPlayerCommands_DoNotStartTheGame()
    {
        var rules = new FakeRules();
        var session = Engine(rules, JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))).Session;
        session.Log.Add(new GmAnswerRejected(1, ["invalid JSON"], "pas du JSON"));
        session.Log.Add(new CharacterCommanded("equip torch", LocalizedText.Invariant("Torche en main.")));

        Assert.False(session.IsStarted);
    }
}
