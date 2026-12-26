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
/// The state of the world (option threats) that the content's conditions read and its effects change: standings, reputations, threats
/// (<see cref="WorldCondition"/>, <see cref="WorldEffect"/>).
/// </summary>
public class WorldForcesTests
{
    private const string WorldJson = """
        {
          "id": "sea", "title": { "fr": "La Mer", "en": "The Sea" }, "summary": { "fr": "Une mer.", "en": "A sea." }, "description": { "fr": "Des îles.", "en": "Islands." },
          "locations": [ { "id": "port", "kind": "settlement", "name": { "fr": "Port", "en": "Harbor" }, "description": { "fr": "Un port.", "en": "A harbor." } } ],
          "standings": [ { "id": "infamy", "name": { "fr": "Infamie", "en": "Infamy" }, "description": { "fr": "Les affiches.", "en": "The posters." },
            "levels": [ { "at": 0, "name": { "fr": "inconnu", "en": "unknown" } }, { "at": 2, "name": { "fr": "recherché", "en": "wanted" } }, { "at": 5, "name": { "fr": "légende", "en": "legend" } } ] } ],
          "factions": [
            { "id": "navy", "name": { "fr": "La Marine", "en": "The Navy" }, "description": { "fr": "Elle traque.", "en": "It hunts." },
              "threat": { "name": { "fr": "Prendre le héros", "en": "Take the hero" }, "days": 2, "repeats": true, "drivenBy": "infamy",
                "steps": [ { "fr": "Une affiche.", "en": "A poster." }, { "fr": "Un chasseur.", "en": "A hunter." } ],
                "effects": [ { "step": 2, "effects": [ { "faction": "smugglers", "add": -1 } ] } ] } },
            { "id": "smugglers", "name": { "fr": "Les Passeurs", "en": "The Smugglers" }, "description": { "fr": "Ils passent.", "en": "They smuggle." } } ]
        }
        """;

    private const string CampaignJson = """
        {
          "id": "crew", "world": "sea", "title": { "fr": "L'équipage", "en": "The Crew" }, "summary": { "fr": "Des pirates.", "en": "Pirates." },
          "start": "port", "options": ["story-events", "threats"], "adventures": ["raid"], "openWorld": { "hub": "port", "board": 1 },
          "questRules": [ { "quest": "raid", "onSuccess": [ { "standing": "infamy", "add": 2 }, { "faction": "smugglers", "add": 1 } ] } ],
          "events": [ { "id": "hunter", "title": { "fr": "Le chasseur", "en": "The Hunter" }, "due": true, "repeatDays": 10, "when": [ { "standing": "infamy", "min": 2 } ],
            "steps": [ { "id": "comes", "moments": ["town", "free"], "text": { "fr": "Un chasseur entre.", "en": "A hunter walks in." }, "outcomes": [
              { "label": { "fr": "battu", "en": "beaten" }, "effects": [ { "standing": "infamy", "add": 1 }, { "threat": "navy", "add": -1 } ] },
              { "label": { "fr": "évité", "en": "avoided" } } ] } ] } ]
        }
        """;

    private static readonly Adventure Raid = Adventure.Parse("""
        {
          "id": "raid", "level": 1, "title": { "fr": "Le raid", "en": "The Raid" }, "summary": { "fr": "Résumé.", "en": "Summary." },
          "hook": { "fr": "Accroche.", "en": "Hook." }, "background": { "fr": "Fond.", "en": "Background." },
          "quest": { "title": { "fr": "Quête", "en": "Quest" }, "goal": { "fr": "Réussir.", "en": "Succeed." } },
          "scenes": [ { "id": "s0", "title": { "fr": "Quai", "en": "Dock" }, "goal": { "fr": "But.", "en": "Goal." }, "notes": { "fr": "Notes.", "en": "Notes." } } ]
        }
        """);

    private static readonly FakeRules Fake = new() { Adventures = [Raid] };

    private static WorldDefinition World => JsonSerializer.Deserialize<WorldDefinition>(WorldJson, Adventure.JsonOptions)!;
    private static CampaignDefinition Campaign => JsonSerializer.Deserialize<CampaignDefinition>(CampaignJson, Adventure.JsonOptions)!;

