using System.Text.Json;
using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.Engine;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>
/// Where a great open campaign leads: its goals (<see cref="CampaignGoal"/>), their setbacks and the epilogue, the base that moves
/// (<see cref="WorldEffect.Hub"/>), the first companion it decides (<see cref="FirstCompanion"/>), and what the player sees of it.
/// </summary>
public class CampaignGoalTests
{
    private const string WorldJson = """
        {
          "id": "sea", "title": { "fr": "La Mer", "en": "The Sea" }, "summary": { "fr": "Une mer.", "en": "A sea." }, "description": { "fr": "Des îles.", "en": "Islands." },
          "locations": [
            { "id": "port", "kind": "settlement", "name": { "fr": "Port", "en": "Harbor" }, "description": { "fr": "Un port.", "en": "A harbor." } },
            { "id": "ship", "kind": "settlement", "name": { "fr": "La Mouette", "en": "The Gull" }, "description": { "fr": "Un navire.", "en": "A ship." } } ],
          "npcs": [ { "id": "bo", "name": { "fr": "Bo", "en": "Bo" }, "description": { "fr": "Un marin.", "en": "A sailor." }, "location": "port", "recruit": { "class": { "fr": "Guerrier", "en": "Fighter" } } } ],
          "factions": [ { "id": "navy", "name": { "fr": "la Marine", "en": "the Navy" }, "description": { "fr": "Des soldats.", "en": "Soldiers." },
            "threat": { "name": { "fr": "Fermer la mer", "en": "Close the sea" }, "steps": [ { "fr": "Un blocus.", "en": "A blockade." }, { "fr": "Tout est fermé.", "en": "All is closed." } ],
              "effects": [ { "step": 1, "rumor": { "fr": "la Marine arme des navires.", "en": "the Navy arms ships." } } ] } } ],
          "standings": [ { "id": "fame", "name": { "fr": "Gloire", "en": "Fame" },
            "levels": [ { "at": 0, "name": { "fr": "inconnu", "en": "unknown" } }, { "at": 5, "name": { "fr": "légende", "en": "legend" } } ] } ]
        }
        """;

    private const string CampaignJson = """
        {
          "id": "crew", "world": "sea", "title": { "fr": "L'équipage", "en": "The Crew" }, "summary": { "fr": "Des pirates.", "en": "Pirates." },
          "start": "port", "options": ["threats"],
          "openWorld": { "hub": "port", "board": 3, "quests": ["raid", "crown", "siege"], "otherHubs": [ { "place": "ship", "life": { "fr": "La vie à bord.", "en": "Life aboard." } } ] },
          "goals": [
            { "id": "known", "title": { "fr": "Se faire un nom", "en": "Make a name" }, "summary": { "fr": "Être connu.", "en": "Be known." }, "when": [ { "standing": "fame", "min": 2 } ],
              "onReached": [ { "hub": "ship" } ] },
            { "id": "king", "title": { "fr": "Roi des mers", "en": "King of the Seas" }, "summary": { "fr": "Prendre la couronne.", "en": "Take the crown." }, "final": true,
              "when": [ { "goal": "known" } ], "quest": "crown", "epilogue": { "fr": "La mer est libre.", "en": "The sea is free." },
              "setbacks": [ { "when": [ { "threat": "navy", "min": 2 } ], "text": { "fr": "La mer est fermée.", "en": "The sea is closed." }, "quest": "siege" } ] } ]
        }
        """;

    private static Adventure Quest(string id, string title) => Adventure.Parse($$"""
        {
          "id": "{{id}}", "level": 1, "title": { "fr": "{{title}}", "en": "{{title}}" }, "summary": { "fr": "Résumé.", "en": "Summary." },
          "hook": { "fr": "Accroche.", "en": "Hook." }, "background": { "fr": "Fond.", "en": "Background." },
          "scenes": [ { "id": "s0", "title": { "fr": "Quai", "en": "Dock" }, "goal": { "fr": "But.", "en": "Goal." }, "notes": { "fr": "Notes.", "en": "Notes." } } ]
        }
        """);

