using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.AI;
using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Engine;
using Rpg.Game.GameMaster;
using Rpg.Game.Quests;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>
/// What becomes of the quests of an open world: failed, too late, given up, forced on the hero (<see cref="ImposedQuest"/>), posted under a
/// condition (<see cref="QuestRule"/>), or filled from the system's frames (<see cref="GenericQuests"/>).
/// </summary>
public class QuestFateTests
{
    private const string WorldJson = """
        {
          "id": "sea", "title": { "fr": "La Mer", "en": "The Sea" }, "summary": { "fr": "Une mer.", "en": "A sea." }, "description": { "fr": "Des îles.", "en": "Islands." },
          "locations": [ { "id": "port", "kind": "settlement", "name": { "fr": "Port", "en": "Harbor" }, "description": { "fr": "Un port.", "en": "A harbor." } } ],
          "standings": [ { "id": "infamy", "name": { "fr": "Infamie", "en": "Infamy" },
            "levels": [ { "at": 0, "name": { "fr": "inconnu", "en": "unknown" } }, { "at": 5, "name": { "fr": "légende", "en": "legend" } } ] } ]
        }
        """;

    private const string CampaignJson = """
        {
          "id": "crew", "world": "sea", "title": { "fr": "L'équipage", "en": "The Crew" }, "summary": { "fr": "Des pirates.", "en": "Pirates." },
          "start": "port", "options": ["story-events", "threats"],
          "openWorld": { "hub": "port", "board": 3, "quests": ["raid", "vault", "trial", "ambush"] },
          "questRules": [
            { "quest": "raid", "days": 3, "onSuccess": [ { "standing": "infamy", "add": 1 } ], "onFailure": [ { "standing": "infamy", "add": 2 } ] },
            { "quest": "vault", "when": [ { "standing": "infamy", "min": 2 } ] },
            { "quest": "trial", "onFailure": [ { "standing": "infamy", "add": 3 } ] } ],
          "events": [
            { "id": "summons", "title": { "fr": "La convocation", "en": "The Summons" }, "due": true, "when": [ { "standing": "infamy", "min": 1 } ], "steps": [
              { "id": "comes", "moments": ["town"], "text": { "fr": "Un héraut entre.", "en": "A herald walks in." }, "outcomes": [
                { "label": { "fr": "convoqué", "en": "summoned" }, "input": { "fr": "écouter", "en": "listen" }, "quest": "trial", "imposed": { "days": 4 } } ] } ] },
            { "id": "trap", "title": { "fr": "Le piège", "en": "The Trap" }, "due": true, "when": [ { "quest": "trial", "failed": true } ], "steps": [
              { "id": "springs", "moments": ["town"], "text": { "fr": "Des soldats entrent.", "en": "Soldiers walk in." }, "outcomes": [
                { "label": { "fr": "pris", "en": "caught" }, "input": { "fr": "se retourner", "en": "turn around" }, "quest": "ambush", "imposed": { "atOnce": true } } ] } ] } ]
        }
        """;

    private static Adventure Quest(string id, string title) => Adventure.Parse($$"""
        {
          "id": "{{id}}", "level": 1, "title": { "fr": "{{title}}", "en": "{{title}}" }, "summary": { "fr": "Résumé.", "en": "Summary." },
          "hook": { "fr": "Accroche.", "en": "Hook." }, "background": { "fr": "Fond.", "en": "Background." },
          "quest": { "title": { "fr": "Quête {{title}}", "en": "Quest {{title}}" }, "goal": { "fr": "Réussir.", "en": "Succeed." } },
          "scenes": [
            { "id": "s0", "title": { "fr": "Quai", "en": "Dock" }, "goal": { "fr": "But.", "en": "Goal." }, "notes": { "fr": "Notes.", "en": "Notes." },
              "exits": [ { "scene": "won", "when": { "fr": "Gagné.", "en": "Won." } }, { "scene": "lost", "when": { "fr": "Perdu.", "en": "Lost." } } ] },
            { "id": "won", "title": { "fr": "Butin", "en": "Loot" }, "goal": { "fr": "But.", "en": "Goal." }, "notes": { "fr": "Notes.", "en": "Notes." } },
            { "id": "lost", "title": { "fr": "Naufrage", "en": "Wreck" }, "goal": { "fr": "But.", "en": "Goal." }, "notes": { "fr": "Notes.", "en": "Notes." }, "fails": true } ]
        }
        """);