    private static GameEngine NewGame(bool threats = true, params string[] answers)
    {
        var session = GameSession.Create("sea", "Sea", Fake, new FakeCharacter(new FakeCharacter.State("Ana", 0)), Language.English, seed: 5,
            setting: new GameSetting { World = World, Campaign = Campaign, Adventures = [Raid] });
        session.Options.Threats = threats;
        return new GameEngine(session, Fake, new ScriptedProvider(answers));
    }

    private static string Gm(string scene, string narration, params object[] actions) => JsonSerializer.Serialize(new { narration, actions, scene });

    private static Standing Infamy(GameEngine engine) => engine.Session.World.Standings.Single();
    private static Faction Navy(GameEngine engine) => engine.Session.World.Factions[0];

    private static IReadOnlyList<string> Errors(CampaignDefinition campaign, WorldDefinition? world = null) => campaign.Validate(world ?? World, id => id == "raid" ? Raid : null, Fake);

    [Fact]
    public void TheContent_IsValidated()
    {
        Assert.Empty(Errors(Campaign));

        var hunter = Campaign.Events[0];
        IReadOnlyList<string> When(WorldCondition condition) => Errors(Campaign with { Events = [hunter with { When = [condition] }] });
        Assert.Contains(When(new() { Standing = "glory", Min = 1 }), e => e.Contains("unknown standing \"glory\""));
        Assert.Contains(When(new() { Standing = "infamy", Min = 6 }), e => e.Contains("can never hold"));
        Assert.Contains(When(new() { Standing = "infamy" }), e => e.Contains("needs \"min\" or \"max\""));
        Assert.Contains(When(new() { Threat = "smugglers", Min = 1 }), e => e.Contains("has no threat"));
        // It starts over at its last step: never seen there.
        Assert.Contains(When(new() { Threat = "navy", Min = 2 }), e => e.Contains("can never hold"));
        Assert.Contains(When(new() { Quest = "lost" }), e => e.Contains("not one of the campaign's adventures"));
        Assert.Contains(When(new() { Standing = "infamy", Faction = "navy", Min = 1 }), e => e.Contains("a condition is about one of"));
        Assert.Contains(Errors(Campaign with { Events = [hunter with { When = [] }] }), e => e.Contains("needs \"when\""));
        Assert.Contains(Errors(Campaign with { QuestRules = [new() { Quest = "lost" }] }), e => e.Contains("rule of the quest \"lost\""));

        var navy = World.Factions[0];
        var driving = World with { Factions = [navy with { Threat = navy.Threat! with { Effects = [new(1, [new() { Threat = "navy", Add = 1 }])], DrivenBy = "glory" } }, World.Factions[1]] };
        Assert.Contains(Errors(Campaign, driving), e => e.Contains("a threat's step cannot move a threat"));
        Assert.Contains(Errors(Campaign, driving), e => e.Contains("driven by the unknown standing"));
        var flat = World with { Standings = [World.Standings[0] with { Levels = [new(1, new("a", "a")), new(1, new("b", "b"))] }] };
        Assert.Contains(Errors(Campaign, flat), e => e.Contains("needs at least 2 levels"));
    }

    [Fact]
    public void AStanding_DrivesThePursuit_WhichStartsOver()
    {
        var engine = NewGame();
        var threat = Navy(engine).Threat!;
        engine.Threats.AdvanceThreats(20 * GameTime.MinutesPerDay);
        Assert.Equal((0, 0L), (threat.Reached, threat.Progress));

        engine.Forces.Apply([new() { Standing = "infamy", Add = 2 }]);
        Assert.Equal("wanted", Infamy(engine).Level);
        Assert.Empty(engine.Threats.AdvanceThreats(2 * GameTime.MinutesPerDay));
        Assert.Equal(1, threat.Reached);

        // A legend is hunted twice as fast; the last step has its effect, then the pursuit begins again.
        engine.Forces.Apply([new() { Standing = "infamy", Add = 9 }]);
        Assert.Equal(5, Infamy(engine).Value);
        var note = Assert.Single(engine.Threats.AdvanceThreats(GameTime.MinutesPerDay));
        Assert.Equal("Reputation with The Smugglers: wary.", note.English);
        Assert.Equal(0, threat.Reached);
        Assert.False(threat.Done);
    }