    private static readonly FakeRules Fake = new() { Adventures = [Quest("raid", "Raid"), Quest("crown", "Crown"), Quest("siege", "Siege")], WithRecruits = true };

    private static WorldDefinition World => JsonSerializer.Deserialize<WorldDefinition>(WorldJson, Adventure.JsonOptions)!;
    private static CampaignDefinition Campaign => JsonSerializer.Deserialize<CampaignDefinition>(CampaignJson, Adventure.JsonOptions)!;
    private static CampaignDefinition Final(Func<CampaignGoal, CampaignGoal> change) => Campaign with { Goals = [Campaign.Goals[0], change(Campaign.Goals[1])] };

    private static GameEngine NewGame(CampaignDefinition campaign, params string[] answers)
    {
        var session = GameSession.Create("sea", "Sea", Fake, new FakeCharacter(new FakeCharacter.State("Ana", 0)), Language.English, seed: 5,
            setting: new GameSetting { World = World, Campaign = campaign, Adventures = [.. Fake.Adventures] });
        return new GameEngine(session, Fake, new ScriptedProvider(answers), options: new GameEngineOptions { RewriteQuests = false });
    }

    private static string Gm(string scene, string narration) => JsonSerializer.Serialize(new { narration, actions = Array.Empty<object>(), scene });
    private const string Stay = "(stay in town)", Over = "(end of the adventure)", Summary = "Summary.";
    private static string Told(string narration) => JsonSerializer.Serialize(new { narration });

    private static IReadOnlyList<string> Errors(CampaignDefinition campaign) => campaign.Validate(World, id => Fake.Adventures.FirstOrDefault(a => a.Id == id), Fake);
    private static string LastPrompt(GameEngine engine) => string.Concat(((ScriptedProvider)engine.Models.For(ModelRole.GameMaster)).Requests[^1].Messages.Select(m => m.Content));

    [Fact]
    public void TheGoals_AreValidated()
    {
        Assert.Empty(Errors(Campaign));
        Assert.Contains(Errors(Campaign with { OpenWorld = null, Adventures = ["raid", "crown", "siege"] }), e => e.Contains("only an open-world campaign"));
        Assert.Contains(Errors(Campaign with { Goals = [Campaign.Goals[0] with { Final = true }, Campaign.Goals[1]] }), e => e.Contains("only one goal"));
        Assert.Contains(Errors(Final(g => g with { Quest = "lost" })), e => e.Contains("\"lost\" is not one of the open world's"));
        Assert.Contains(Errors(Final(g => g with { When = [new() { Goal = "king" }] })), e => e.Contains("wait for itself"));
        Assert.Contains(Errors(Final(g => g with { When = [new() { Goal = "gone" }] })), e => e.Contains("goal \"gone\""));
        Assert.Contains(Errors(Final(g => g with { Setbacks = [g.Setbacks[0] with { Quest = null }] })), e => e.Contains("either the goal is \"lost\""));
        Assert.Contains(Errors(Final(g => g with { OnReached = [new() { Hub = "moon" }] })), e => e.Contains("neither the hub"));
        Assert.Contains(Errors(Campaign with { FirstCompanion = new() }), e => e.Contains("no event has the purpose"));
        Assert.Contains(Errors(Campaign with { FirstCompanion = new(FirstCompanionFrom.Start) }), e => e.Contains("goes with"));
        Assert.Empty(Errors(Campaign with { FirstCompanion = new(FirstCompanionFrom.Start, Npc: "bo") }));
    }

