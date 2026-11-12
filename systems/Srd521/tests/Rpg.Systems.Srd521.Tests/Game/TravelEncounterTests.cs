using System.Text.Json;
using Rpg.AI;
using Rpg.Core.Dice;
using Rpg.Game;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Tests.Combat;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>Journeys: what the land crossed holds (tables per terrain), encounters that stop the journey, the hour that lights the sky.</summary>
public class TravelEncounterTests
{
    private static readonly Srd521GameRules Rules = Srd521GameRules.Instance;

    private static Journey Road(string terrain, int minutes) =>
        new(TravelPace.Normal, [minutes], minutes, []) { Stages = [new JourneyStage("b", "Brumelac", minutes, terrain)] };

    [Fact]
    public void TheTables_AreValid_AndEveryTerrainButTownsHasOne()
    {
        var tables = TravelEncounters.Tables;
        foreach (var terrain in Rules.Terrains.Where(t => t.Id != "urban"))
            Assert.NotNull(tables.Find(terrain.Id));
        Assert.Null(tables.Find("urban"));
    }

    [Fact]
    public void AStage_IsRolledOncePerFourHours_NothingMostOfTheTime()
    {
        // Eight hours of road: two rolls of the d20, both quiet.
        var random = new ScriptedRandomSource(3, 16);
        Assert.Empty(TravelEncounters.Draw(Road("road", 8 * 60), [1], random));
        Assert.Equal(2, random.Consumed);
        // A land without table, or no land at all: nothing is rolled.
        Assert.Empty(TravelEncounters.Draw(Road("urban", 8 * 60), [1], new ScriptedRandomSource()));
        Assert.Empty(TravelEncounters.Draw(new Journey(TravelPace.Normal, [60], 60, []) { Stages = [new JourneyStage("b", "B", 60, null)] }, [1], new ScriptedRandomSource()));
    }

    [Fact]
    public void ASight_IsToldToTheGm_AndTheJourneyGoesOn()
    {
        // 17 on the road table: a sight (first line of the weighted sub-table), then a quiet second roll.
        var events = TravelEncounters.Draw(Road("road", 8 * 60), [1], new ScriptedRandomSource(17, 1, 2));
        var sight = Assert.Single(events);
        Assert.Empty(sight.Encounter);
        Assert.StartsWith("un colporteur et sa mule", sight.Description.French);
    }

    [Fact]
    public void AnEncounter_IsCutDownToThePartysBudget_AndStopsTheRolls()
    {
        // 19: foes; 1: bandits (1d4+1, rolled 4 → 5 bandits = 125 XP); a level 1 character's Moderate budget is 75 XP: 3 bandits.
        var random = new ScriptedRandomSource(19, 1, 4);
        var encounter = Assert.Single(TravelEncounters.Draw(Road("road", 8 * 60), [1], random));
        var action = Assert.Single(encounter.Encounter);
        Assert.Equal(Srd521GameRules.StartCombat, action.Type);
        Assert.Equal(3, action.GetInt("count"));
        Assert.Contains("Bandit ×3", encounter.Description.French);
        Assert.Equal(3, random.Consumed);

        // A level 5 party of two faces them all.
        var all = Assert.Single(TravelEncounters.Draw(Road("road", 8 * 60), [5, 5], new ScriptedRandomSource(19, 1, 4)));
        Assert.Equal(5, Assert.Single(all.Encounter).GetInt("count"));
    }

    [Fact]
    public void FoesTooStrongEvenAlone_OnlyLeaveTheirTracks()
    {
        // Forest, 17: foes; 10 of 10: the owlbear (700 XP) against a level 1 character (High budget 100 XP).
        var tracks = Assert.Single(TravelEncounters.Draw(Road("forest", 60), [1], new ScriptedRandomSource(17, 10)));
        Assert.Empty(tracks.Encounter);
        Assert.StartsWith("les traces de : un hibours", tracks.Description.French);
    }

    [Fact]
    public void TheSky_IsBrightByDay_DimAtDawnAndDusk_DarkAtNight()
    {
        Assert.Equal(LightLevel.Bright, Rules.AmbientLight(8 * 60));
        Assert.Equal(LightLevel.Dim, Rules.AmbientLight(20 * 60 + 30));
        Assert.Equal(LightLevel.Darkness, Rules.AmbientLight(23 * 60));
        Assert.Equal(LightLevel.Darkness, Rules.AmbientLight(GameTime.MinutesPerDay + 2 * 60));
        Assert.Equal(LightLevel.Dim, Rules.AmbientLight(GameTime.MinutesPerDay + 5 * 60 + 30));
    }

    private static string Gm(string narration, params object[] actions) => JsonSerializer.Serialize(new { narration, actions });

    /// <summary>A game where Thorin stands in a hamlet, three days of forest away from a tower through a ford.</summary>
    private static async Task<GameEngine> ForestGameAsync(ulong seed)
    {
        var session = GameSession.Create("g", "G", Rules, Rules.CreateCharacter(FightTests.Thorin()), Language.French, seed);
        var engine = new GameEngine(session, Rules, new ScriptedProvider(
        [
            Gm("Le hameau.", new { type = "change_location", location = "Moulinet", description = "Un hameau.", light = "inchangée" },
                new { type = "create_location", name = "Le gué", description = "Un gué.", inside = "", near = "Moulinet", travel = "deux jours de marche" },
                new { type = "create_location", name = "La tour", description = "Une tour.", inside = "", near = "Le gué", travel = "une journée de marche" }),
            Gm("Vous partez.", new { type = "travel", to = "La tour", pace = "allure normale" }),
        ]), options: new GameEngineOptions { NarrateEncounterHighlights = false });
        await engine.StartAsync();
        foreach (var place in session.World.Locations)
            place.Terrain = "forest";
        return engine;
    }

