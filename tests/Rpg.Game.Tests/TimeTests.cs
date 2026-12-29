using System.Text.Json;
using Rpg.AI;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>Game time: durations in words, journeys, and the clock moved by scenes, rests and travel.</summary>
public class TimeTests
{
    private static readonly FakeRules Rules = new() { WithTime = true };

    [Theory]
    [InlineData("deux heures de marche en montée", 120)]
    [InlineData("a two-hour uphill walk", 120)]
    [InlineData("une heure de marche hors du sentier", 60)]
    [InlineData("an hour's walk off the trail", 60)]
    [InlineData("une demi-journée de marche par la route du lac", 4 * 60)]
    [InlineData("half a day's walk south along the lake road", 4 * 60)]
    [InlineData("une journée de marche vers le sud", 8 * 60)]
    [InlineData("quelques minutes en barque ou à pied", 10)]
    [InlineData("deux heures par le sentier des Ronces, puis une crête rocheuse", 120)]
    [InlineData("un quart d'heure", 15)]
    [InlineData("trois quarts d'heure", 45)]
    [InlineData("une heure et demie", 90)]
    [InlineData("1h30", 90)]
    [InlineData("2 heures 30", 150)]
    [InlineData("30 minutes", 30)]
    [InlineData("deux jours à cheval", 16 * 60)]
    [InlineData("un jour et demi", 12 * 60)]
    public void Parse_ReadsDurationsInBothLanguages_ADayOfTravelBeingEightHours(string text, int minutes) =>
        Assert.Equal(minutes, GameTime.Parse(text, GameTime.TravelDayMinutes));

    [Theory]
    [InlineData("on le prend à la sortie nord du hameau")]
    [InlineData("")]
    [InlineData("un moment")]
    public void Parse_GivesNothing_WithoutAUnit(string text) => Assert.Null(GameTime.Parse(text));

    /// <summary>Slept by day, a night waits for the evening and ends at dawn; late at night or in the morning, it is the sleep alone.</summary>
    [Theory]
    [InlineData(12, 18)]
    [InlineData(18, 12)]
    [InlineData(22, 8)]
    [InlineData(23, 8)]
    [InlineData(2, 8)]
    [InlineData(6, 8)]
    [InlineData(10, 8)]
    public void ANight_EndsInTheMorning(int bedtime, int hours) =>
        Assert.Equal(hours * 60, GameTime.NightMinutes(3 * GameTime.MinutesPerDay + bedtime * 60, 8 * 60));

    [Fact]
    public void Parse_ACalendarDay_IsADay() => Assert.Equal(2 * 24 * 60, GameTime.Parse("2 jours"));

    [Fact]
    public void Describe_SaysTheDayAndTheTime()
    {
        Assert.Equal("jour 1, matin (vers 8 h)", GameTime.Describe(GameTime.StartMinutes).French);
        Assert.Equal("day 2, afternoon (around 2 pm)", GameTime.Describe(24 * 60 + 14 * 60 + 20).English);
        Assert.Equal("jour 3, nuit (vers 23 h)", GameTime.Describe(2 * 24 * 60 + 23 * 60).French);
        Assert.Equal("1 jour et 2 h 05", GameTime.Duration(24 * 60 + 125).French);
        Assert.Equal("45 min", GameTime.Duration(45).English);
    }

    private static Location Place(string name) => new() { Id = name.ToLowerInvariant(), Name = name, Description = "" };

    /// <summary>From an inn to its town, there is no time to speak of; a region is not such a place.</summary>
    [Fact]
    public void Journey_OutOfAPlaceIntoTheOneContainingIt_IsNotOfUnknownDuration()
    {
        var town = Place("Town");
        var inn = new Location { Id = "inn", Name = "Inn", Description = "", ParentId = town.Id };
        var region = new Location { Id = "region", Name = "Region", Description = "", Kind = Rpg.Game.Settings.LocationKind.Region };
        town.ParentId = region.Id;
        Assert.Empty(Journey.Plan([(town, ""), (Place("Mill"), "two hours")], TravelPace.Normal, from: inn).Unknown);
        Assert.Empty(Journey.Plan([(town, "two hours"), (inn, "")], TravelPace.Normal, from: Place("Mill")).Unknown);
        Assert.Equal(["Region"], Journey.Plan([(region, "")], TravelPace.Normal, from: town).Unknown);
        Assert.Equal(["Town"], Journey.Plan([(town, "")], TravelPace.Normal, from: Place("Mill")).Unknown);
    }

