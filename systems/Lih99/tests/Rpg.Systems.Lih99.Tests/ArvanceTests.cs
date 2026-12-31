using Rpg.Core.Dice;
using Rpg.Game;
using Rpg.Game.AutoPlay;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.Storage;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Lih99.Characters;
using Rpg.Systems.Lih99.Combat;
using Rpg.Systems.Lih99.Definitions;
using Rpg.Systems.Lih99.Game;
using Xunit.Abstractions;

namespace Rpg.Systems.Lih99.Tests;

/// <summary>
/// The open campaign of Arvance without a model nor its fights: the pace of the Low Maw, the final goal still within reach once everything went
/// wrong, and what becoming an Outlaw changes. Each walk writes its figures.
/// </summary>
public sealed class ArvanceTests(ITestOutputHelper output)
{
    private const string Campaign = "arvance-hunters", Finale = "the-heart-of-the-low-maw";
    private static readonly Lih99GameRules Rules = Lih99GameRules.Instance;

    private static GameSession NewGame(string name, int seed)
    {
        var (setting, start) = new SettingLibrary(Rules, new MemoryDocumentStore()).Setup(null, Campaign, null);
        return GameSession.Create("arvance", "Arvance", Rules, new Lih99Character(WalkthroughTests.AtLevel(Pregenerated.All.Single(c => c.Name == name), 5)),
            Language.English, (ulong)seed, adventure: start, setting: setting);
    }

    private static int Standing(GameSession session, string id) => session.World.Standings.Single(s => s.Id == id).Value;

    private static Threat ThreatOf(GameSession session, string faction) => session.World.Factions.Single(f => f.SourceId == faction).Threat!;

    private async Task<GameSession> Play(string name, int seed, Action<GameSession>? prepare = null)
    {
        var session = NewGame(name, seed);
        prepare?.Invoke(session);
        var save = GameRepository.Serialize(session);
        var gm = new WalkthroughGameMaster { Fights = false };
        var recorder = new AutoPlayRecorder(new AutoPlayReport { GameId = session.Id, Language = Language.English });
        var recorded = recorder.Record(gm, "gm");
        var player = new AutoPlayer(
            () => gm.Engine = new GameEngine(GameRepository.Deserialize(save), Rules, recorded, options: new GameEngineOptions { NarrateEncounterHighlights = false, RewriteQuests = false }),
            s => save = GameRepository.Serialize(s), new SuggestionPolicy((ulong)seed), recorder, new AutoPlayerOptions { MaxConsecutiveFailures = 1, MaxInputs = 1000 });
        var stop = await player.RunAsync();
        var s = gm.Engine!.Session;
        output.WriteLine($"{name} {seed}: {stop.Reason}, day {s.Story.Time / GameTime.MinutesPerDay + 1}, level {gm.Engine.Character.Level}, {s.CompletedAdventures.Count} adventures, "
            + $"notoriety {Standing(s, "notoriety")}, Low Maw at most {Furthest(s)}, {s.Log.OfType<RollResolved>().Count(r => r.Success == false)} failed rolls, setbacks {s.Goals.Setbacks.Count}, "
            + $"events {string.Join(" ", s.Log.OfType<StoryEventBegun>().Select(e => $"{e.EventId}@{e.Time / GameTime.MinutesPerDay + 1}"))}");
        Assert.True(stop.Reason == AutoPlayStopReason.Completed, $"{stop.Reason} {stop.Detail}\n" + AutoPlayReportWriter.Markdown(recorder.Report, s));
        Assert.Contains("silence-the-low-maw", s.Goals.Reached);
        Assert.True(s.Goals.Told);
        Assert.All(s.Log.OfType<TownStarted>(), t => Assert.NotEmpty(t.Board));
        Assert.True(ThreatOf(s, "low-maw").Ended);
        Assert.Equal(0, ThreatOf(s, "knights-of-corvelle").Reached);
        return s;
    }

    private static int Furthest(GameSession session) => session.Log.OfType<ThreatAdvanced>().Select(t => t.Reached).DefaultIfEmpty(0).Max();

    [Theory]
    [InlineData("Maren", 1)]
    [InlineData("Sive", 2)]
    [InlineData("Dorrik", 3)]
    [InlineData("Ilwen", 4)]
    public async Task TheLowMaw_IsFelt_ButSilenced(string name, int seed)
    {
        var session = await Play(name, seed);
        Assert.InRange(Furthest(session), 1, 3);
        Assert.Empty(session.Goals.Setbacks);
        Assert.Contains(session.Log.OfType<StoryEventBegun>(), e => e.EventId == "the-guilds-due");
        Assert.Contains("not-alone", session.Goals.Reached);
    }

