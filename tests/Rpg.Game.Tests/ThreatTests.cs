using System.Text.Json;
using Rpg.AI;
using Rpg.Game.GameMaster;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>Threats with clocks and reputation with factions (option threats).</summary>
public class ThreatTests
{
    private static readonly FakeRules Rules = new();

    private static GameSession NewSession(GameOptions options, Threat? threat = null)
    {
        var session = GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.French, seed: 7,
            options: options);
        session.World.Factions.Add(new Faction { Id = "cendre", Name = "La Cour de Cendre", Description = "Une société secrète.", Threat = threat });
        session.World.Npcs.Add(new Npc { Id = "veyra", Name = "Veyra", Description = "Une marchande.", Factions = ["cendre"], Met = true });
        return session;
    }

    private static Threat Wreckers(long progress = 0) => new()
    {
        Name = "Payer l'éveil",
        Steps = ["Un navire s'échoue.", "Le mont gronde.", "Le rite est accompli."],
        MinutesPerStep = 60,
        Progress = progress,
    };

    private static string Gm(string narration, params object[] actions) => JsonSerializer.Serialize(new { narration, actions });

    [Fact]
    public async Task WithoutTheOption_NothingMoves_AndTheGmHasNoThreatAction()
    {
        var provider = new ScriptedProvider([Gm("Un quai."), Gm("Vous tentez.", new { type = "roll", dc = 30 }), Gm("Raté.")]);
        var engine = new GameEngine(NewSession(new GameOptions(), Wreckers(progress: 59)), Rules, provider);
        await engine.StartAsync();
        await engine.PlayAsync("J'escalade le mât.");
        await engine.RollAsync();

        Assert.Equal(59, engine.Session.World.Factions[0].Threat!.Progress);
        Assert.DoesNotContain(EngineActions.CreateThreat, provider.Requests[0].JsonSchema!.Schema.GetRawText());
        Assert.DoesNotContain("Menace (MJ)", provider.Requests[0].Messages[0].Content);
    }

    [Fact]
    public async Task AFailedRoll_AdvancesTheClock_AndAStepReachedIsToldToTheGmOnly()
    {
        var provider = new ScriptedProvider([Gm("Un quai."), Gm("Vous tentez.", new { type = "roll", dc = 30 }), Gm("Raté."), Gm("La nuit tombe.")]);
        var engine = new GameEngine(NewSession(GameOptions.With([GameOptions.ThreatsId]), Wreckers(progress: 50)), Rules, provider);
        await engine.StartAsync();
        Assert.Contains("Menace (MJ) : Payer l'éveil, étape 0/3 atteinte, prochaine : Un navire s'échoue.", provider.Requests[0].Messages[0].Content);

        await engine.PlayAsync("J'escalade le mât.");
        var outcome = await engine.RollAsync();
        await engine.PlayAsync("J'attends.");

        var threat = engine.Session.World.Factions[0].Threat!;
        Assert.Equal(1, threat.Reached);
        Assert.Equal(50 + 60 / Threat.DefaultFailures - 60, threat.Progress);
        var advanced = Assert.Single(engine.Session.Log.OfType<ThreatAdvanced>());
        Assert.Equal("Un navire s'échoue.", advanced.Step);
        Assert.Contains(provider.Requests[2].Messages, m => m.Content.Contains("Menace (MJ seulement) : La Cour de Cendre — Payer l'éveil, étape 1/3 atteinte : Un navire s'échoue."));
        Assert.DoesNotContain(outcome.Outputs, o => o.Text.French.Contains("navire"));
        Assert.DoesNotContain(GameHistory.Replay(engine.Session), o => o.Text.French.Contains("navire"));
        Assert.Contains("étape 1/3 atteinte (Un navire s'échoue.), prochaine : Le mont gronde.", provider.Requests[3].Messages[0].Content);
    }

    [Fact]
    public async Task TheGm_CreatesAThreat_AndMovesTheReputation_OncePerScene()
    {
        var provider = new ScriptedProvider([
            Gm("Un quai."),
            Gm("Veyra vous remercie.",
                new { type = EngineActions.FactionReputation, faction = "La Cour de Cendre", change = "+1", reason = "le personnage a sauvé un de leurs messagers" },
                new { type = EngineActions.CreateThreat, faction = "La Cour de Cendre", name = "Noyer le port", steps = "Des feux trompeurs | Un naufrage | Le port est à eux", days = 3 }),
            Gm("Elle sourit encore.", new { type = EngineActions.FactionReputation, faction = "La Cour de Cendre", change = "+1", reason = "encore" }),
            Gm("Elle sourit encore."),
            Gm("Rien.")]);
        var engine = new GameEngine(NewSession(GameOptions.With([GameOptions.ThreatsId])), Rules, provider);
        await engine.StartAsync();

        var outcome = await engine.PlayAsync("J'aide le messager.");
        await engine.PlayAsync("Je salue Veyra.");
        await engine.PlayAsync("Je repars.");

        var faction = engine.Session.World.Factions[0];
        Assert.Equal(1, faction.Reputation);
        Assert.Equal(["Des feux trompeurs", "Un naufrage", "Le port est à eux"], faction.Threat!.Steps);
        Assert.Equal(3 * GameTime.MinutesPerDay, faction.Threat.MinutesPerStep);
        Assert.Contains(outcome.Outputs, o => o.Text.French == "Réputation auprès de La Cour de Cendre : bien vu (le personnage a sauvé un de leurs messagers).");
        Assert.DoesNotContain(outcome.Outputs, o => o.Text.French.Contains("Noyer"));
        // The second change in the same scene is sent back.
        Assert.Contains("déjà changé dans cette scène", Assert.Single(engine.Session.Log.OfType<GmAnswerRejected>()).Errors[0]);
        Assert.Contains("La Cour de Cendre (réputation : bien vu)", provider.Requests[^1].Messages[0].Content);
        Assert.Contains(GameHistory.Replay(engine.Session), o => o.Text.French.StartsWith("Réputation auprès de La Cour de Cendre"));
    }

    [Fact]
    public void TheReputation_IsBounded_AndNamed()
    {
        Assert.Equal("ennemi juré", Threat.ReputationLabel(Threat.MinReputation).French);
        Assert.Equal("devoted", Threat.ReputationLabel(Threat.MaxReputation).English);
        Assert.Equal("neutre", Threat.ReputationLabel(0).French);
    }

    [Fact]
    public void AContentThreat_NeedsSteps()
    {
        var world = new Settings.WorldDefinition
        {
            Id = "w",
            Title = new("Monde", "World"),
            Summary = new("Un monde.", "A world."),
            Description = new("Un monde.", "A world."),
            Factions = [new Settings.SettingFaction
            {
                Id = "f", Name = new("F", "F"), Description = new("Une faction.", "A faction."),
                Threat = new Settings.SettingThreat { Name = new("But", "Goal"), Steps = [], Days = 3 },
            }],
        };

        Assert.Contains(world.Validate(Rules), e => e.Contains("a threat needs steps"));
    }
}
