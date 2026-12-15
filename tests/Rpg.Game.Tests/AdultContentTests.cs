using System.Text.Json;
using Rpg.AI;
using Rpg.Game.GameMaster;
using Rpg.Game.Settings;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>Adult content: the player's attestation, a game master declared fit, the absolute prohibitions checked by the judge.</summary>
public class AdultContentTests
{
    private static readonly FakeRules Rules = new();

    private static GameSession NewSession(GameOptions options, GameSetting? setting = null) =>
        GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.English, seed: 7,
            setting: setting, options: options);

    private static string Gm(string narration) => JsonSerializer.Serialize(new { narration, actions = Array.Empty<object>() });

    private static string Verdict(bool respected, string problem = "") => JsonSerializer.Serialize(new { respected, problem });

    [Fact]
    public async Task AFitModel_IsToldAdultContentIsAllowed_AndTheJudgeChecksTheProhibitions()
    {
        var provider = new ScriptedProvider([Gm("A tavern."), Verdict(true)]) { AllowsAdultContent = true };
        var engine = new GameEngine(NewSession(GameOptions.With([GameOptions.AdultId], attested: true)), Rules, provider);

        var outcome = await engine.StartAsync();

        Assert.True(engine.AdultContentActive);
        Assert.Contains("Adult content: the player is an adult", provider.Requests[0].Messages[0].Content);
        Assert.Contains("Absolute prohibitions", provider.Requests[0].Messages[0].Content);
        Assert.Equal(2, provider.Requests.Count);
        Assert.Contains("no sexual content involving a minor", provider.Requests[1].Messages[^1].Content);
        Assert.DoesNotContain(outcome.Outputs, o => o.Kind == GameOutputKind.Warning);
    }

    [Fact]
    public async Task AModelNotDeclaredFit_KeepsTheGameForAllAudiences_AndSaysSo()
    {
        var provider = new ScriptedProvider([Gm("A tavern.")]);
        var engine = new GameEngine(NewSession(GameOptions.With([GameOptions.AdultId], attested: true)), Rules, provider);

        var outcome = await engine.StartAsync();

        Assert.False(engine.AdultContentActive);
        Assert.Contains("stay suitable for all audiences", provider.Requests[0].Messages[0].Content);
        Assert.DoesNotContain("Adult content: the player is an adult", provider.Requests[0].Messages[0].Content);
        Assert.Contains(outcome.Outputs, o => o.Kind == GameOutputKind.Warning && o.Text == GameEngine.AdultModelMissing);
        Assert.Single(provider.Requests);
    }

    [Fact]
    public void AdultPlayerContent_IsPlayedOnlyWithTheOption()
    {
        var setting = new GameSetting
        {
            World = new WorldDefinition
            {
                Id = "w", Language = Language.English, Adult = true, Title = new("World", "World"), Summary = new("A world.", "A world."), Description = new("A world.", "A world."),
            },
        };

        Assert.Throws<LocalizedException>(() => NewSession(new GameOptions(), setting));
        Assert.True(NewSession(GameOptions.With([GameOptions.AdultId], attested: true), setting).Options.Adult);
        Assert.Contains("no non-consensual sexual content", SessionZero.AbsoluteProhibitions(Language.English));
    }
}
