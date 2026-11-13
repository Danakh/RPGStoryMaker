using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Tests.Combat;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>
/// Journeys, continued: finding the way and foraging played by the engine, the watch by night, a light that gives the party
/// away, mounts at a gallop, vessels sailing day and night, rations and malnutrition.
/// </summary>
public class TravelSurvivalTests
{
    private static readonly Srd521GameRules Rules = Srd521GameRules.Instance;
    private static readonly Dictionary<string, TravelPace> Paces = Rules.TravelPaces.ToDictionary(p => p.Id);

    private static Srd521PlayerCharacter Character(CharacterSheet sheet) => (Srd521PlayerCharacter)Rules.CreateCharacter(sheet);

    private static Location Place(string id, string name, bool visited = false) => new() { Id = id, Name = name, Description = "", Visited = visited };

    private static Journey Stage(string terrain, int minutes, TravelPace? pace = null, bool known = false, long? departure = null) =>
        new(pace ?? TravelPace.Normal, [minutes], minutes, []) { Stages = [new JourneyStage("b", "Brumelac", minutes, terrain) { Known = known }], Departure = departure };

    private static TravelParty Party(int passive = 10, bool sneaks = true, Func<int, RollMode, (bool, LocalizedText)>? survival = null,
        Func<LightLevel, int>? watch = null, bool lit = false, List<int>? sneakAsked = null) =>
        new([1], passive, (dc, _, _) =>
        {
            sneakAsked?.Add(dc);
            return (sneaks, LocalizedText.Invariant("discrétion"));
        })
        {
            Survival = survival is null ? null : (dc, mode, _) => survival(dc, mode),
            WatchIn = watch,
            Lit = lit,
        };

    [Fact]
    public void ThePartyLosesItsWay_ToAPlaceNeverVisited_AndTheStageTakesLonger()
    {
        var asked = new List<(int Dc, RollMode Mode)>();
        (bool, LocalizedText) Fails(int dc, RollMode mode)
        {
            asked.Add((dc, mode));
            return (false, LocalizedText.Invariant("Survie 7"));
        }
        // Forest: Navigation DC 15; a fast pace gives Disadvantage. Then two quiet rolls of the forest table.
        var events = TravelEncounters.Draw(Stage("forest", 8 * 60, Paces["fast"]), Party(survival: Fails), new ScriptedRandomSource(3, 3));
        var lost = Assert.Single(events);
        Assert.Equal(4 * 60, lost.Delay);
        Assert.False(lost.Halts);
        Assert.StartsWith("le groupe s'égare", lost.Description.French);
        Assert.Contains("orientation DD 15 : Survie 7", lost.Description.French);
        Assert.Equal((15, RollMode.Disadvantage), Assert.Single(asked));

        // A place already visited, a road, a settlement: nobody gets lost.
        asked.Clear();
        Assert.Empty(TravelEncounters.Draw(Stage("forest", 8 * 60, known: true), Party(survival: Fails), new ScriptedRandomSource(3, 3)));
        Assert.Empty(TravelEncounters.Draw(Stage("road", 8 * 60), Party(survival: Fails), new ScriptedRandomSource(3, 3)));
        Assert.Empty(TravelEncounters.Draw(Stage("urban", 8 * 60), Party(survival: Fails), new ScriptedRandomSource()));
        Assert.Empty(asked);

        // The delay lengthens the stage.
        var journey = Stage("forest", 6 * 60).Delayed(0, 3 * 60);
        Assert.Equal(9 * 60, journey.Stages[0].Minutes);
        Assert.Equal([8 * 60, 60], journey.Days);
    }

    [Fact]
    public void ByNight_TheWatchSeesLess_AndFoesAmbushIt()
    {
        // Road, 19: foes; bandits 4 → 3; their Stealth roll 10. By day the party's watch of 30 sees them coming.
        static int Watch(LightLevel light) => light == LightLevel.Darkness ? 0 : 30;
        var day = TravelEncounters.Draw(Stage("road", 8 * 60, departure: 8 * 60), Party(watch: Watch), new ScriptedRandomSource(19, 1, 4, 10, 1, 1, 1, 1, 1, 1));
        Assert.StartsWith("adversaires repérés", Assert.Single(day).Description.French);

        // Leaving at 11 pm: the encounter comes in the dark.
        var night = Assert.Single(TravelEncounters.Draw(Stage("road", 8 * 60, departure: 23 * 60), Party(watch: Watch), new ScriptedRandomSource(19, 1, 4, 10)));
        Assert.StartsWith("embuscade : ", night.Description.French);
        Assert.Contains("ténèbres", night.Description.French);
    }