    [Fact]
    public void AThreat_CountsTheFailuresItsContentSays_AndStopsForGood()
    {
        WorldDefinition With(SettingThreat threat) => World with { Factions = [World.Factions[0] with { Threat = threat }, World.Factions[1]] };
        var written = World.Factions[0].Threat! with { DrivenBy = null, Repeats = false, Failures = 10, Until = [new() { Standing = "infamy", Min = 5 }] };
        Assert.Empty(Errors(Campaign, With(written)));
        Assert.Contains(Errors(Campaign, With(written with { Failures = -1 })), e => e.Contains("cannot be negative"));
        Assert.Contains(Errors(Campaign, With(written with { Until = [new() { Standing = "glory", Min = 1 }] })), e => e.Contains("unknown standing \"glory\""));

        var engine = NewGame();
        var threat = Navy(engine).Threat = Threat.Of(written, Language.English);
        for (int i = 0; i < 9; i++)
            engine.Threats.AdvanceThreats(0, failure: true);
        Assert.Equal(0, threat.Reached);
        engine.Threats.AdvanceThreats(0, failure: true);
        Assert.Equal(1, threat.Reached);

        engine.Forces.Apply([new() { Standing = "infamy", Add = 5 }]);
        engine.Threats.AdvanceThreats(20 * GameTime.MinutesPerDay);
        Assert.Equal((1, true, false), (threat.Reached, threat.Ended, threat.Running));

        // Its goal reached, it ends all the same: the world no longer tells the GM of it.
        var reached = Navy(engine).Threat = Threat.Of(written, Language.English);
        reached.Reached = reached.Steps.Count;
        engine.Threats.AdvanceThreats(1);
        Assert.True(reached.Ended);
    }

    [Fact]
    public void AnEventTheWorldCallsFor_ComesWithoutADraw_AndAgainLater()
    {
        var engine = NewGame();
        var begun = engine.Session.Events.Begun;
        void Reach() => engine.Events.Reach(EventMoment.Town, new TurnOutputs(null));
        Reach();
        Assert.Empty(begun);

        engine.Forces.Apply([new() { Standing = "infamy", Add = 2 }]);
        engine.Forces.Apply([new() { Threat = "navy", Add = 1 }]);
        int draws = engine.Session.Events.Draws;
        Reach();
        Assert.Equal("hunter", Assert.Single(begun).Event);
        Assert.Equal(draws, engine.Session.Events.Draws);

        var beaten = new GmAction(EngineActions.EventOutcome, JsonSerializer.SerializeToElement(new { type = EngineActions.EventOutcome, outcome = "beaten" }));
        Assert.Equal("Infamy: wanted (3).", Assert.IsType<GmActionApplied>(engine.Events.Apply(beaten)).Note.English);
        Assert.Equal(0, Navy(engine).Threat!.Reached);

        Reach();
        Assert.Single(begun);
        engine.Session.Story.Time += 10 * GameTime.MinutesPerDay;
        Reach();
        Assert.Equal(2, begun.Count);
    }

    [Fact]
    public async Task AQuestCompleted_ChangesTheWorld_AndTheGmKnowsIt()
    {
        var engine = NewGame(true, Gm("(stay in town)", "The harbor."), "Summary.", "Summary.", Gm("Dock", "The dock."), Gm("(end of the adventure)", "Done."), Gm("Dock", "You sail home."),
            "Summary.", "Summary.", Gm("(stay in town)", "A hunter walks in."));
        var provider = (ScriptedProvider)engine.Models.For(ModelRole.GameMaster);
        await engine.StartAsync();
        Assert.Contains("- Infamy : unknown (0/5). The posters.", provider.Requests[0].Messages[0].Content);
        await engine.ForceProgressAsync("town:raid");
        var outcome = await engine.PlayAsync("I take the chest.");

        Assert.Equal(["raid"], engine.Session.CompletedAdventures);
        Assert.Equal(2, Infamy(engine).Value);
        Assert.Equal(1, engine.Session.World.Factions[1].Reputation);
        Assert.Contains(outcome.Outputs, o => o.Text.English == "Infamy: wanted (2).\nReputation with The Smugglers: well regarded.");
        Assert.Single(GameHistory.Replay(engine.Session), o => o.Text.English.Contains("Infamy: wanted"));
        // Back in town, the reputation has its consequence.
        Assert.Equal("hunter", Assert.Single(engine.Session.Events.Begun).Event);

        var read = GameRepository.Deserialize(GameRepository.Serialize(engine.Session));
        Assert.Equal(2, read.World.Standings.Single().Value);
        Assert.True(read.World.Factions[0].Threat!.Repeats);
        Assert.Equal(2, read.World.Factions[0].Threat!.Effects.Single().Step);
    }

