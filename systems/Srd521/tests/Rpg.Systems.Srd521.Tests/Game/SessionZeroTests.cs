using Rpg.Game.Rules;
using Rpg.AI;
using Rpg.Game;
using Rpg.Localization;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>The session zero options the SRD plays: lethality (the hero spared) and the difficulty of fights (how many foes).</summary>
public class SessionZeroTests
{
    private static (GameEngine Engine, ScriptedProvider Provider) TrappedCrypt(GameOptions options)
    {
        var rules = Srd521GameRules.Instance;
        var session = GameSession.Create("piege", "Le piège", rules, rules.CreateCharacter(SpellActionTests.Mira() with { CurrentHitPoints = 1 }),
            Language.French, 1, "Une crypte piégée.", options: options);
        var provider = new ScriptedProvider([
            """{ "narration": "La crypte s'ouvre devant vous.", "actions": [] }""",
            """{ "narration": "Le plafond s'effondre !", "actions": [{ "type": "hazard", "damage": "20d6", "damage_type": "contondants", "save": "aucun", "dc": 10, "on_success": "moitié des dégâts", "condition": "aucun", "until": "repos long", "targets": "un personnage", "reason": "éboulement" }] }""",
            """{ "narration": "Vous vous réveillez enchaînée dans une cellule.", "actions": [] }""",
        ]);
        return (new GameEngine(session, rules, provider), provider);
    }

    [Theory]
    [InlineData("lethality=captured", "capturent")]
    [InlineData("lethality=left-for-dead", "laissent pour mort")]
    [InlineData("lethality=story", "mode histoire")]
    public async Task ALethalityOtherThanTheSystems_SparesTheHero_AndTellsTheGm(string option, string told)
    {
        var (engine, provider) = TrappedCrypt(GameOptions.With([option]));
        await engine.StartAsync();
        await engine.PlayAsync("J'avance dans la crypte.");

        var outcome = await engine.RollAsync();

        Assert.False(engine.IsOver);
        Assert.False(engine.Character.IsDead);
        Assert.DoesNotContain(engine.Session.Log, e => e is CharacterDied);
        Assert.Single(engine.Session.Log.OfType<HeroSpared>());
        Assert.Contains(outcome.Outputs, o => o.Text.French.Contains("survit avec 1 PV"));
        Assert.Contains(told, provider.Requests[^1].Messages[^1].Content);
        Assert.Contains("ne meurt pas", provider.Requests[^1].Messages[0].Content);
        Assert.Contains(GameHistory.Replay(engine.Session), o => o.Text.French.Contains("survit avec 1 PV"));
    }

    [Fact]
    public async Task TheSystemsLethality_StillEndsTheGame()
    {
        var (engine, _) = TrappedCrypt(new GameOptions());
        await engine.StartAsync();
        await engine.PlayAsync("J'avance dans la crypte.");
        await engine.RollAsync();

        Assert.True(engine.IsOver);
        Assert.Empty(engine.Session.Log.OfType<HeroSpared>());
    }

    [Theory]
    [InlineData(GameDifficulty.Standard, 1, 1)]
    [InlineData(GameDifficulty.Standard, 4, 4)]
    [InlineData(GameDifficulty.Easier, 1, 1)]
    [InlineData(GameDifficulty.Easier, 2, 2)]
    [InlineData(GameDifficulty.Easier, 3, 2)]
    [InlineData(GameDifficulty.Easier, 6, 4)]
    [InlineData(GameDifficulty.Harder, 1, 2)]
    [InlineData(GameDifficulty.Harder, 3, 4)]
    [InlineData(GameDifficulty.Harder, 4, 6)]
    public void TheDifficulty_AdjustsTheNumberOfFoes(GameDifficulty difficulty, int written, int fought) =>
        Assert.Equal(fought, FoeGroups.Adjusted(written, difficulty));

    [Fact]
    public void TheDifficulty_ReachesTheHerosEncounters_AndFollowsTheOption()
    {
        var rules = Srd521GameRules.Instance;
        var session = GameSession.Create("dur", "Dur", rules, rules.CreateCharacter(SpellActionTests.Mira()), Language.French, 1,
            options: GameOptions.With(["difficulty=harder"]));
        var engine = new GameEngine(session, rules, new ScriptedProvider([]));
        var hero = (Srd521PlayerCharacter)engine.Character;
        Assert.Equal(GameDifficulty.Harder, hero.Difficulty);

        var encounter = engine.PartyRules.StartEncounter([Rpg.Game.Rules.GmAction.Create(Srd521GameRules.StartCombat,
            new { monster = "Combattant gobelin", count = 2, distance = "proche" })], new Rpg.Core.Dice.SeededRandomSource(1));
        Assert.Equal(3, encounter.View.Participants.Count(p => !p.IsPlayer));

        engine.SetOption("difficulty", "plus faciles");
        Assert.Equal(GameDifficulty.Easier, ((Srd521PlayerCharacter)engine.Character).Difficulty);
    }
}