    /// <summary>The Low Maw overflowed at the very start and every written quest was lost: the generic ones still lead to the end.</summary>
    [Theory]
    [InlineData("Maren", 1)]
    [InlineData("Sive", 2)]
    public async Task TheGoal_StaysWithinReach_WhenEverythingWentWrong(string name, int seed)
    {
        var session = await Play(name, seed, s =>
        {
            ThreatOf(s, "low-maw").Reached = 4;
            s.FailedAdventures.AddRange(s.Setting!.Campaign!.OpenWorld!.Quests!.Where(q => q != Finale));
        });
        Assert.Equal(["silence-the-low-maw/0"], session.Goals.Setbacks);
        Assert.True(Standing(session, "notoriety") >= 12);
        Assert.All(session.CompletedAdventures, id => Assert.True(id == Finale || id.StartsWith("quest-"), id));
    }

    [Fact]
    public void TheCampaign_IsCoherent() => Assert.Empty(CampaignCoherence.Problems(Rules.Campaigns.Single(c => c.Id == Campaign)));

    /// <summary>The creation assistant writes an open campaign of Arvance step by step, with this system's generic quests.</summary>
    [Fact]
    public void TheCreationAssistant_WorksInArvance()
    {
        var store = new MemoryDocumentStore();
        var library = new SettingLibrary(Rules, store);
        var draft = new CampaignDrafts(store).Create("arvance", Language.English, library);
        foreach (var (step, json) in new[]
        {
            (CampaignStep.Concept, """{ "title": "The Salt Road", "summary": "Someone taxes the road.", "hook": "The hero comes to town with a cart nobody paid for.", "background": "The council hired the riders.", "hub": "corvelle", "guild": "explorers-guild", "life": "Market days.", "level": 5, "partySize": 2 }"""),
            (CampaignStep.Powers, """{ "factions": [ { "id": "salt-riders", "name": "The Salt Riders", "description": "Masked riders.", "secret": "They serve the council.", "threat": { "name": "Own the road", "days": 4, "failures": 20, "steps": [ "A toll.", "A cart burns.", "The road is theirs." ], "effects": [ { "step": 2, "rumor": "a cart burned." } ] } } ] }"""),
            (CampaignStep.Standings, """{ "standings": [ { "id": "trust", "name": "Trust", "levels": [ { "at": 0, "name": "stranger" }, { "at": 3, "name": "friend" }, { "at": 6, "name": "protector" } ] } ], "pursuits": [ { "faction": "salt-riders", "standing": "trust" } ] }"""),
            (CampaignStep.Goals, """{ "goals": [ { "id": "free-road", "final": true, "title": "Free the road", "summary": "Nobody pays to walk home.", "when": [ { "standing": "trust", "min": 6 } ], "epilogue": "The carts roll again.", "setbacks": [ { "when": [ { "threat": "salt-riders", "min": 3 } ], "text": "The road is theirs.", "require": [ { "measure": "level", "min": 6 } ] } ] } ] }"""),
            (CampaignStep.Companions, """{ "firstCompanion": { "from": "nobody" } }"""),
            (CampaignStep.Events, """{ "events": [ { "id": "the-toll", "title": "The Toll", "due": true, "repeatDays": 8, "when": [ { "state": "outlaw", "done": false }, { "standing": "trust", "min": 3 } ], "steps": [ { "id": "asked", "moments": [ "town" ], "text": "A carter weeps at the gate.", "outcomes": [ { "label": "the hero hears them out", "imposed": { "days": 8 }, "generic": { "frame": "theft", "background": "The riders took it.", "onFailure": [ { "standing": "trust", "add": -1 } ] } } ] } ] } ] }"""),
            (CampaignStep.Quests, """{ "briefs": [ { "brief": { "id": "burned-cart", "title": "The Burned Cart", "giver": { "name": "Mara Quill", "description": "A tired carter." }, "place": { "name": "The Black Bend", "description": "Wheel ruts and ashes." }, "truth": "The riders wear the council's boots.", "objective": "Bring back the cart's strongbox.", "summary": "Mara Quill asks for help on the salt road. Nobody else dares." }, "onSuccess": [ { "standing": "trust", "add": 1 } ] }, { "brief": { "id": "missing-clerk", "title": "The Missing Clerk", "giver": { "name": "Tobin Ash", "description": "A tired scribe." }, "place": { "name": "The Toll House", "description": "Wheel ruts and ashes." }, "truth": "The riders wear the council's boots.", "objective": "Find the clerk who kept the toll book.", "summary": "Tobin Ash asks for help on the salt road. Nobody else dares." }, "onSuccess": [ { "standing": "trust", "add": 1 } ] }, { "brief": { "id": "riders-camp", "title": "The Riders' Camp", "giver": { "name": "Sela Voss", "description": "A tired drover." }, "place": { "name": "The Salt Hollow", "description": "Wheel ruts and ashes." }, "truth": "The riders wear the council's boots.", "objective": "Learn who pays the riders.", "summary": "Sela Voss asks for help on the salt road. Nobody else dares." }, "when": [ { "quest": "missing-clerk" } ], "onSuccess": [ { "standing": "trust", "add": 1 } ] } ], "frames": [ { "frame": "escort", "onSuccess": [ { "standing": "trust", "add": 1 } ] } ] }"""),
        })
        {
            var result = CampaignAssistant.Write(draft, step, json, Rules, library);
            Assert.True(result.Errors.Count == 0, $"{step}: {string.Join("\n", result.Errors)}");
            draft = result.Draft;
        }
        Assert.Empty(CampaignAssistant.Finish(draft, Rules, library).Errors);
    }