    private sealed class Frames(params string[] ids) : IQuestRules
    {
        IReadOnlyList<QuestFrame> IQuestRules.Frames { get; } = [.. ids.Select(id => new QuestFrame
        {
            Id = id,
            Pools = new Dictionary<string, IReadOnlyList<JsonObject>> { ["what"] = [new() { ["goods"] = new JsonObject { ["fr"] = "du rhum", ["en"] = "rum" } }] },
            Adventure = (JsonObject)JsonNode.Parse($$"""
                { "title": { "fr": "{{id}}", "en": "{{id}}" }, "summary": { "fr": "Livrer {what.goods}.", "en": "Deliver {what.goods}." }, "hook": { "fr": "A.", "en": "H." },
                  "background": { "fr": "Fond.", "en": "Background." },
                  "scenes": [ { "id": "s0", "place": "{start.id}", "title": { "fr": "Cale", "en": "Hold" }, "goal": { "fr": "But.", "en": "Goal." }, "notes": { "fr": "Notes.", "en": "Notes." } } ] }
                """)!,
        })];

        public IReadOnlyDictionary<string, JsonNode> Values(QuestFrame frame, IReadOnlyList<int> levels, IRandomSource random) => new Dictionary<string, JsonNode>();
    }

    private static readonly FakeRules Fake = new() { Adventures = [Quest("raid", "Raid"), Quest("vault", "Vault"), Quest("trial", "Trial"), Quest("ambush", "Ambush")], Quests = new Frames("cargo", "feud"), WithTime = true };

    private static WorldDefinition World => JsonSerializer.Deserialize<WorldDefinition>(WorldJson, Adventure.JsonOptions)!;
    private static CampaignDefinition Campaign => JsonSerializer.Deserialize<CampaignDefinition>(CampaignJson, Adventure.JsonOptions)!;

    private static GameEngine NewGame(CampaignDefinition campaign, params string[] answers) => NewGame(campaign, new ScriptedProvider(answers));

    private static GameEngine NewGame(CampaignDefinition campaign, ScriptedProvider provider)
    {
        var session = GameSession.Create("sea", "Sea", Fake, new FakeCharacter(new FakeCharacter.State("Ana", 0)), Language.English, seed: 5,
            setting: new GameSetting { World = World, Campaign = campaign, Adventures = [.. Fake.Adventures] });
        return new GameEngine(session, Fake, provider, options: new GameEngineOptions { RewriteQuests = false });
    }

    private static string Gm(string scene, string narration, params object[] actions) => JsonSerializer.Serialize(new { narration, actions, scene });
    private const string Stay = "(stay in town)", Over = "(end of the adventure)", Summary = "Summary.";
    private static readonly string[] Leaving = [Gm(Stay, "The harbor."), Summary, Summary, Gm("Dock", "The dock.")];

    private static int Infamy(GameEngine engine) => engine.Session.World.Standings.Single().Value;
    private static IReadOnlyList<string> Errors(CampaignDefinition campaign) => campaign.Validate(World, id => Fake.Adventures.FirstOrDefault(a => a.Id == id), Fake);