    [Fact]
    public void ALightCarriedInTheDark_GivesThePartyAway()
    {
        var asked = new List<int>();
        var met = Assert.Single(TravelEncounters.Draw(Stage("road", 8 * 60, departure: 23 * 60), Party(passive: 30, lit: true, sneakAsked: asked),
            new ScriptedRandomSource(19, 1, 4, 1, 1, 1, 1, 1, 1, 2)));
        Assert.Empty(asked);
        Assert.Contains("leur lumière les trahit de loin", met.Description.French);
        Assert.Contains("Ils s'arrêtent à distance", met.Description.French);
    }

    [Fact]
    public void Mounts_CoverTwiceTheRoad_TheFirstHourOfEachDay()
    {
        var road = Place("a", "Gué");
        var mounted = Paces["normal"] with { GallopMinutes = 60 };
        // 9 hours of road: the first hour covers two, the day holds the rest.
        var journey = Journey.Plan([(road, "9 heures")], mounted, ["road"], Rules.Terrains, Rules.TravelPaces);
        Assert.Equal([8 * 60], journey.Days);
        Assert.Equal(8 * 60, journey.Elapsed);
        Assert.Contains("Montures au galop", journey.Describe().French);
        // Two hours of road: one at a gallop.
        Assert.Equal(60, Journey.Plan([(road, "2 heures")], mounted, ["road"], Rules.Terrains, Rules.TravelPaces).Elapsed);

        // The party rides when every member owns a mount they can ride.
        var thorin = Character(FightTests.Thorin() with { Inventory = [.. FightTests.Thorin().Inventory, new InventoryEntry("riding-horse", 1)] });
        var ridden = thorin.Group.Ride(Paces["normal"]);
        Assert.Equal(60, ridden.GallopMinutes);
        Assert.Equal("allure normale sur des montures", ridden.Name.French);
        Assert.Equal(0, thorin.Group.Ride(Paces["forced"]).GallopMinutes);
        Assert.Equal(0, Character(FightTests.Thorin()).Group.Ride(Paces["normal"]).GallopMinutes);
        // A Mastiff carries only a Small rider.
        var onADog = Character(FightTests.Thorin() with { Inventory = [.. FightTests.Thorin().Inventory, new InventoryEntry("mastiff", 1)] });
        Assert.Equal(0, onADog.Group.Ride(Paces["normal"]).GallopMinutes);
    }

    [Fact]
    public void AVessel_SailsDayAndNight_WithoutAPace()
    {
        var port = Place("p", "Port-Sel");
        var town = Place("t", "Bourg");
        var water = Rules.Terrains.Single(t => t.Id == "water");
        Assert.True(water.Aboard);
        Assert.Null(water.MaxPace);
        Assert.Contains("à bord d’un bateau", water.Guidance.French);

        // Four hours of road, two days of sailing (whole days), four hours of road: the pace changes only the road.
        var journey = Journey.Plan([(port, "4 heures"), (town, "deux jours"), (Place("c", "Cap"), "4 heures")], Paces["slow"], ["road", "water", "road"],
            Rules.Terrains, Rules.TravelPaces);
        Assert.Equal(2 * GameTime.MinutesPerDay, journey.Stages[1].Minutes);
        Assert.True(journey.Stages[1].Aboard);
        Assert.Equal([6 * 60, 6 * 60], journey.Days);
        Assert.Equal(6 * 60 + 2 * GameTime.MinutesPerDay + 6 * 60, journey.Elapsed);
        Assert.Equal(2, journey.Nights);
        Assert.Contains("2 jours à bord", journey.Describe().French);
        Assert.Equal(6 * 60, journey.Stages[1].Start);
    }

    private static int Rations(CharacterSheet sheet) => sheet.Inventory.Where(e => e.ItemId == "rations").Sum(e => e.Quantity);

    private static CharacterSheet WithRations(CharacterSheet sheet, int rations) =>
        sheet with { Inventory = [.. sheet.Inventory.Where(e => e.ItemId != "rations"), .. rations > 0 ? new[] { new InventoryEntry("rations", rations) } : []] };

    [Fact]
    public void EachNightOnTheWay_ThePartyForages_OrEatsItsRations()
    {
        var forest = Place("f", "Sylve");
        var journey = Journey.Plan([(forest, "deux jours de marche")], Paces["normal"], ["forest"], Rules.Terrains, Rules.TravelPaces);
        Assert.Equal(1, journey.Nights);

        // The foraging check fails (1): a Ration is eaten.
        var thorin = Character(WithRations(FightTests.Thorin(), 3));
        var text = thorin.Group.Travel(journey, new ScriptedRandomSource(1)).French;
        Assert.Equal(2, Rations(thorin.Sheet));
        Assert.Contains("1 ration(s) mangée(s), 2 restante(s).", text);

        // It succeeds (20): the party lives off the land.
        var fed = Character(WithRations(FightTests.Thorin(), 3));
        text = fed.Group.Travel(journey, new ScriptedRandomSource(20)).French;
        Assert.Equal(3, Rations(fed.Sheet));
        Assert.Contains("Le groupe vit de ce qu'il trouve en chemin (alimentation DD 10 : ", text);
    }

