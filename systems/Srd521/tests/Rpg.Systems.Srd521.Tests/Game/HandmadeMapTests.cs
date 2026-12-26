using Rpg.AI;
using Rpg.Core.Dice;
using Rpg.Game;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Tactics;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>Fights on the maps the content draws: who starts where, and what the GM is told of it.</summary>
public class HandmadeMapTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static TacticalMapDefinition Chapel() => new()
    {
        Theme = MapThemes.Room,
        Rows = ["################", "#..............#", "#..............#", "#......oo......#", "#..............#", "#..............#", "################"],
        Party = "b3:c5",
        Foes = "i2:o6",
        Features = [new(new("l’autel", "the altar"), "h4:i4")],
    };

    /// <summary>The planned fights of the Willow Vale campaign, as a game plays them.</summary>
    public static TheoryData<string, string, int> PlannedFights()
    {
        var data = new TheoryData<string, string, int>();
        foreach (var (adventure, scene, index) in Campaign().SelectMany(a => a.Scenes.SelectMany(s => s.Encounters.Select((_, i) => (a.Id, s.Id, i)))))
            data.Add(adventure, scene, index);
        return data;
    }

    private static IEnumerable<Rpg.Game.Adventures.Adventure> Campaign()
    {
        var rules = Srd521GameRules.Instance;
        var campaign = rules.Campaigns.Single(c => c.Id == "willow-vale-chronicles");
        var setting = new ResolvedSetting(rules.Worlds.Single(w => w.Id == campaign.World), campaign);
        return campaign.Adventures.Select(id => rules.Adventures.Single(a => a.Id == id).Bind(setting));
    }

    [Theory]
    [MemberData(nameof(PlannedFights))]
    public void EveryPlannedFightOfTheCampaign_HasItsMap_WhereBothSidesFit(string adventure, string scene, int index)
    {
        var bound = Campaign().Single(a => a.Id == adventure);
        var encounter = bound.FindScene(scene)!.Encounters[index];
        Assert.NotNull(encounter.Map);
        var map = encounter.Map.ToMap();
        for (ulong seed = 1; seed <= 5; seed++)
        {
            var companions = new[] { "cleric", "rogue", "wizard" }.Select(c => new FightCompanion(c, Builds.AtLevel(Pregenerated.OfClass(c)!, bound.Level, Catalog), CompanionTactics.Default)).ToList();
            var fight = Fight.Start(Catalog, Builds.AtLevel(Pregenerated.OfClass("fighter")!, bound.Level, Catalog), FightSimulation.Groups(bound, encounter), new SeededRandomSource(seed), companions: companions, map: map);
            // Before anyone moved: the log's positions are gone, but the fight opened on the drawn ground and can be won.
            Assert.Same(map, fight.Map);
            for (int turn = 0; turn < 200 && !fight.IsOver; turn++)
                CombatTactics.PlayPlayerTurn(fight);
            Assert.True(fight.IsOver, $"{adventure}/{scene} seed {seed}: nobody finds anybody.");
        }
    }

    private static Fight InTheChapel(CombatRange range, ulong seed = 1) => Fight.Start(Catalog, Combat.FightTests.Thorin(), [new EnemyGroup("zombie", 2, range)], new SeededRandomSource(seed),
        companions: [new("mira", SpellActionTests.Mira(), CompanionTactics.Default)], map: Chapel().ToMap());

    [Fact]
    public void EachSide_StartsOnItsSquares()
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var fight = InTheChapel(CombatRange.Far, seed);
            var zone = Chapel().ToMap();
            // The zombies are slow: whoever acted first is still on its squares, or next to them.
            Assert.Contains(fight.SpaceOf(fight.Player)!.Value.Anchor, zone.PartyZone);
            Assert.All(fight.Companions, c => Assert.True(fight.SpaceOf(c)!.Value.Anchor.X <= 8));
            // A failed check left them in melee: next to the party, whatever the map says.
            Assert.Contains(InTheChapel(CombatRange.Melee, seed).Enemies, e => fight.SpaceOf(fight.Player) is not null && e.Side == CombatSide.Enemy);
        }
        Assert.Contains("The place: the altar (h4).", string.Join("\n", InTheChapel(CombatRange.Near).Log.Select(e => e.Text.English)));
    }

    [Theory]
    [InlineData("g4", "j4", "Thorin behind the altar", "Thorin derrière l’autel")]
    [InlineData("h3", "m2", "Thorin by the altar", "Thorin près de l’autel")]
    public void TheReport_SaysWhoStandsWhere(string hero, string foe, string english, string french)
    {
        var fight = Fight.Start(Catalog, Combat.FightTests.Thorin(), [new EnemyGroup("zombie", 1, CombatRange.Near)], new SeededRandomSource(1), map: Chapel().ToMap());
        var state = fight.Save();
        fight = Fight.Restore(Catalog, state with { Grid = state.Grid! with { Squares = new Dictionary<string, string> { [fight.Player.Id] = hero, [fight.Enemies[0].Id] = foe } } }, new SeededRandomSource(1));
        Assert.Contains(english, fight.Whereabouts()!.English);
        Assert.Contains(french, fight.Whereabouts()!.French);
    }

    private sealed class AmbushGm : ILlmProvider
    {
        private int _calls;

        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default) => Task.FromResult(new LlmResponse(_calls++ == 0
            ? """{ "narration": "The dead rise.", "actions": [ { "type": "start_combat", "monster": "Zombie", "count": 1, "distance": "near" } ] }"""
            : """{ "narration": "…", "actions": [] }""", "stop", null));

        public IAsyncEnumerable<string> StreamAsync(LlmRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }

    [Fact]
    public async Task AnImprovisedFight_IsPlayedOnTheMapOfThePlace()
    {
        var rules = Srd521GameRules.Instance;
        var world = rules.Worlds.Single(w => w.Id == "sunreach-lands");
        var session = GameSession.Create("crypt", "Crypt", rules, rules.CreateCharacter(Combat.FightTests.Thorin()), Language.English, 3, setting: new GameSetting { World = world });
        session.Options.TacticalCombat = true;
        session.World.CurrentLocationId = "melissa-crypt";
        var engine = new GameEngine(session, rules, new AmbushGm(), options: new GameEngineOptions { NarrateEncounterHighlights = false });
        await engine.PlayAsync("I walk on.");
        var map = engine.Encounter!.View.Map!;
        Assert.Equal(world.Locations.Single(l => l.Id == "melissa-crypt").Map!.Rows, map.Rows);
        Assert.Contains(map.Features, f => f.Name.English == "the altar of the dead");
        // Read again from the save, features included.
        var restored = new GameEngine(GameRepository.Deserialize(GameRepository.Serialize(engine.Session)), rules, new AmbushGm());
        Assert.Equal(2, restored.Encounter!.View.Map!.Features.Count);
    }

    private const string Barn = """
        { "theme": "room", "width": 16, "height": 12, "walled": true, "parts": [
          { "name": "the hay cart", "ground": "obstacle", "squares": "h5:i6", "light": 0 },
          { "name": "the brazier", "ground": "obstacle", "squares": "h9", "light": 4 } ],
          "party": "b3:c8", "foes": "l3:n8" }
        """;

    private static async Task<(GameEngine Engine, ScriptedProvider Author)> Ambush(bool write, params string[] answers)
    {
        var rules = Srd521GameRules.Instance;
        var session = GameSession.Create("barn", "Barn", rules, rules.CreateCharacter(Combat.FightTests.Thorin()), Language.English, 3);
        session.Options.TacticalCombat = true;
        session.World.Locations.Add(new Rpg.Game.World.Location { Id = "barn", Name = "The Barn", Description = "Hay, a cart, a brazier.", Secret = "A trapdoor." });
        session.World.CurrentLocationId = "barn";
        session.Story.CurrentScene.Transcript.Add(new(Rpg.Game.Story.TranscriptRole.GameMaster, """{ "narration": "A horse neighs.", "actions": [ { "type": "note", "text": "ambush" } ] }"""));
        var author = new ScriptedProvider(answers);
        var engine = new GameEngine(session, rules, new ModelSet(new AmbushGm(), author: author), options: new GameEngineOptions { NarrateEncounterHighlights = false, WriteMaps = write });
        await engine.PlayAsync("I walk on.");
        return (engine, author);
    }

    [Fact]
    public async Task APlaceWithoutAMap_GetsOneFromTheAuthor_Once()
    {
        // A first answer with a square off the map goes back with what is wrong.
        var (engine, author) = await Ambush(true, Barn.Replace("l3:n8", "z15"), Barn);
        var map = engine.Encounter!.View.Map!;
        Assert.Contains(map.Features, f => f.Name.English == "the hay cart");
        Assert.Equal(16, map.Rows[0].Length);
        Assert.Equal(2, author.Requests.Count);
        Assert.Contains("off the map", author.Requests[1].Messages[^1].Content);
        var asked = string.Join("\n", author.Requests[0].Messages.Select(m => m.Content));
        Assert.Contains("Hay, a cart, a brazier.", asked);
        Assert.Contains("A horse neighs.", asked);
        Assert.DoesNotContain("trapdoor.", asked);
        Assert.DoesNotContain("ambush", asked);
        // Kept with the place, in the save too.
        Assert.NotNull(GameRepository.Deserialize(GameRepository.Serialize(engine.Session)).World.FindLocation("The Barn")!.Map);
    }

    [Fact]
    public async Task WithoutAUsableAnswer_TheEngineDrawsTheMap()
    {
        var (engine, _) = await Ambush(true, "no", "no");
        Assert.NotNull(engine.Encounter!.View.Map);
        Assert.Null(engine.Session.World.FindLocation("The Barn")!.Map);
        var (off, author) = await Ambush(false);
        Assert.NotNull(off.Encounter!.View.Map);
        Assert.Empty(author.Requests);
    }
}