    [Fact]
    public async Task AMilestone_OpensTheFinale_WhoseEndTellsTheEpilogue()
    {
        var engine = NewGame(Campaign, Gm(Stay, "The harbor."), Gm(Stay, "You drink."), Summary, Summary, Gm("Dock", "The throne."), Gm(Over, "It is done."), Gm("Dock", "You sit."),
            Summary, Summary, Told("They sing of you."), Gm(Stay, "A new morning."));
        await engine.StartAsync();
        // Neither finale is a quest of the board.
        Assert.Equal(["raid"], engine.Session.Board);
        Assert.Contains("King of the Seas (final goal, ahead) : Take the crown.", LastPrompt(engine));

        engine.Forces.Apply([new() { Standing = "fame", Add = 2 }]);
        var outcome = await engine.PlayAsync("I boast.");
        Assert.Contains(outcome.Outputs, o => o.Text.English == "Milestone of the campaign reached: \"Make a name\"");
        Assert.Contains(outcome.Outputs, o => o.Text.English == "New home base: The Gull.");
        Assert.Equal(("ship", "ship"), (engine.Session.Hub, engine.Session.World.CurrentLocationId));
        Assert.Equal("The Gull", engine.Town.TownName);
        Assert.Equal(["raid"], engine.Session.Board);
        Assert.Equal(("crown", true), (engine.TownChoices[0].Adventure.Id, engine.TownChoices[0].Goal));
        Assert.False(engine.OpenWorldDone);

        await engine.ForceProgressAsync("town:crown");
        Assert.Contains("A goal of the campaign will be lost.", engine.ProgressOptions[^1].Hint!.English);
        outcome = await engine.PlayAsync("I take the crown.");
        Assert.Contains(outcome.Outputs, o => o.Text.English == "Goal of the campaign reached: \"King of the Seas\"");
        Assert.Contains(outcome.Outputs, o => o.Text.English == "They sing of you.");
        Assert.Contains("The sea is free.", LastPrompt(engine));
        Assert.True(engine.OpenWorldDone);
        Assert.Equal("ship", engine.Session.World.CurrentLocationId);

        // The game goes on, and the epilogue is not told twice.
        await engine.PlayAsync("I wake up.");
        Assert.True(engine.InTown);
        Assert.Contains("the game goes on freely", LastPrompt(engine));
        var saved = GameRepository.Deserialize(GameRepository.Serialize(engine.Session));
        Assert.Equal(["known", "king"], saved.Goals.Reached);
        Assert.True(saved.Goals.Told);
        Assert.Equal("ship", saved.Hub);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AThreatThatReachesItsEnd_MakesTheGoalHarder_OrImpossible(bool lost)
    {
        var campaign = lost ? Final(g => g with { Setbacks = [g.Setbacks[0] with { Quest = null, Lost = true }] }) : Campaign;
        Assert.Empty(Errors(campaign));
        var engine = NewGame(campaign, Gm(Stay, "The harbor."), Gm(Stay, "Sails."), lost ? Told("The sea is lost.") : Gm(Stay, "You wait."));
        await engine.StartAsync();
        engine.Forces.Apply([new() { Standing = "fame", Add = 2 }, new() { Threat = "navy", Add = 2 }]);
        var outcome = await engine.PlayAsync("I look at the sea.");
        if (lost)
        {
            Assert.Contains(outcome.Outputs, o => o.Text.English == "The sea is closed. Goal now out of reach: \"King of the Seas\"");
            Assert.Contains("The campaign ends in failure", LastPrompt(engine));
            Assert.True(engine.OpenWorldDone);
            Assert.DoesNotContain(engine.TownChoices, c => c.Goal);
            return;
        }
        Assert.Contains(outcome.Outputs, o => o.Text.English.Contains("becomes harder"));
        Assert.Equal("siege", engine.TownChoices[0].Adventure.Id);
        // Told once only.
        Assert.DoesNotContain((await engine.PlayAsync("I wait.")).Outputs, o => o.Text.English.Contains("becomes harder"));
    }

    [Fact]
    public async Task AFinaleFailed_LosesTheGoal()
    {
        var engine = NewGame(Campaign, Gm(Stay, "The harbor."), Gm(Stay, "You drink."), Summary, Summary, Gm("Dock", "The throne."), Summary, Summary, Told("They forget you."));
        await engine.StartAsync();
        engine.Forces.Apply([new() { Standing = "fame", Add = 2 }]);
        await engine.PlayAsync("I boast.");
        await engine.ForceProgressAsync("town:crown");
        await engine.ForceProgressAsync("abandon");
        Assert.Equal(["king"], engine.Session.Goals.Lost);
        Assert.True(engine.OpenWorldDone);
        Assert.Contains("The campaign ends in failure", LastPrompt(engine));
        // The GM knows it was given up, not fought to the end.
        Assert.Contains("Quest given up", LastPrompt(engine)[LastPrompt(engine).IndexOf("The campaign ends in failure", StringComparison.Ordinal)..]);
    }

    [Fact]
    public async Task ThePlayer_SeesWhereTheyStand_AndOnlyTheThreatsHeardOf()
    {
        var hidden = Campaign with { Goals = [Campaign.Goals[0] with { Hidden = true }, Campaign.Goals[1]] };
        var engine = NewGame(hidden, Gm(Stay, "The harbor."));
        await engine.StartAsync();
        var before = PlayerKnowledge.Situation(engine.Session);
        Assert.Equal(["King of the Seas"], before.Goals.Select(g => g.Title));
        Assert.Empty(before.Rumors);
        Assert.Empty(before.Reputations);

        var notes = engine.Forces.Apply([new() { Threat = "navy", Add = 1 }, new() { Faction = "navy", Add = -1 }, new() { Standing = "fame", Add = 5 }]);
        Assert.Contains(notes, n => n.English == "Word goes around: the Navy arms ships.");
        // The GM lowers it by hand in the turn whose price the content then applies: counted once.
        engine.Session.World.Factions.Single(f => f.SourceId == "navy").Reputation = 0;
        engine.Session.Turn++;
        var navy = new { type = "faction_reputation", faction = "the Navy", change = "-1", reason = "A refusal." };
        Assert.IsType<GmActionApplied>(engine.Threats.Apply(new GmAction("faction_reputation", JsonSerializer.SerializeToElement(navy))));
        Assert.Empty(engine.Forces.Apply([new() { Faction = "navy", Add = -1 }]));
        engine.Goals.Check(new TurnOutputs(null));
        var after = PlayerKnowledge.Journal(engine.Session).Situation;
        Assert.Equal(["the Navy arms ships."], after.Rumors);
        Assert.Equal(new SituationReputation("the Navy", -1), Assert.Single(after.Reputations));
        Assert.Equal(new SituationStanding("Fame", "legend", 5, 5), Assert.Single(after.Standings));
        Assert.Equal([("King of the Seas", GoalStatus.Ahead), ("Make a name", GoalStatus.Reached)], after.Goals.Select(g => (g.Title, g.Status)));
        Assert.DoesNotContain("Close the sea", JsonSerializer.Serialize(after));
    }

    [Fact]
    public async Task ACampaign_GivesACompanionFromTheStart()
    {
        var engine = NewGame(Campaign with { FirstCompanion = new(FirstCompanionFrom.Start, Npc: "bo") }, Gm(Stay, "The harbor."));
        var outcome = await engine.StartAsync();
        Assert.Equal("Bo", Assert.Single(engine.Companions).Name);
        Assert.Contains(outcome.Outputs, o => o.Text.English.StartsWith("Bo joins the party"));
        Assert.Contains("From the start of the game, with the character", LastPrompt(engine));
    }

    [Theory]
    [InlineData(FirstCompanionFrom.Events, true)]
    [InlineData(FirstCompanionFrom.Nobody, false)]
    public async Task ACampaign_SaysWhetherAnEventBringsTheFirstCompanion(FirstCompanionFrom from, bool comes)
    {
        var meeting = new SettingEvent
        {
            Id = "meeting", Title = new("La rencontre", "The Meeting"), Purpose = EventPurpose.Companion,
            Steps = [new() { Id = "meets", Moments = [EventMoment.Town], Text = new("Un marin.", "A sailor."), Npcs = ["jo"], Outcomes = [new(new("il vient", "he comes"), Joins: "jo")] }],
        };
        var bo = World.Npcs[0];
        // The last adventure it is promised within: no die decides.
        var campaign = Campaign with { Options = ["threats", "story-events"], Events = [meeting], Npcs = [bo with { Id = "jo", Name = new("Jo", "Jo") }], FirstCompanion = new(from, Within: 1) };
        Assert.Empty(Errors(campaign));
        var engine = NewGame(campaign, Gm(Stay, "The harbor."));
        await engine.StartAsync();
        engine.Events.Reach(EventMoment.Town, new TurnOutputs(null));
        Assert.Equal(comes, engine.Session.Events.Begun.Count == 1);
    }
}
