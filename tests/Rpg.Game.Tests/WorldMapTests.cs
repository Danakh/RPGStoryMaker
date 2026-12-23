using System.Text.Json;
using Rpg.AI;
using Rpg.Game.GameMaster;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>The map of a world: drawn with it, shown to the player, and the journeys that start from it.</summary>
public sealed class WorldMapTests : IDisposable
{
    private readonly string _saves = Path.Combine(Path.GetTempPath(), "rpg-map-tests-" + Guid.NewGuid().ToString("N"));
    private static readonly FakeRules Rules = new() { WithTime = true };

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_saves))
            Directory.Delete(_saves, recursive: true);
    }

    private static SettingLocation Place(string id, string? parent, LocationKind kind = LocationKind.Settlement, MapPosition? at = null, params (string To, string Travel)[] links) => new()
    {
        Id = id, Name = LocalizedText.Invariant(id), Description = LocalizedText.Invariant("A place."), Kind = kind, Parent = parent, MapPosition = at,
        Links = [.. links.Select(k => new SettingLink(k.To, LocalizedText.Invariant(k.Travel)))],
    };

    private static readonly IReadOnlyList<SettingLocation> Vale =
    [
        Place("vale", null, LocationKind.Region),
        Place("town", "vale", links: [("farm", "an hour's walk east"), ("city", "four days' walk to the north"), ("tower", "half a day south-west")]),
        Place("farm", "vale"),
        Place("city", "vale"),
        Place("tower", "vale", LocationKind.Site),
        Place("inn", "town", LocationKind.Building),
        Place("moor", null, LocationKind.Region),
        Place("camp", "moor"),
    ];

    private static double Distance(MapPosition a, MapPosition b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    [Fact]
    public void TheCartographer_FollowsTravelTimesAndDirections()
    {
        var map = WorldCartographer.Draw(WorldCartographer.Chart(Vale));

        // The inn is in the town: not on the map.
        Assert.Equal(["camp", "city", "farm", "moor", "tower", "town", "vale"], map.Keys.Order(StringComparer.Ordinal));
        Assert.All(map.Values, p => Assert.True(p.IsValid));
        Assert.True(map["city"].Y < map["town"].Y - 5, "north is up");
        Assert.True(map["farm"].X > map["town"].X, "east is right");
        Assert.True(map["tower"].X < map["town"].X && map["tower"].Y > map["town"].Y);
        Assert.True(Distance(map["town"], map["city"]) > 2 * Distance(map["town"], map["farm"]));
        string[] places = ["town", "farm", "city", "tower", "camp"];
        Assert.All(places.SelectMany(a => places.Where(b => b != a), (a, b) => (a, b)), p => Assert.True(Distance(map[p.a], map[p.b]) >= 4, $"{p}"));
        Assert.Equal(map, WorldCartographer.Draw(WorldCartographer.Chart(Vale)));
    }

    [Fact]
    public void TheCartographer_MovesNothingAlreadyDrawn()
    {
        IReadOnlyList<SettingLocation> drawn = [.. Vale.Select(p => p.Id == "town" ? p with { MapPosition = new(96, 4) } : p)];

        var completed = WorldCartographer.Complete(drawn);
        var campaign = WorldCartographer.Complete([Place("mill", "vale", at: null, links: ("farm", "a few minutes"))], completed);

        Assert.Equal(new MapPosition(96, 4), completed.Single(p => p.Id == "town").MapPosition);
        Assert.Null(completed.Single(p => p.Id == "inn").MapPosition);
        Assert.All(completed.Where(p => p.Id != "inn"), p => Assert.True(p.MapPosition!.IsValid));
        Assert.True(Distance(campaign[0].MapPosition!, completed.Single(p => p.Id == "farm").MapPosition!) < 12);
        Assert.Empty(WorldCartographer.Draw([]));
    }

    [Fact]
    public void Contradictions_NameTheJourneysDrawnTheWrongWay()
    {
        IReadOnlyList<SettingLocation> wrong =
        [
            Place("a", null, at: new(10, 10), links: [("b", "ten days on foot"), ("c", "an hour")]), Place("b", null, at: new(16, 10)), Place("c", null, at: new(80, 10)),
        ];

        Assert.Contains("a – b", Assert.Single(WorldCartographer.Contradictions(wrong)).English);
        Assert.Empty(WorldCartographer.Contradictions(WorldCartographer.Complete(Vale)));
        foreach (var world in Rules.Worlds)
            Assert.Empty(WorldCartographer.Contradictions(world.Locations));
    }

    private const string World = """
        { "id": "isle", "language": "en", "title": "Isle", "summary": "An isle.", "description": "Foggy.",
          "locations": [
            { "id": "port", "kind": "settlement", "name": "Port", "description": "Boats.", "links": [ { "to": "light", "travel": "an hour on foot" } ] },
            { "id": "light", "kind": "site", "name": "Lighthouse", "description": "Dark." } ] }
        """;

    [Fact]
    public void AnImportedWorld_ComesWithItsMap_WhichARevisionKeeps()
    {
        var library = new SettingLibrary(Rules, new Rpg.Storage.SavesDatabase(_saves).Space("test"));
        var import = ContentAuthoring.Import(ContentKind.World, World, Language.English, Rules, library);
        Assert.True(import.IsValid, string.Join("; ", import.Errors));
        var first = ((WorldDefinition)import.Content!).Locations;
        Assert.All(first, p => Assert.NotNull(p.MapPosition));
        ContentAuthoring.Save(import, library);

        var revision = World.Replace("\"Dark.\" }", "\"Dark.\" }, { \"id\": \"reef\", \"kind\": \"site\", \"name\": \"Reef\", \"description\": \"Sharp.\" }");
        var revised = ContentAuthoring.Import(ContentKind.World, revision, Language.English, Rules, library);

        var places = ((WorldDefinition)revised.Content!).Locations;
        Assert.Equal(first.Select(p => p.MapPosition), places.Take(2).Select(p => p.MapPosition));
        Assert.NotNull(places[2].MapPosition);
    }

    private static string Gm(string narration, params object[] actions) => JsonSerializer.Serialize(new { narration, actions });

    private static (GameSession Session, GameEngine Engine, ScriptedProvider Gm) Game(params string[] answers)
    {
        var session = GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.English, seed: 7);
        var world = session.World;
        world.Locations.Clear();
        world.Locations.Add(new Location { Id = "town", Name = "Millby", Description = "A town.", Links = [new("pass", "an hour"), new("inn", "")] });
        world.Locations.Add(new Location { Id = "inn", Name = "The Inn", Description = "Warm.", ParentId = "town" });
        world.Locations.Add(new Location { Id = "pass", Name = "Hidden Pass", Description = "Unknown.", Visited = false, Links = [new("tower", "three hours")] });
        world.Locations.Add(new Location { Id = "tower", Name = "Fog Tower", Description = "Tall.", Visited = false, Known = true });
        world.Locations.Add(new Location { Id = "isle", Name = "Far Isle", Description = "Far.", Visited = false, Known = true });
        world.CurrentLocationId = "town";
        var provider = new ScriptedProvider([.. answers]);
        return (session, new GameEngine(session, Rules, provider), provider);
    }

    [Fact]
    public void JourneyOffers_SayTheTime_AndHideThePlacesNeverHeardOf()
    {
        var (session, engine, _) = Game();

        var offers = engine.JourneyOffers;

        // At each pace; a few steps to the inn, no pace to choose; no known way to the isle.
        Assert.Equal(["inn@normal", "tower@normal", "tower@fast"], offers.Select(o => o.Id));
        Assert.Equal(["", "4 h", "2 h"], offers.Select(o => o.Duration.English));
        Assert.All(offers, o => Assert.Empty(o.Through));
        var map = PlayerKnowledge.Map(session);
        Assert.DoesNotContain(map.Places, p => p.Name == "Hidden Pass");
        Assert.Null(map.Places.Single(p => p.Id == "inn").Position);
        var before = map.Places.ToDictionary(p => p.Id, p => p.Position);
        // Discovering a place moves no other.
        session.World.LocationById("pass")!.Known = true;
        Assert.All(PlayerKnowledge.Map(session).Places.Where(p => p.Id != "pass"), p => Assert.Equal(before[p.Id], p.Position));
    }

    [Fact]
    public async Task SettingOut_TellsTheGmTheAction_AndTheEngineCountsTheJourney()
    {
        var (session, engine, _) = Game(Gm("You leave.", new { type = "travel", to = "Fog Tower", pace = "fast pace" }));
        long departure = session.Story.Time;

        await engine.TravelAsync("tower@fast");

        Assert.Equal("tower", session.World.CurrentLocationId);
        Assert.Equal(departure + 120, session.Story.Time);
        Assert.Equal("I travel to Fog Tower (fast pace).", Assert.Single(session.Log.OfType<PlayerActed>()).Text);
        Assert.Contains(session.Story.Chapters.SelectMany(c => c.Scenes).SelectMany(s => s.Transcript), e => e.Content.Contains("travel to: \"Fog Tower\", pace: \"fast pace\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AJourneyTheGmForgets_IsAskedOnce_AndTheGmMayHoldTheCharacterBack()
    {
        var (session, engine, _) = Game(Gm("You set out."), Gm("You leave.", new { type = "travel", to = "Fog Tower", pace = "normal pace" }), Gm("The gate is shut."), Gm("The gate stays shut."),
            Gm("You wait."));

        await engine.TravelAsync("tower@normal");
        Assert.Equal("tower", session.World.CurrentLocationId);
        Assert.Contains(session.Log.OfType<GmAnswerRejected>(), r => r.Nets.SequenceEqual([GmAnswerRejected.MissedJourney]));

        await engine.TravelAsync("town@normal");
        Assert.Equal("tower", session.World.CurrentLocationId);
        Assert.Equal("The gate stays shut.", session.Log.OfType<GmNarrated>().Last().Narration);

        // Said by hand, nothing is asked of the GM.
        await engine.PlayAsync("I wait.");
        Assert.Equal(2, session.Log.OfType<GmAnswerRejected>().Count());
    }

    [Fact]
    public async Task AJourneyNoLongerOffered_ChangesNothing()
    {
        var (session, engine, _) = Game();

        await Assert.ThrowsAsync<LocalizedException>(() => engine.TravelAsync("isle@normal"));

        Assert.Empty(session.Log);
        Assert.Equal("town", session.World.CurrentLocationId);
    }
}