    [Fact]
    public void TheRules_AreValidated()
    {
        Assert.Empty(Errors(Campaign));
        Assert.Contains(Errors(Campaign with { QuestRules = [new() { Quest = "raid", Days = 0 }] }), e => e.Contains("days 0"));
        // Without its price, the summons could be refused for nothing.
        Assert.Contains(Errors(Campaign with { QuestRules = [] }), e => e.Contains("costs nothing"));
        Assert.Contains(Errors(Campaign with { QuestRules = [.. Campaign.QuestRules, new() { Quest = "ambush", When = [new() { Standing = "infamy", Min = 1 }] }] }), e => e.Contains("posts on its board"));

        var summons = Campaign.Events[0];
        IReadOnlyList<string> Outcome(ImposedQuest imposed, params EventMoment[] moments) => Errors(Campaign with { Events = [summons with
            { Steps = [summons.Steps[0] with { Moments = moments, Outcomes = [summons.Steps[0].Outcomes[0] with { Imposed = imposed }] }] }] });
        Assert.Contains(Outcome(new(), EventMoment.Town), e => e.Contains("needs \"days\""));
        Assert.Contains(Outcome(new(AtOnce: true), EventMoment.Quest), e => e.Contains("only moment is \"town\""));

        var floors = Campaign with { Adventures = ["raid"], OpenWorld = Campaign.OpenWorld! with { Dungeon = ["raid"], Quests = ["vault", "trial", "ambush"] } };
        Assert.Contains(Errors(floors), e => e.Contains("cannot be failed"));
        IReadOnlyList<string> Generic(GenericQuests generic) => Errors(Campaign with { OpenWorld = Campaign.OpenWorld! with { Generic = generic } });
        Assert.Empty(Generic(new() { Posted = 1, Frames = [new() { Frame = "cargo" }] }));
        Assert.Contains(Generic(new() { Posted = 9, Frames = [new() { Frame = "lost" }] }), e => e.Contains("posted 9"));
        Assert.Contains(Generic(new() { Posted = 1, Frames = [new() { Frame = "lost" }] }), e => e.Contains("frame \"lost\": unknown"));

        var raid = Fake.Adventures[0];
        Assert.Contains((raid with { Scenes = [raid.Scenes[0] with { Fails = true }, raid.Scenes[1], raid.Scenes[2]] }).Validate(Fake), e => e.Contains("only a final scene"));
        Assert.Contains((raid with { Scenes = [raid.Scenes[0], raid.Scenes[1] with { Fails = true }, raid.Scenes[2]] }).Validate(Fake), e => e.Contains("cannot be completed"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AQuestThatEndsBadly_IsFailed_ByItsSceneOrByTheGm(bool byScene)
    {
        var failed = new { type = "update_quest", title = "Quest Raid", status = "failed", note = "Lost." };
        var engine = NewGame(Campaign with { Events = [] }, [.. Leaving, Gm(byScene ? "Wreck" : "Loot", "Onward."), Summary, Gm(byScene ? "Wreck" : "Loot", "There."),
            Gm(Over, "It is over."), byScene ? Gm("Wreck", "You sink.") : Gm("Loot", "The hold is empty.", failed), Summary, Summary, Gm(Stay, "They stare.")]);
        await engine.StartAsync();
        Assert.DoesNotContain("vault", engine.Session.Board);
        await engine.ForceProgressAsync("town:raid");
        await engine.PlayAsync("I sail.");
        var outcome = await engine.PlayAsync("I give in.");

        Assert.True(engine.InTown);
        Assert.Empty(engine.Session.CompletedAdventures);
        Assert.Equal(["raid"], engine.Session.FailedAdventures);
        Assert.Equal(QuestStatus.Failed, engine.Session.World.Quests.Single(q => q.Title == "Quest Raid").Status);
        Assert.Equal(2, Infamy(engine));
        Assert.Contains(outcome.Outputs, o => o.Text.English == "Quest failed: \"Raid\".");
        Assert.Single(GameHistory.Replay(engine.Session), o => o.Text.English == "Quest failed: \"Raid\".");
        var provider = (ScriptedProvider)engine.Models.For(ModelRole.GameMaster);
        Assert.Contains("Let this failure be felt", string.Concat(provider.Requests[^1].Messages.Select(m => m.Content)));
        // Not posted again; what the new infamy calls for is.
        Assert.DoesNotContain("raid", engine.Session.Board);
        Assert.Contains("vault", engine.Session.Board);
        Assert.Equal(["raid"], GameRepository.Deserialize(GameRepository.Serialize(engine.Session)).FailedAdventures);
    }

    [Fact]
    public async Task ADeadline_FailsTheQuest_UnlessItsFinalSceneIsReached()
    {
        var engine = NewGame(Campaign with { Events = [] }, [.. Leaving, Gm("Dock", "You wait."), Summary, Summary, Gm(Stay, "Too late.")]);
        await engine.StartAsync();
        var taken = await engine.ForceProgressAsync("town:raid");
        var progress = engine.Session.Adventure!;
        int day = GameTime.Day(progress.Deadline!.Value);
        Assert.Equal(GameTime.Day(engine.Session.Story.Time) + 3, day);
        Assert.Contains(taken.Outputs, o => o.Text.English == $"To be done by day {day}.");
        Assert.Contains($"To be done by day {day}.", engine.Session.World.Quests.Single().Notes);

        engine.Session.Story.Time = progress.Deadline.Value + 1;
        await engine.PlayAsync("I wait.");
        Assert.True(engine.InTown);
        Assert.Equal(AdventureFailure.Expired, engine.Session.Log.OfType<AdventureFailed>().Single().Why);
        Assert.Equal(2, Infamy(engine));

        // On its last scene, the goal is reached in time.
        engine = NewGame(Campaign with { Events = [] }, [.. Leaving, Gm("Loot", "Onward."), Summary, Gm("Loot", "The loot.")]);
        await engine.StartAsync();
        await engine.ForceProgressAsync("town:raid");
        engine.Session.Story.Time = engine.Session.Adventure!.Deadline!.Value + 1;
        await engine.PlayAsync("I sail.");
        Assert.Empty(engine.Session.FailedAdventures);
        Assert.Equal("won", engine.Session.Adventure!.SceneId);
    }

    [Fact]
    public async Task AQuest_IsGivenUpAtAnyTime()
    {
        var engine = NewGame(Campaign with { Events = [] }, [.. Leaving, Summary, Summary, Gm(Stay, "Back already?")]);
        await engine.StartAsync();
        await engine.ForceProgressAsync("town:raid");
        Assert.True(Assert.Single(engine.ProgressOptions).GivesUp);
        await engine.ForceProgressAsync("abandon");
        Assert.True(engine.InTown);
        Assert.Equal(["raid"], engine.Session.FailedAdventures);
        Assert.Equal(2, Infamy(engine));
    }

    /// <summary>The player says so in the story: the GM's "scene" field gives the quest up, except where leaving ends the story.</summary>
    [Fact]
    public async Task AQuest_IsGivenUpThroughTheGm()
    {
        var provider = new ScriptedProvider([.. Leaving, Gm("(give the quest up)", "You turn back for good."), Summary, Summary, Gm(Stay, "Back already?")]);
        var engine = NewGame(Campaign with { Events = [] }, provider);
        await engine.StartAsync();
        await engine.ForceProgressAsync("town:raid");
        await engine.PlayAsync("It is beyond me. I go home and give up.");
        Assert.Contains("(give the quest up)", provider.Requests[4].JsonSchema!.Schema.ToString());
        Assert.True(engine.InTown);
        Assert.Equal(AdventureFailure.Abandoned, engine.Session.Log.OfType<AdventureFailed>().Single().Why);
        Assert.Equal(2, Infamy(engine));

        var final = NewGame(Campaign with { Events = [] }, [.. Leaving, Gm("Loot", "Onward."), Summary, Gm("Loot", "There.")]);
        await final.StartAsync();
        await final.ForceProgressAsync("town:raid");
        Assert.True(final.Director.GmMayGiveUp);
        await final.PlayAsync("I walk on.");
        Assert.False(final.Director.GmMayGiveUp);
        Assert.True(final.Director.MayGiveUp);
    }

    /// <summary>Resting for days ends no scene: what the state of the world calls for comes all the same.</summary>
    [Theory]
    [InlineData("days_off", true)]
    [InlineData("nap", false)]
    public async Task DaysSpentInTown_BringWhatIsDue(string rest, bool comes)
    {
        var engine = NewGame(Campaign, Gm(Stay, "The harbor."), Gm(Stay, "You rest.", new { type = rest }));
        await engine.StartAsync();
        engine.Forces.Apply([new() { Standing = "infamy", Add = 1 }]);
        await engine.PlayAsync("I rest.");
        Assert.Equal(comes, engine.Session.Events.Begun.Count == 1);
    }

    /// <summary>In town, the herald's summons heard: the trial is imposed, and waits.</summary>
    private static async Task<GameEngine> Summoned(params string[] then)
    {
        var engine = NewGame(Campaign, [Gm(Stay, "The harbor."), Gm(Stay, "He reads."), .. then]);
        await engine.StartAsync();
        engine.Forces.Apply([new() { Standing = "infamy", Add = 1 }]);
        engine.Events.Reach(EventMoment.Town, new TurnOutputs(null));
        await engine.PlayAsync("listen");
        return engine;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnImposedQuest_IsRefusedAtAPrice_ByTheEngineOrTheGm(bool byOption)
    {
        var engine = await Summoned(Gm("(refuse: Trial)", "You tear it up."));
        var choice = engine.TownChoices[0];
        Assert.Equal(("trial", true, GameTime.Day(engine.Session.Story.Time) + 4), (choice.Adventure.Id, choice.Imposed, GameTime.Day(choice.Due!.Value)));
        Assert.True(engine.ProgressOptions[^1].GivesUp);
        Assert.Equal("(refuse: Trial)", engine.TownSceneChoices[^1]);

        if (byOption)
            await engine.ForceProgressAsync("refuse:trial");
        else
            await engine.PlayAsync("Never.");
        Assert.True(engine.InTown);
        Assert.Equal(["trial"], engine.Session.FailedAdventures);
        Assert.Equal(4, Infamy(engine));
        Assert.True(engine.Session.Events.Begun.Single().Ended);

        // A respite first, then what failing the trial brings.
        engine.Events.Reach(EventMoment.Town, new TurnOutputs(null));
        Assert.Single(engine.Session.Events.Begun);
        engine.Session.Story.Time += OpenWorldDefinition.DefaultRespite * GameTime.MinutesPerDay;
        engine.Events.Reach(EventMoment.Town, new TurnOutputs(null));
        Assert.Equal("trap", engine.Session.Events.Begun[^1].Event);
    }

    [Fact]
    public async Task AnImposedQuestIgnored_IsFailedInTheEnd()
    {
        var engine = await Summoned(Gm(Stay, "Days go by."));
        engine.Session.Story.Time += 5 * GameTime.MinutesPerDay;
        await engine.PlayAsync("I sleep.");
        Assert.Equal(AdventureFailure.Expired, engine.Session.Log.OfType<AdventureFailed>().Single().Why);
        Assert.Equal(4, Infamy(engine));
        Assert.Null(engine.Events.OfferedQuest);
    }

    [Fact]
    public async Task AnImposedQuestTaken_KeepsItsDeadline_AndEndsItsEvent()
    {
        var engine = await Summoned(Summary, Summary, Gm("Dock", "The court."), Gm("Loot", "Onward."), Summary, Gm("Loot", "The verdict."), Gm(Over, "Free."), Gm("Loot", "You walk out."),
            Summary, Summary, Gm(Stay, "Home."));
        long due = engine.TownChoices[0].Due!.Value;
        await engine.ForceProgressAsync("town:trial");
        Assert.Equal(due, engine.Session.Adventure!.Deadline);
        await engine.PlayAsync("I walk on.");
        await engine.PlayAsync("I leave.");
        Assert.Equal(["trial"], engine.Session.CompletedAdventures);
        Assert.True(engine.Session.Events.Begun.Single().Ended);
        Assert.NotNull(engine.Session.Events.ImposedOverAt);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnUnavoidableQuest_StartsWhateverThePlayerDoes(bool leaving)
    {
        var engine = NewGame(Campaign, [Gm(Stay, "The harbor."), .. leaving ? Array.Empty<string>() : [Gm(Stay, "Blades.")], Summary, Summary, Gm("Dock", "Surrounded.")]);
        await engine.StartAsync();
        engine.Session.FailedAdventures.Add("trial");
        engine.Events.Reach(EventMoment.Town, new TurnOutputs(null));
        if (leaving)
            await engine.ForceProgressAsync("town:raid");
        else
            await engine.PlayAsync("turn around");
        Assert.Equal("ambush", engine.Session.Adventure!.AdventureId);
        var provider = (ScriptedProvider)engine.Models.For(ModelRole.GameMaster);
        Assert.Contains("The character has no choice: \"Ambush\" begins now.", string.Concat(provider.Requests[^1].Messages.Select(m => m.Content)));
    }

    [Fact]
    public async Task AnEventThatRepeats_ImposesANewGenericQuestEachTime()
    {
        var summons = Campaign.Events[0];
        CampaignDefinition Hunted(GenericQuestRule quest) => Campaign with
        {
            QuestRules = [],
            Events = [summons with { RepeatDays = 1, Steps = [summons.Steps[0] with { Outcomes = [summons.Steps[0].Outcomes[0] with { Quest = null, Generic = quest }] }] }],
        };
        var price = new GenericQuestRule { Frame = "feud", Background = new("Les chasseurs.", "The hunters."), OnFailure = [new() { Standing = "infamy", Add = 1 }], OnSuccess = [new() { Standing = "infamy", Add = 2 }] };
        Assert.Empty(Errors(Hunted(price)));
        Assert.Contains(Errors(Hunted(price with { OnFailure = [] })), e => e.Contains("costs nothing"));
        Assert.Contains(Errors(Hunted(price with { Frame = "lost" })), e => e.Contains("frame \"lost\": unknown"));

        var engine = NewGame(Hunted(price), Gm(Stay, "The harbor."), Gm(Stay, "He reads."), Gm(Stay, "Again."), Summary, Summary, Gm("Hold", "The hold."), Gm(Over, "Done."),
            Gm("Hold", "Over."), Summary, Summary, Gm(Stay, "Home."));
        await engine.StartAsync();
        engine.Forces.Apply([new() { Standing = "infamy", Add = 1 }]);
        engine.Events.Reach(EventMoment.Town, new TurnOutputs(null));
        Assert.Contains(engine.Session.Story.CurrentScene.Transcript, m => m.Content.Contains("not written yet"));
        await engine.PlayAsync("listen");
        var first = engine.TownChoices[0];
        Assert.Equal(("quest-feud-1", true), (first.Adventure.Id, first.Imposed));
        // The board is drawn again: the forced quest is not one of its offers.
        engine.Town.DrawBoard();
        Assert.Equal("quest-feud-1", engine.TownChoices[0].Adventure.Id);
        await engine.ForceProgressAsync("refuse:quest-feud-1");
        Assert.Equal(2, Infamy(engine));
        Assert.Empty(engine.Session.Quests.Given);

        engine.Session.Story.Time += OpenWorldDefinition.DefaultRespite * GameTime.MinutesPerDay;
        engine.Events.Reach(EventMoment.Town, new TurnOutputs(null));
        await engine.PlayAsync("listen");
        Assert.Equal("quest-feud-2", engine.TownChoices[0].Adventure.Id);
        Assert.Equal("quest-feud-2", GameRepository.Deserialize(GameRepository.Serialize(engine.Session)).Quests.Given.Keys.Single());
        await engine.ForceProgressAsync("town:quest-feud-2");
        Assert.Equal(["quest-feud-2"], engine.Session.Quests.Taken);
        await engine.PlayAsync("I fight.");
        Assert.Equal(["quest-feud-2"], engine.Session.CompletedAdventures);
        Assert.Equal(4, Infamy(engine));
        Assert.True(engine.Session.Events.Begun[^1].Ended);
    }

    [Fact]
    public async Task GenericQuests_FillTheBoard_WithTheirEffects()
    {
        var campaign = Campaign with
        {
            Events = [],
            OpenWorld = Campaign.OpenWorld! with
            {
                Quests = ["raid", "vault"],
                Generic = new()
                {
                    Posted = 1,
                    Frames = [new() { Frame = "cargo", Background = new("La Marine guette.", "The navy watches."), OnSuccess = [new() { Standing = "infamy", Add = 1 }] },
                        new() { Frame = "feud", When = [new() { Standing = "infamy", Min = 1 }] }],
                },
            },
            QuestRules = [Campaign.QuestRules[1]],
        };
        Assert.Empty(Errors(campaign));
        var engine = NewGame(campaign, Gm(Stay, "The harbor."), Summary, Summary, Gm("Hold", "The hold."), Gm(Over, "Done."), Gm("Hold", "Delivered."), Summary, Summary, Gm(Stay, "Home."));
        await engine.StartAsync();
        // The vault waits for some infamy, and so does the feud.
        Assert.Equal(["raid", "quest-cargo-1"], engine.Session.Board);
        var cargo = engine.TownChoices[1].Adventure;
        Assert.Equal(("Deliver rum.", "Background. The navy watches."), (cargo.Summary.English, cargo.Background.English));

        await engine.ForceProgressAsync("town:quest-cargo-1");
        await engine.PlayAsync("I deliver.");
        Assert.Equal(["quest-cargo-1"], engine.Session.CompletedAdventures);
        Assert.Equal(1, Infamy(engine));
        Assert.Equal(3, engine.Session.Board.Count);
        Assert.Contains(engine.Session.Board, id => QuestDirector.FrameOf(id) == "feud");
        Assert.Equal(4 + 3, engine.Session.Setting!.Adventures.Count);
    }
}
