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

    /// <summary>A lone level 1 watcher of Passive Perception <paramref name="passive"/> whose group Stealth gives <paramref name="sneaks"/>.</summary>
    private static TravelParty Watcher(int passive, bool sneaks, List<(int Dc, RollMode Mode)>? asked = null) =>
        new([1], passive, (dc, mode, _) =>
        {
            asked?.Add((dc, mode));
            return (sneaks, LocalizedText.Invariant(sneaks ? "réussite" : "échec"));
        });

    [Fact]
    public void FoesBeatingThePartysWatch_AmbushIt_TheCharacterSurprised()
    {
        // 19: foes; 1: bandits, 4 → 5 cut down to 3; the foes' Stealth: 20 + their modifier, beyond a Passive Perception of 10.
        var ambush = Assert.Single(TravelEncounters.Draw(Road("road", 8 * 60), Watcher(10, true), new ScriptedRandomSource(19, 1, 4, 20)));
        Assert.True(ambush.Halts);
        Assert.StartsWith("embuscade : ", ambush.Description.French);
        Assert.Contains("le groupe est surpris", ambush.Description.French);
        Assert.All(ambush.Encounter, a => Assert.Equal("personnage surpris", a.GetString("surprise")));
    }

    [Fact]
    public void FoesSeenFirst_Unseen_StopTheJourney_ThePlayerChoosesToSlipPastOrStrikeFirst()
    {
        // The foes roll 1: seen first. The party is unseen (group Stealth); the road's distance, 6d6 × 10: 6 → 60 feet, far.
        var asked = new List<(int Dc, RollMode Mode)>();
        var events = TravelEncounters.Draw(Road("road", 8 * 60), Watcher(10, true, asked), new ScriptedRandomSource(19, 1, 4, 1, 1, 1, 1, 1, 1, 1));
        var spotted = Assert.Single(events);
        Assert.True(spotted.Halts);
        Assert.Empty(spotted.Encounter);
        Assert.StartsWith("adversaires repérés : ", spotted.Description.French);
        Assert.Contains("sans être vu", spotted.Description.French);
        Assert.Contains("passer son chemin", spotted.Description.French);
        Assert.Contains("surprise « adversaires surpris », distance « loin »", spotted.Description.French);
        Assert.Contains("surprise \"enemies surprised\"", spotted.Description.English);
        // A normal pace: Disadvantage on Stealth, against the bandits' best Passive Perception.
        var bandit = Rpg.Systems.Srd521.Content.ContentLoader.LoadSrd().Monsters["bandit"];
        Assert.Equal((10 + bandit.SkillModifier(Rpg.Systems.Srd521.Abilities.Skill.Perception), RollMode.Disadvantage), Assert.Single(asked));
    }

    [Fact]
    public void FoesWhoTalk_StopAtADistance_WhenEachSideHasSeenTheOther()
    {
        // Then the road's encounter distance, 6d6 × 10 feet: 7 → 70 feet (21 m), far.
        var parley = Assert.Single(TravelEncounters.Draw(Road("road", 8 * 60), Watcher(10, false), new ScriptedRandomSource(19, 1, 4, 1, 1, 1, 1, 1, 1, 2)));
        Assert.True(parley.Halts);
        Assert.Empty(parley.Encounter);
        Assert.Contains("chaque camp a vu l'autre à 21 m", parley.Description.French);
        Assert.Contains("Ils s'arrêtent à distance", parley.Description.French);
        Assert.Contains("distance « loin »", parley.Description.French);
        Assert.Contains("70 ft. away", parley.Description.English);
        Assert.Contains("Bandit ×3", parley.Description.French);
    }

    [Fact]
    public void TheEncounterDistance_FollowsTheLand()
    {
        // Underground and towns: 2d6 × 10 feet; 2 → 20 feet, near. A mountain: 4d10.
        Assert.Equal(20, TravelEncounters.EncounterFeet("underground", new ScriptedRandomSource(1, 1)));
        Assert.Equal(400, TravelEncounters.EncounterFeet("mountain", new ScriptedRandomSource(10, 10, 10, 10)));
        Assert.Equal(Rpg.Systems.Srd521.Combat.CombatRange.Melee, Rpg.Systems.Srd521.Combat.CombatRanges.Of(5));
        Assert.Equal(Rpg.Systems.Srd521.Combat.CombatRange.Near, Rpg.Systems.Srd521.Combat.CombatRanges.Of(20));
        Assert.Equal(Rpg.Systems.Srd521.Combat.CombatRange.Far, Rpg.Systems.Srd521.Combat.CombatRanges.Of(70));
    }

    [Fact]
    public void TheLand_SetsTheFastestPace_AStageGoesNoFaster()
    {
        var paces = Rules.TravelPaces.ToDictionary(p => p.Id);
        var lands = Rules.Terrains.ToDictionary(t => t.Id);
        Assert.Equal("slow", lands["swamp"].MaxPace);
        Assert.Equal("fast", lands["road"].MaxPace);
        Assert.Equal("normal", lands["forest"].MaxPace);
        Assert.Contains("DD d’alimentation 10", lands["swamp"].Guidance.French);
        Assert.Contains("Navigation DC 15", lands["forest"].Guidance.English);

        // Fast: 3 hours of road at a fast pace, then 2 hours of marsh at a slow one (the land allows no faster).
        var road = new Location { Id = "a", Name = "Gué", Description = "" };
        var marsh = new Location { Id = "b", Name = "Tourbière", Description = "" };
        var journey = Journey.Plan([(road, "4 heures"), (marsh, "2 heures")], paces["fast"], ["road", "swamp"], Rules.Terrains, Rules.TravelPaces);
        Assert.Equal([3 * 60, 3 * 60], journey.Stages.Select(s => s.Minutes));
        Assert.Equal("fast", journey.PaceOf(journey.Stages[0]).Id);
        Assert.Equal("slow", journey.PaceOf(journey.Stages[1]).Id);
        Assert.Contains("Le terrain impose l'allure lente jusqu'à : Tourbière.", journey.Describe().French);
        // A slow pace stays slow on a road.
        Assert.Equal("slow", Journey.Plan([(road, "4 heures")], paces["slow"], ["road"], Rules.Terrains, Rules.TravelPaces).Stages[0].Pace!.Id);
    }

    [Fact]
    public void ThePace_ChangesTheWatchAndTheStealth()
    {
        var paces = Rules.TravelPaces.ToDictionary(p => p.Id);
        Assert.Equal(15, TravelEncounters.PassiveAt(10, paces["slow"]));
        Assert.Equal(5, TravelEncounters.PassiveAt(10, paces["fast"]));
        Assert.Equal(10, TravelEncounters.PassiveAt(10, paces["normal"]));
        Assert.Equal(RollMode.Normal, TravelEncounters.StealthMode(paces["slow"]));
        Assert.Equal(RollMode.Disadvantage, TravelEncounters.StealthMode(paces["forced"]));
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
            if (!outcome.InEncounter && notes.Contains("Ils s'arrêtent à distance", StringComparison.Ordinal))
            {
                // Creatures that talk stop: the journey halts there without a fight.
                Assert.DoesNotContain(engine.Session.Log.OfType<TravelEventHappened>(), e => e.Encounter);
                continue;
            }
            if (!outcome.InEncounter)
            {
                arrived = true;
                Assert.Equal("La tour", here);
                Assert.DoesNotContain("Le voyage s'arrête ici", notes);
                continue;
            }
            Assert.Matches("(rencontre|embuscade) : ", notes);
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
        var provider = new ScriptedProvider(
        [
            Gm("La clairière.", new { type = "change_location", location = "Clairière", description = "Une clairière.", light = "inchangée", terrain = "forêt" },
                new { type = "create_location", name = "La grotte", description = "Une grotte.", inside = "", near = "Clairière", travel = "une heure", terrain = "underground" },
                new { type = "create_location", name = "L'auberge", description = "Une auberge.", inside = "", near = "Clairière", travel = "une heure", terrain = "aucun" }),
            Gm("Un lieu.", new { type = "change_location", location = "Le marécage", description = "Un marais.", light = "inchangée", terrain = "volcan" }),
            Gm("Un lieu.", new { type = "change_location", location = "Le marécage", description = "Un marais.", light = "inchangée", terrain = "marais" }),
        ]);
        var engine = new GameEngine(session, Rules, provider);
        await engine.StartAsync();
        Assert.Equal("forest", session.World.FindLocation("Clairière")!.Terrain);
        Assert.Equal("underground", session.World.FindLocation("La grotte")!.Terrain);
        Assert.Null(session.World.FindLocation("L'auberge")!.Terrain);

        // An unknown terrain is sent back with the list.
        await engine.PlayAsync("Je vais au marais.");
        // The GM is told the land where the character stands and what it asks (SRD "Travel Terrain").
        Assert.Contains("Milieu : forêt — allure maximale normale ; DD d’alimentation 10, DD d’orientation 15",
            string.Join("\n", provider.Requests[1].Messages.Select(m => m.Content)));
        Assert.Equal("swamp", session.World.FindLocation("Le marécage")!.Terrain);
        var rejected = Assert.Single(session.Log.OfType<GmAnswerRejected>());
        Assert.Contains("milieu inconnu « volcan »", string.Join("\n", rejected.Errors));
        // The way there crosses the land of the place reached.
        Assert.Equal("swamp", session.World.TerrainBetween(session.World.FindLocation("Clairière")!, session.World.FindLocation("Le marécage")!));
    }

    [Fact]
    public async Task AWayTheGmLinks_TakesTheTerrainItNames()
    {
        Assert.Contains(WorldActions.Definitions(Language.French, Rules.TravelPaces, Rules.Terrains).Single(a => a.Type == WorldActions.LinkLocations).Parameters,
            p => p.Name == WorldActions.TerrainParameter);

        var session = GameSession.Create("g", "G", Rules, Rules.CreateCharacter(FightTests.Thorin()), Language.French, 1);
        var engine = new GameEngine(session, Rules, new ScriptedProvider(
        [
            Gm("Le village.", new { type = "change_location", location = "Moulinet", description = "Un village.", light = "inchangée", terrain = "aucun" },
                new { type = "create_location", name = "Le col", description = "Un col.", inside = "", near = "", travel = "", terrain = "montagne" },
                new { type = "link_locations", from = "Moulinet", to = "Le col", travel = "une journée de marche", terrain = "forêt" }),
            Gm("Un chemin.", new { type = "link_locations", from = "Le col", to = "Moulinet", travel = "", terrain = "volcan" }),
            Gm("Un chemin.", new { type = "link_locations", from = "Le col", to = "Moulinet", travel = "", terrain = "collines" }),
        ]));
        await engine.StartAsync();
        var world = session.World;
        var (village, pass) = (world.FindLocation("Moulinet")!, world.FindLocation("Le col")!);
        Assert.Equal("forest", world.TerrainBetween(village, pass));
        Assert.Equal("forest", world.TerrainBetween(pass, village));

        // An unknown terrain is sent back; a link named again keeps its travel and takes the new terrain.
        await engine.PlayAsync("Je regarde le chemin.");
        Assert.Contains("milieu inconnu « volcan »", string.Join("\n", Assert.Single(session.Log.OfType<GmAnswerRejected>()).Errors));
        Assert.Equal("hill", world.TerrainBetween(village, pass));
        Assert.Equal("une journée de marche", Assert.Single(village.Links).Travel);
    }

    [Fact]
    public async Task AChangeOfPlace_WithNoKnownWay_IsCountedAsAJourney()
    {
        var session = GameSession.Create("g", "G", Rules, Rules.CreateCharacter(FightTests.Thorin()), Language.French, 1);
        var engine = new GameEngine(session, Rules, new ScriptedProvider(
        [
            Gm("Le village.", new { type = "change_location", location = "Moulinet", description = "Un village.", light = "inchangée", terrain = "aucun", travel = "" }),
            Gm("Vous partez.", new { type = "change_location", location = "La capitale", description = "Une cité.", light = "inchangée", terrain = "aucun", travel = "deux jours de marche" }),
            Gm("Vous revenez.", new { type = "change_location", location = "Moulinet", description = "", light = "inchangée", terrain = "aucun", travel = "trois jours" }),
        ]));
        await engine.StartAsync();
        long start = session.Story.Time;

        // Two days of walking: 16 hours on the road, a night on the way.
        var outcome = await engine.PlayAsync("Je pars pour la capitale.");
        var notes = string.Join("\n", outcome.Outputs.Select(o => o.Text.French));
        Assert.Contains("Voyage, allure normale : 1 jour et 8 h (16 h de route, 1 nuit(s) en chemin).", notes);
        Assert.Equal(start + GameTime.MinutesPerDay + 8 * 60, session.Story.Time);
        var village = session.World.FindLocation("Moulinet")!;
        Assert.Equal("deux jours de marche", Assert.Single(village.Links).Travel);

        // Back along the known way: change_location counts nothing more (travel is the action for it).
        long before = session.Story.Time;
        outcome = await engine.PlayAsync("Je rentre.");
        Assert.DoesNotContain(outcome.Outputs, o => o.Text.French.StartsWith("Voyage", StringComparison.Ordinal));
        Assert.Equal(before, session.Story.Time);
        Assert.Empty(session.World.FindLocation("La capitale")!.Links);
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

    [Fact]
    public async Task UnderTheSky_ByDay_TheFightIsInSunlight()
    {
        var session = GameSession.Create("g", "G", Rules, Rules.CreateCharacter(FightTests.Thorin()), Language.French, 1);
        var engine = new GameEngine(session, Rules, new ScriptedProvider(
        [
            Gm("La clairière.", new { type = "change_location", location = "Clairière", description = "Une clairière.", light = "inchangée" }),
            Gm("Une heure passe.", new { type = "end_scene", title = "L'attente", duration = "1 heure" }), "Résumé.",
            Gm("Des kobolds !", new { type = "start_combat", monster = "Combattant kobold", count = 1, distance = "proche" }),
            Gm("Le kobold cligne des yeux au soleil."),
        ]));
        await engine.StartAsync();
        session.World.CurrentLocation!.Terrain = "forest";
        await engine.PlayAsync("J'attends.");
        await engine.PlayAsync("J'avance.");
        var fight = Assert.IsType<Srd521Encounter>(engine.Encounter).Fight;
        Assert.True(fight.Sunlight);
        Assert.Contains(fight.Log, e => e.Text.French.StartsWith("Lumière du soleil : Combattant kobold subit le Désavantage", StringComparison.Ordinal));
    }

    /// <summary>A story opening at twilight begins in it, not in full daylight nor in the dark.</summary>
    [Theory]
    [InlineData("dawn")]
    [InlineData("dusk")]
    [InlineData("nightfall")]
    public void TheTwilightMomentsOfAnOpening_AreInDimLight(string moment) =>
        Assert.Equal(Rpg.Game.World.LightLevel.Dim, Rules.AmbientLight(Rpg.Game.GameMaster.OpeningConditions.Time(moment, Language.English)!.Value));
}