    [Fact]
    public void WithoutTheOption_NothingMoves_UntilItIsTurnedOn()
    {
        var engine = NewGame(threats: false);
        Assert.Empty(engine.Forces.Apply([new() { Standing = "infamy", Add = 3 }]));
        Assert.Equal(0, Infamy(engine).Value);
        Assert.False(engine.Forces.Hold([new() { Standing = "infamy", Max = 1 }]));
        Assert.True(engine.Forces.Hold([new() { Measure = WorldMeasure.Day, Max = 1 }, new() { Quest = "raid", Done = false }]));

        // A game saved before standings existed gets them with the option.
        engine.Session.World.Standings.Clear();
        engine.SetOption(GameOptions.ThreatsId, "on");
        Assert.Equal("unknown", Infamy(engine).Level);
    }

    /// <summary>A state the rules put the hero in (an outlaw): the campaign says what it changes, once when it comes and once when it goes.</summary>
    [Fact]
    public async Task AStateOfTheHero_ChangesTheWorld_WhenItComesAndGoes()
    {
        var rules = new FakeRules { Adventures = [Raid], HeroStates = [new("outlaw", new("hors-la-loi", "outlaw"))] };
        var hunter = Campaign.Events[0];
        var campaign = Campaign with
        {
            StateRules = [new() { State = "outlaw", OnGained = [new() { Standing = "infamy", Add = 3 }], OnLost = [new() { Standing = "infamy", Add = -2 }] }],
            QuestRules = [Campaign.QuestRules[0] with { When = [new() { State = "outlaw", Done = false }] }],
        };
        IReadOnlyList<string> Check(CampaignDefinition c, IGameRules by) => c.Validate(World, id => id == "raid" ? Raid : null, by);
        Assert.Empty(Check(campaign, rules));
        Assert.Contains(Check(campaign, Fake), e => e.Contains("rule of the state \"outlaw\"") && e.Contains("unknown"));
        Assert.Contains(Check(Campaign with { Events = [hunter with { When = [new() { State = "ghost" }] }] }, rules), e => e.Contains("ghost"));
        Assert.Contains(Check(campaign with { StateRules = [new() { State = "outlaw" }] }, rules), e => e.Contains("needs \"onGained\" or \"onLost\""));

        var session = GameSession.Create("sea", "Sea", rules, new FakeCharacter(new FakeCharacter.State("Ana", 0)), Language.English, seed: 5,
            setting: new GameSetting { World = World, Campaign = campaign, Adventures = [Raid] });
        session.Options.Threats = false;
        session.Options.StoryEvents = false;
        var stay = TownPrompts.StayLabel.English;
        var engine = new GameEngine(session, rules, new ScriptedProvider([.. Enumerable.Repeat(Gm(stay, "The harbor is quiet."), 6)]));
        await engine.StartAsync();

        // Option off: nothing is counted, so that turning it on catches up.
        rules.InStates.Add("outlaw");
        await engine.PlayAsync("I wait.");
        Assert.Equal((0, 0), (Infamy(engine).Value, session.HeroStates.Count));

        session.Options.Threats = true;
        Assert.False(engine.Forces.Hold([new() { State = "outlaw", Done = false }]));
        Assert.True(engine.Forces.Hold([new() { State = "outlaw" }]));
        await engine.PlayAsync("I wait.");
        await engine.PlayAsync("I wait.");
        Assert.Equal(3, Infamy(engine).Value);
        Assert.Equal(["outlaw"], session.HeroStates);

        rules.InStates.Clear();
        await engine.PlayAsync("I wait.");
        Assert.Equal(1, Infamy(engine).Value);
        Assert.Empty(session.HeroStates);
    }
}