    [Fact]
    public void Parse_AFewSteps_IsAMinute()
    {
        Assert.Equal(1, GameTime.Parse("a few steps: through a cold black veil"));
        Assert.Equal(1, GameTime.Parse("quelques pas : on franchit un voile"));
        Assert.Null(GameTime.Parse("on ne sait pas"));
    }

    [Fact]
    public void Journey_SplitsTheTimeOnTheRoadIntoDays_AtThePace()
    {
        IReadOnlyList<(Location, string)> stages = [(Place("Moulin"), "une journée de marche"), (Place("Gué"), "deux heures"), (Place("Tour"), "par le sentier")];
        var normal = Journey.Plan(stages, TravelPace.Normal);
        Assert.Equal([8 * 60, 2 * 60], normal.Days);
        Assert.Equal(24 * 60 + 120, normal.Elapsed);
        Assert.Equal(1, normal.Nights);
        Assert.Equal(["Tour"], normal.Unknown);
        Assert.Equal("Voyage, allure normale : 1 jour et 2 h (10 h de route, 1 nuit(s) en chemin). Durée inconnue jusqu'à : Tour.", normal.Describe().French);

        var fast = Journey.Plan(stages, Rules.TravelPaces[1]);
        Assert.Equal([5 * 60], fast.Days);
        Assert.Equal(5 * 60, fast.Elapsed);
        Assert.Contains("Moins attentif.", fast.Describe().French);

        var forced = Journey.Plan(stages, new TravelPace("forced", new("marche forcée", "forced march"), 1, 12, LocalizedText.Empty));
        Assert.Equal([10 * 60], forced.Days);
    }

    private static string Gm(string narration, params object[] actions) => JsonSerializer.Serialize(new { narration, actions });

    private ScriptedProvider _provider = new([]);