    [Fact]
    public async Task AnEncounterOnTheWay_StopsTheJourneyAtItsStage_AndTheFightStarts()
    {
        bool stopped = false, arrived = false;
        for (ulong seed = 1; seed <= 80 && !(stopped && arrived); seed++)
        {
            var engine = await ForestGameAsync(seed);
            var outcome = await engine.PlayAsync("Je pars pour la tour.");
            var notes = string.Join("\n", outcome.Outputs.Select(o => o.Text.French));
            var here = engine.Session.World.CurrentLocation!.Name;
            if (!outcome.InEncounter)
            {
                arrived = true;
                Assert.Equal("La tour", here);
                Assert.DoesNotContain("Le voyage s'arrête ici", notes);
                continue;
            }
            Assert.Contains("rencontre : ", notes);
            Assert.Single(engine.Session.Log.OfType<TravelEventHappened>(), e => e.Encounter);
            if (here == "La tour")
                continue;
            stopped = true;
            Assert.Equal("Le gué", here);
            Assert.Contains("Le voyage s'arrête ici, avant La tour", notes);
            // Two days to the ford: the journey counted is the one made.
            Assert.Contains("Voyage, allure normale : 1 jour et 8 h (16 h de route, 1 nuit(s) en chemin).", notes);
        }
        Assert.True(stopped, "no seed stopped the journey at the ford");
        Assert.True(arrived, "no seed let the journey through");
    }

    [Fact]
    public async Task APlaceTheGmCreates_TakesTheTerrainItNames()
    {
        var actions = WorldActions.Definitions(Language.French, Rules.TravelPaces, Rules.Terrains);
        Assert.Contains(actions.Single(a => a.Type == WorldActions.ChangeLocation).Parameters, p => p.Name == WorldActions.TerrainParameter);
        Assert.Contains(actions.Single(a => a.Type == WorldActions.CreateLocation).Parameters, p => p.Name == WorldActions.TerrainParameter);
        Assert.DoesNotContain(WorldActions.Definitions(Language.French).Single(a => a.Type == WorldActions.ChangeLocation).Parameters,
            p => p.Name == WorldActions.TerrainParameter);

        var session = GameSession.Create("g", "G", Rules, Rules.CreateCharacter(FightTests.Thorin()), Language.French, 1);
        var engine = new GameEngine(session, Rules, new ScriptedProvider(
        [
            Gm("La clairière.", new { type = "change_location", location = "Clairière", description = "Une clairière.", light = "inchangée", terrain = "forêt" },
                new { type = "create_location", name = "La grotte", description = "Une grotte.", inside = "", near = "Clairière", travel = "une heure", terrain = "underground" },
                new { type = "create_location", name = "L'auberge", description = "Une auberge.", inside = "", near = "Clairière", travel = "une heure", terrain = "aucun" }),
            Gm("Un lieu.", new { type = "change_location", location = "Le marécage", description = "Un marais.", light = "inchangée", terrain = "volcan" }),
            Gm("Un lieu.", new { type = "change_location", location = "Le marécage", description = "Un marais.", light = "inchangée", terrain = "marais" }),
        ]));
        await engine.StartAsync();
        Assert.Equal("forest", session.World.FindLocation("Clairière")!.Terrain);
        Assert.Equal("underground", session.World.FindLocation("La grotte")!.Terrain);
        Assert.Null(session.World.FindLocation("L'auberge")!.Terrain);

        // An unknown terrain is sent back with the list.
        await engine.PlayAsync("Je vais au marais.");
        Assert.Equal("swamp", session.World.FindLocation("Le marécage")!.Terrain);
        var rejected = Assert.Single(session.Log.OfType<GmAnswerRejected>());
        Assert.Contains("milieu inconnu « volcan »", string.Join("\n", rejected.Errors));
        // The way there crosses the land of the place reached.
        Assert.Equal("swamp", session.World.TerrainBetween(session.World.FindLocation("Clairière")!, session.World.FindLocation("Le marécage")!));
    }

    [Fact]
    public async Task UnderTheSky_NightFalls_AndTheCharacterIsTold()
    {
        var session = GameSession.Create("g", "G", Rules, Rules.CreateCharacter(FightTests.Thorin()), Language.French, 1);
        var engine = new GameEngine(session, Rules, new ScriptedProvider(
        [
            Gm("La clairière.", new { type = "change_location", location = "Clairière", description = "Une clairière.", light = "inchangée" }),
            Gm("Le jour passe.", new { type = "end_scene", title = "L'attente", duration = "13 heures" }), "Résumé.",
        ]));
        await engine.StartAsync();
        session.World.CurrentLocation!.Terrain = "forest";
        Assert.Equal(LightLevel.Bright, engine.CurrentLight);

        // 8 am + 13 hours: 9 pm, night.
        var outcome = await engine.PlayAsync("J'attends la nuit.");
        Assert.Equal(LightLevel.Darkness, engine.CurrentLight);
        Assert.Contains(outcome.Outputs, o => o.Text.French.StartsWith("La nuit est tombée (ténèbres).", StringComparison.Ordinal));
        // A place without terrain (indoors) keeps its own light.
        session.World.CurrentLocation!.Terrain = null;
        Assert.Equal(LightLevel.Bright, engine.CurrentLight);
    }
}