    /// <summary>A crime puts a price on the hero's head, takes a contract against an Outlaw off their board, and a pardon wipes it out.</summary>
    [Fact]
    public async Task AnOutlaw_IsWanted_UntilPardoned()
    {
        var session = NewGame("Maren", 1);
        var gm = new WalkthroughGameMaster { Fights = false };
        var engine = gm.Engine = new GameEngine(session, Rules, gm);
        await engine.StartAsync();
        var hero = (Lih99Character)engine.Character;
        Assert.Empty(session.HeroStates);

        hero.Sheet = hero.Sheet.BecomeOutlaw();
        await engine.PlayAsync("I wait.");
        Assert.Equal(["outlaw"], session.HeroStates);
        Assert.Equal(2, Standing(session, "wanted"));

        hero.Sheet = hero.Sheet.Pardoned();
        await engine.PlayAsync("I wait.");
        Assert.Empty(session.HeroStates);
        Assert.Equal(0, Standing(session, "wanted"));
    }

    /// <summary>Two hunters have no chance against the guardian of the heart; with those who go down with them, they win; a hero alone takes a real risk.</summary>
    [Fact]
    public void TheGuardian_IsBeatenTogether_NotAlone()
    {
        var adventure = Rules.Adventures.Single(a => a.Id == Finale);
        var allies = adventure.Scenes.SelectMany(s => s.Follows).Distinct().Select(id => adventure.FindNpc(id)!).Where(n => n.Creature is not null)
            .Select(n => new FightAlly(n.Name.English, (PersonFoe)Catalog.Instance.FindCreature(n.Creature!)!)).ToList();
        Assert.Equal(2, allies.Count);
        double Rate(int party, IReadOnlyList<FightAlly> with)
        {
            int wins = 0, fights = 0;
            foreach (var name in Pregenerated.All)
            {
                var (hero, others) = WalkthroughTests.PartyFor(adventure, name);
                for (ulong seed = 1; seed <= 25; seed++, fights++)
                {
                    var fight = Fight.Start([.. others.Prepend(hero).Take(party).Select((c, i) => new FightMember($"c{i}", new Lih99Character(c)))],
                        [new FoeGroup(Catalog.Instance.FindCreature("guardian-cave-spider-3")!, 1)], new SeededRandomSource(seed), labyrinth: true, allies: with);
                    while (!fight.IsOver)
                        fight.Act("auto");
                    wins += fight.Outcome == FightOutcome.Victory ? 1 : 0;
                }
            }
            return (double)wins / fights;
        }
        double alone = Rate(2, []), single = Rate(1, allies), together = Rate(2, allies);
        output.WriteLine($"without them {alone:P0}, a hero alone with them {single:P0}, two with them {together:P0}");
        Assert.True(alone < 0.1, $"alone: {alone:P0}");
        Assert.InRange(single, 0.35, 0.85);
        Assert.InRange(together, 0.8, 1);

        var (setting, start) = new SettingLibrary(Rules, new MemoryDocumentStore()).Setup(null, Campaign, null);
        var session = GameSession.Create("pair", "Pair", Rules, new Lih99Character(WalkthroughTests.AtLevel(Pregenerated.All[0], 7)), Language.English, 1, adventure: start, setting: setting,
            companions: [new NewCompanion(new Lih99Character(WalkthroughTests.AtLevel(Pregenerated.All[1], 7)))]);
        Assert.NotEqual(Challenge.Deadly, new GameEngine(session, Rules, new WalkthroughGameMaster()).PartyRules.ChallengeOf(adventure));
    }
}