    private GameEngine Engine(params string[] answers)
    {
        _provider = new ScriptedProvider(answers);
        return new(GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.French, seed: 7),
            Rules, _provider);
    }

    private static FakeCharacter.State Ana(GameEngine engine) => ((FakeCharacter)engine.Character).Current;

    private static string Opening(string startTime, string narration) =>
        JsonSerializer.Serialize(new Dictionary<string, object> { [OpeningConditions.TimeField] = startTime, ["narration"] = narration, ["actions"] = Array.Empty<object>() });

    [Fact]
    public async Task TheOpeningAnswer_SetsTheHourTheOpeningTextSays_OnceOnly()
    {
        var engine = Engine(
            Opening("tombée de la nuit", "Le tocsin sonne dans le crépuscule."),
            Opening("aube", "La nuit passe."));

        var outcome = await engine.StartAsync();

        // A new game: the hour is set on day 1, the opening scene starts then; the player is told, and the save reloads.
        Assert.Equal(20 * 60, engine.Session.Story.Time);
        Assert.Contains(outcome.Outputs, o => o.Text.French == "Moment : jour 1, soir (vers 20 h).");
        Assert.Equal(20 * 60, GameRepository.Deserialize(GameRepository.Serialize(engine.Session)).Story.Time);
        Assert.Equal(20 * 60, engine.Session.Story.CurrentScene.StartedAt);
        var opening = _provider.Requests[0];
        Assert.Contains($"\"{OpeningConditions.TimeField}\"", opening.JsonSchema!.Schema.GetRawText());
        Assert.Contains("Champ « start_time » (avant la narration) : le moment de la journée", opening.Messages[^1].Content);
        Assert.DoesNotContain("; le ciel, la lumière du jour et ce que font les gens suivent cette heure", opening.Messages[^1].Content);
        Assert.Contains("Moment : celui que dit le texte d'ouverture (champ « start_time »), sinon jour 1, matin (vers 8 h).", opening.Messages[0].Content);

        // The answers that follow are ordinary ones: no such field, and a value given anyway changes nothing.
        await engine.PlayAsync("J'attends.");
        Assert.DoesNotContain(OpeningConditions.TimeField, _provider.Requests[1].JsonSchema!.Schema.GetRawText());
        Assert.Contains("Moment : jour 1, soir (vers 20 h) ; le ciel", _provider.Requests[1].Messages[^1].Content);
        Assert.Equal(20 * 60, engine.Session.Story.Time);
    }

    [Fact]
    public async Task AnOpeningTextWithoutAnHour_KeepsTheEnginesHour()
    {
        var engine = Engine(Opening("non précisé", "Une auberge."));

        await engine.StartAsync();

        Assert.Equal(GameTime.StartMinutes, engine.Session.Story.Time);
    }

    [Theory]
    [InlineData(8 * 60, 2 * 60, true, 2 * 60)]
    [InlineData(8 * 60, 20 * 60, true, 20 * 60)]
    [InlineData(32 * 60, 20 * 60, false, 44 * 60)]
    [InlineData(32 * 60, 5 * 60 + 30, false, 48 * 60 + 5 * 60 + 30)]
    [InlineData(32 * 60, 8 * 60, false, 32 * 60)]
    public void StartTime_IsThatDayForANewGame_ElseTheNextSuchHour(long now, int minutes, bool newGame, long expected) =>
        Assert.Equal(expected, OpeningConditions.StartTime(now, minutes, newGame));

    [Fact]
    public void TimeChoices_AreNotStatedThenTheMoments_AndUnknownValuesSetNothing()
    {
        Assert.Equal("not stated", OpeningConditions.TimeChoices(Language.English)[0]);
        Assert.Equal(20 * 60, OpeningConditions.Time("Tombée de la nuit", Language.French));
        Assert.Equal(5 * 60 + 30, OpeningConditions.Time("dawn", Language.English));
        Assert.Equal(19 * 60 + 30, OpeningConditions.Time("dusk", Language.English));
        Assert.Null(OpeningConditions.Time("non précisé", Language.French));
        Assert.Null(OpeningConditions.Time("teatime", Language.English));
        Assert.Null(OpeningConditions.Time(null, Language.English));
    }

    [Fact]
    public async Task APeacefulAction_WithAHostileFoeHere_IsSentBackOnce_AndTheGmMayKeepIt()
    {
        var napping = Gm("Vous dormez.", new { type = "nap" });
        var engine = Engine(
            Gm("Une clairière.", new { type = "change_location", location = "Clairière", description = "Herbeuse.", light = "inchangée" },
                new { type = "create_npc", name = "Le loup", description = "Un loup gris.", attitude = "hostile" }),
            napping, napping, napping);
        await engine.StartAsync();
        // Hostile in attitude only: social, no net.
        await engine.PlayAsync("Je fais la sieste.");
        Assert.Empty(engine.Session.Log.OfType<GmAnswerRejected>());

        // A creature to fight: the nap is sent back once.
        engine.Session.World.FindNpc("Le loup")!.Creature = "wolf";
        await engine.PlayAsync("Je refais la sieste.");

        var rejected = Assert.Single(engine.Session.Log.OfType<GmAnswerRejected>());
        Assert.Equal([GmAnswerRejected.PeacefulNearFoe], rejected.Nets);
        Assert.Contains("nap ne se fait qu'au calme, or une menace peut être ici : Le loup", rejected.Errors.Single());
        // Sent back unchanged: accepted (the wolf may be asleep).
        Assert.Equal(GameTime.StartMinutes + 240, engine.Session.Story.Time);
    }

    [Fact]
    public async Task AScene_LastsWhatTheGmSays_ElseAnHour_AndAtLeastItsRests()
    {
        var engine = Engine(
            Gm("Une taverne.", new { type = "change_location", location = "Taverne", description = "Enfumée.", light = "inchangée" }),
            Gm("La soirée passe.", new { type = "end_scene", title = "La taverne", duration = "3 heures" }), "Résumé 1.",
            Gm("Vous repartez.", new { type = "end_scene", title = "Le départ", duration = "" }), "Résumé 2.",
            Gm("Vous dormez un peu.", new { type = "nap" }, new { type = "end_scene", title = "La sieste", duration = "" }), "Résumé 3.",
            Gm("Vous dormez, puis flânez.", new { type = "nap" }, new { type = "end_scene", title = "L'après-midi", duration = "4 heures" }), "Résumé 4.");
        await engine.StartAsync();
        Assert.Equal(GameTime.StartMinutes, engine.Session.Story.Time);

        await engine.PlayAsync("Je bois un verre.");
        Assert.Equal(GameTime.StartMinutes + 180, engine.Session.Story.Time);
        Assert.Equal(180, engine.Session.Story.Chapters[0].Scenes[0].Elapsed);
        Assert.Equal(GameTime.StartMinutes + 180, engine.Session.Story.CurrentScene.StartedAt);

        await engine.PlayAsync("Je pars.");
        Assert.Equal(GameTime.StartMinutes + 240, engine.Session.Story.Time);

        // The nap (2 hours) is longer than the hour of a scene without duration; counted at once, not as the end of the scene.
        await engine.PlayAsync("Je fais la sieste.");
        Assert.Equal(GameTime.StartMinutes + 360, engine.Session.Story.Time);
        Assert.Equal(180 + 60, Ana(engine).UncertainMinutes);

        // 4 hours said by the GM, 2 of them already counted by the nap.
        await engine.PlayAsync("Je refais la sieste, puis je me promène.");
        Assert.Equal(GameTime.StartMinutes + 600, engine.Session.Story.Time);
        Assert.Equal(600, Ana(engine).Minutes);
        Assert.Equal(180 + 60 + 120, Ana(engine).UncertainMinutes);
        // The GM sees the time in its prompt (before the last answer: 2 pm).
        Assert.Contains(_provider.Requests, r => r.Messages[0].Content.Contains("Moment : jour 1, après-midi (vers 14 h)."));
        // ... and again in the reminder of the last message, where models read it.
        Assert.Contains(_provider.Requests, r => r.Messages[^1].Content.Contains("Moment : jour 1, après-midi (vers 14 h) ; le ciel"));
    }

    [Fact]
    public async Task Travel_CountsTheJourney_AtThePace_AndTheSystemAppliesItsCost()
    {
        var engine = Engine(
            Gm("Le hameau.", new { type = "change_location", location = "Moulinet", description = "Un hameau.", light = "inchangée" },
                new { type = "create_location", name = "La tour", description = "Une tour.", inside = "", near = "Moulinet", travel = "une journée et demie de marche" }),
            Gm("Vous partez.", new { type = "travel", to = "La tour", pace = "allure normale" }),
            Gm("Vous revenez au pas de course.", new { type = "travel", to = "Moulinet", pace = "au galop" }),
            Gm("Vous revenez au pas de course.", new { type = "travel", to = "Moulinet", pace = "allure rapide" }));
        await engine.StartAsync();

        var outcome = await engine.PlayAsync("Je pars pour la tour.");
        var notes = string.Join("\n", outcome.Outputs.Select(o => o.Text.French));
        Assert.Contains("Voyage, allure normale : 1 jour et 4 h (12 h de route, 1 nuit(s) en chemin).", notes);
        Assert.Contains("Ana marche 2 jour(s).", notes);
        Assert.Contains("Arrivée : jour 2, après-midi (vers 12 h).", notes);
        Assert.Equal(GameTime.StartMinutes + 24 * 60 + 240, engine.Session.Story.Time);
        Assert.Equal(24 * 60 + 240, engine.Session.Story.CurrentScene.Elapsed);
        Assert.Equal(0, Ana(engine).UncertainMinutes);

        // An unknown pace is sent back; the fast one takes half the time.
        outcome = await engine.PlayAsync("Je rentre en courant.");
        Assert.Contains("Voyage, allure rapide : 6 h de route. Moins attentif.", string.Join("\n", outcome.Outputs.Select(o => o.Text.French)));
        Assert.Contains("allure inconnue « au galop »", string.Join("\n", _provider.Requests[^1].Messages.Select(m => m.Content)));
        Assert.Equal(2, Ana(engine).Journeys);
    }

    [Fact]
    public void TravelTakesAPace_OnlyWhenTheSystemHasSeveral()
    {
        Assert.Single(WorldActions.Definitions(Language.French).Single(a => a.Type == WorldActions.Travel).Parameters);
        var travel = WorldActions.Definitions(Language.French, Rules.TravelPaces).Single(a => a.Type == WorldActions.Travel);
        Assert.Contains(travel.Parameters, p => p.Name == WorldActions.PaceParameter);
        Assert.Contains(WorldActions.Definitions(Language.English).Single(a => a.Type == WorldActions.EndScene).Parameters, p => p.Name == WorldActions.DurationParameter);
    }
}