    [Fact]
    public void FiveDaysWithoutFood_GiveExhaustion_ThatTheNightDoesNotRemove()
    {
        // A fast pace on a road: no foraging. No Rations left, four days already without food.
        var road = Journey.Plan([(Place("r", "Route"), "deux jours de marche")], Paces["fast"], ["road"], Rules.Terrains, Rules.TravelPaces);
        var thorin = Character(WithRations(FightTests.Thorin(), 0) with { DaysWithoutFood = 4, ExhaustionLevel = 1 });
        var text = thorin.Group.Travel(road, new ScriptedRandomSource()).French;
        Assert.Contains("Sans rien à manger : Thorin.", text);
        Assert.Contains("n'a rien mangé depuis 5 jours (malnutrition)", text);
        Assert.Equal(5, thorin.Sheet.DaysWithoutFood);
        Assert.Equal(2, thorin.Sheet.ExhaustionLevel);

        // Eating again resets the count.
        var eats = Character(WithRations(FightTests.Thorin(), 1) with { DaysWithoutFood = 4 });
        eats.Group.Travel(road, new ScriptedRandomSource());
        Assert.Equal(0, eats.Sheet.DaysWithoutFood);
        Assert.Equal(0, Rations(eats.Sheet));
    }

    [Fact]
    public void TheNewLands_HaveTheirLineOfTheTravelTerrainTable_AndATable()
    {
        var lands = Rules.Terrains.ToDictionary(t => t.Id);
        Assert.Equal("arctique", lands["arctic"].Name.French);
        Assert.Equal("voie d’eau", lands["water"].Name.French);
        Assert.Contains("DD d’alimentation 20, DD d’orientation 10", lands["desert"].Guidance.French);
        Assert.Contains("Search DC 10", lands["arctic"].Guidance.English);
        foreach (var id in new[] { "arctic", "desert", "water" })
            Assert.NotNull(TravelEncounters.Tables.Find(id));
    }

    private static string Gm(string narration, params object[] actions) => System.Text.Json.JsonSerializer.Serialize(new { narration, actions });

    [Fact]
    public async Task APartyThatLosesItsWay_ArrivesLater_AndSpendsTheNightOnTheWay()
    {
        bool seen = false;
        for (ulong seed = 1; seed <= 80 && !seen; seed++)
        {
            var session = Rpg.Game.GameSession.Create("g", "G", Rules, Rules.CreateCharacter(FightTests.Thorin()), Language.French, seed);
            var engine = new Rpg.Game.GameEngine(session, Rules, new Rpg.AI.ScriptedProvider(
            [
                Gm("Le hameau.", new { type = "change_location", location = "Moulinet", description = "Un hameau.", light = "inchangée" },
                    new { type = "create_location", name = "La tour", description = "Une tour.", inside = "", near = "Moulinet", travel = "une journée de marche" }),
                Gm("Vous partez.", new { type = "travel", to = "La tour", pace = "allure normale" }),
            ]), options: new Rpg.Game.GameEngineOptions { NarrateEncounterHighlights = false });
            await engine.StartAsync();
            foreach (var place in session.World.Locations)
                place.Terrain = "forest";
            long start = session.Story.Time;
            var outcome = await engine.PlayAsync("Je pars pour la tour.");
            var notes = string.Join("\n", outcome.Outputs.Select(o => o.Text.French));
            if (!notes.Contains("le groupe s'égare", StringComparison.Ordinal) || engine.Session.World.CurrentLocation!.Name != "La tour")
                continue;
            seen = true;
            // A day of walking (8 h) and half again: a night on the way, 4 hours more the next day.
            Assert.Contains("Voyage, allure normale : 1 jour et 4 h (12 h de route, 1 nuit(s) en chemin).", notes);
            Assert.Contains("Nuit 1 en chemin : ", notes);
            Assert.Equal(start + GameTime.MinutesPerDay + 4 * 60, session.Story.Time);
        }
        Assert.True(seen, "no seed lost the party");
    }

    [Fact]
    public void ThePlayersContent_ChoosesItsTerrains_FromTheSystemsList()
    {
        var schema = Rpg.Game.Settings.ContentAuthoring.Schema(Rpg.Game.Settings.ContentKind.World, Rules).ToJsonString();
        // A place's terrain and a link's terrain: two lists of the system's terrains (and nothing).
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(schema, "\"enum\":\\[\"road\",[^\\]]*\"water\",null\\]").Count);
    }
}
