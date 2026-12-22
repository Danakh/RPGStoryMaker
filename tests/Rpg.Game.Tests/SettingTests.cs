using System.Text.Json;
using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Game.Storage;

namespace Rpg.Game.Tests;

public sealed class SettingTests : IDisposable
{
    private const string WorldJson = """
        {
          "id": "vale",
          "title": { "fr": "Le Val", "en": "The Vale" },
          "summary": { "fr": "Une vallée.", "en": "A valley." },
          "description": { "fr": "Un val paisible, des dieux oubliés.", "en": "A quiet vale, forgotten gods." },
          "locations": [
            { "id": "vale", "kind": "region", "name": { "fr": "Le Val", "en": "The Vale" }, "description": { "fr": "Des collines.", "en": "Hills." } },
            { "id": "mill-town", "kind": "settlement", "parent": "vale", "name": { "fr": "Moulinet", "en": "Millton" }, "description": { "fr": "Un bourg.", "en": "A town." },
              "links": [ { "to": "old-tower", "travel": { "fr": "une heure à pied", "en": "one hour on foot" } } ] },
            { "id": "inn", "kind": "building", "parent": "mill-town", "name": { "fr": "L'auberge", "en": "The inn" }, "description": { "fr": "Bruyante.", "en": "Noisy." },
              "secret": { "fr": "Une cave cachée.", "en": "A hidden cellar." } },
            { "id": "old-tower", "kind": "site", "parent": "vale", "name": { "fr": "La vieille tour", "en": "The old tower" }, "description": { "fr": "En ruine.", "en": "Ruined." } },
            { "id": "far-city", "kind": "settlement", "name": { "fr": "Cité lointaine", "en": "Far City" }, "description": { "fr": "Loin.", "en": "Far." } }
          ],
          "factions": [ { "id": "guild", "name": { "fr": "La guilde", "en": "The guild" }, "description": { "fr": "Des marchands.", "en": "Merchants." } } ],
          "npcs": [
            { "id": "mayor", "name": { "fr": "Odile", "en": "Odile" }, "description": { "fr": "La mairesse.", "en": "The mayor." }, "location": "mill-town",
              "factions": ["guild"], "secret": { "fr": "Elle doit de l'argent.", "en": "She owes money." } },
            { "id": "hermit", "name": { "fr": "L'ermite", "en": "The hermit" }, "description": { "fr": "Un vieil homme.", "en": "An old man." }, "location": "far-city",
              "creature": "wolf" }
          ],
          "facts": [ { "fr": "Le pont est tombé l'an dernier.", "en": "The bridge fell last year." } ]
        }
        """;

    private const string CampaignJson = """
        {
          "id": "vale-shadows",
          "world": "vale",
          "title": { "fr": "Les ombres du Val", "en": "Shadows of the Vale" },
          "summary": { "fr": "Une campagne.", "en": "A campaign." },
          "hook": { "fr": "Un appel à l'aide.", "en": "A call for help." },
          "background": { "fr": "La mairesse ment.", "en": "The mayor lies." },
          "start": "inn",
          "npcs": [
            { "id": "mayor", "name": { "fr": "Odile", "en": "Odile" }, "description": { "fr": "La mairesse, morte de peur.", "en": "The mayor, scared to death." },
              "location": "mill-town", "status": "missing" },
            { "id": "innkeeper", "name": { "fr": "Gaspard", "en": "Gaspard" }, "description": { "fr": "L'aubergiste.", "en": "The innkeeper." }, "location": "inn", "attitude": "friendly" }
          ],
          "adventures": ["test-adventure"]
        }
        """;

    private const string AdventureJson = """
        {
          "id": "test-adventure",
          "title": { "fr": "Le rat", "en": "The rat" },
          "summary": { "fr": "Un rat.", "en": "A rat." },
          "hook": { "fr": "Accroche.", "en": "Hook." },
          "background": { "fr": "Fond.", "en": "Background." },
          "scenes": [ { "id": "a", "title": { "fr": "A", "en": "A" }, "goal": { "fr": "But.", "en": "Goal." }, "notes": { "fr": "Notes.", "en": "Notes." } } ]
        }
        """;

    private static readonly WorldDefinition World = Parse<WorldDefinition>(WorldJson);
    private static readonly CampaignDefinition Campaign = Parse<CampaignDefinition>(CampaignJson);
    private static readonly Adventure SampleAdventure = Adventure.Parse(AdventureJson);
    private static readonly FakeRules Rules = new() { Adventures = [SampleAdventure], Worlds = [World], Campaigns = [Campaign] };

    private readonly string _saves = Path.Combine(Path.GetTempPath(), "rpg-setting-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_saves))
            Directory.Delete(_saves, recursive: true);
    }

    private static T Parse<T>(string json) => JsonSerializer.Deserialize<T>(json, Adventure.JsonOptions)!;

    private static IPlayerCharacter Ana => Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0)));

    private GameSession NewGame(Language language = Language.French)
    {
        var (setting, adventure) = new SettingLibrary(Rules, new Rpg.Storage.SavesDatabase(_saves).Space("test")).Setup(null, "vale-shadows", null);
        return GameSession.Create("test", "Test", Rules, Ana, language, seed: 3, adventure: adventure, setting: setting);
    }

    [Fact]
    public void ShippedContent_IsValid()
    {
        Assert.Empty(World.Validate(Rules));
        Assert.Empty(Campaign.Validate(World, id => Rules.Adventures.FirstOrDefault(a => a.Id == id), Rules));
    }

    [Fact]
    public void World_ReferencesAreChecked()
    {
        var broken = World with
        {
            Locations =
            [
                .. World.Locations.Select(l => l.Id == "vale" ? l with { Parent = "old-tower" } : l),
                new SettingLocation { Id = "Bad Id", Name = new("Moulinet", "Millton2"), Description = new("x", "x"), Parent = "nowhere",
                    Links = [new SettingLink("nowhere", new("x", "x"))] },
            ],
            Npcs = [.. World.Npcs, new SettingNpc { Id = "ghost", Name = new("Fantôme", "Ghost"), Description = new("x", "x"), Location = "attic",
                Factions = ["cult"], Creature = "dragon" }],
        };

        var errors = broken.Validate(Rules);

        Assert.Contains(errors, e => e.Contains("cycle"));
        Assert.Contains(errors, e => e.Contains("\"Bad Id\" must be a lowercase slug"));
        Assert.Contains(errors, e => e.Contains("unknown parent place \"nowhere\""));
        Assert.Contains(errors, e => e.Contains("link toward unknown place \"nowhere\""));
        Assert.Contains(errors, e => e.Contains("unknown place \"attic\""));
        Assert.Contains(errors, e => e.Contains("unknown faction \"cult\""));
        Assert.Contains(errors, e => e.Contains("unknown creature dragon"));
        Assert.Contains(errors, e => e.Contains("two places named \"Moulinet\" (fr)"));
    }

    [Fact]
    public void Campaign_ReferencesAreChecked()
    {
        var broken = Campaign with { Start = "castle", Adventures = ["test-adventure", "missing", "test-adventure"] };

        var errors = broken.Validate(World, id => Rules.Adventures.FirstOrDefault(a => a.Id == id), Rules);

        Assert.Contains(errors, e => e.Contains("unknown starting place \"castle\""));
        Assert.Contains(errors, e => e.Contains("unknown adventure \"missing\""));
        Assert.Contains(errors, e => e.Contains("listed twice"));
        Assert.Contains(Campaign.Validate(null, _ => null), e => e.Contains("unknown world \"vale\""));
    }

    [Fact]
    public void PartySize_IsTheHeroAndAtMostThreeCompanions()
    {
        Assert.Equal(1, Campaign.PartySize);
        Assert.Empty((Campaign with { PartySize = 4 }).Validate(World, id => Rules.Adventures.FirstOrDefault(a => a.Id == id), Rules));
        Assert.Contains((Campaign with { PartySize = 5 }).Validate(World, id => Rules.Adventures.FirstOrDefault(a => a.Id == id), Rules),
            e => e.Contains("party size 5 must be between 1 and 4"));
        Assert.Contains((Campaign with { PartySize = 0 }).Validate(World, id => Rules.Adventures.FirstOrDefault(a => a.Id == id), Rules),
            e => e.Contains("party size 0"));
    }

    [Fact]
    public void Campaign_OverridesTheWorldsEntitiesAndAddsItsOwn()
    {
        var setting = new ResolvedSetting(World, Campaign);

        Assert.Equal(["mayor", "hermit", "innkeeper"], setting.Npcs.Select(n => n.Id));
        Assert.Equal(NpcStatus.Missing, setting.Npcs[0].Status);
        Assert.Equal("The mayor, scared to death.", setting.Npcs[0].Description.English);
        Assert.Equal(World.Locations.Count, setting.Locations.Count);
    }

    [Fact]
    public void NewGame_CopiesTheSettingIntoTheWorldState()
    {
        var session = NewGame();
        var world = session.World;

        Assert.Equal("inn", world.CurrentLocationId);
        Assert.True(world.CurrentLocation!.Visited);
        Assert.False(world.LocationById("old-tower")!.Visited);
        Assert.Equal("Une cave cachée.", world.CurrentLocation.Secret);
        Assert.All(world.Npcs, n => Assert.False(n.Met));
        Assert.Equal(NpcStatus.Missing, world.FindNpc("Odile")!.Status);
        Assert.Equal("wolf", world.FindNpc("L'ermite")!.Creature);
        Assert.Equal(["Le pont est tombé l'an dernier."], world.Facts.Select(f => f.Text));
        Assert.Equal("test-adventure", session.Adventure!.AdventureId);
        Assert.Equal("vale-shadows", session.Setting!.Campaign!.Id);
    }

    [Fact]
    public void APlacesOwnData_IsCheckedByTheSystem_KeptInTheGame_AndToldToTheParty()
    {
        var data = JsonSerializer.SerializeToElement(new { depth = 3 });
        var world = new WorldDefinition
        {
            Id = "vale", Title = new("Le Val", "The Vale"), Summary = new("Une vallée.", "A valley."), Description = new("Paisible.", "Quiet."),
            Locations =
            [
                new SettingLocation { Id = "vale", Name = new("Le Val", "The Vale"), Description = new("Une vallée.", "A valley."), Kind = LocationKind.Region },
                new SettingLocation { Id = "pit", Name = new("La Fosse", "The Pit"), Description = new("Un trou.", "A hole."), Parent = "vale", Rules = data },
            ],
        };
        Assert.Contains(world.Validate(new FakeRules()), e => e.Contains("reads no data", StringComparison.Ordinal));
        var rules = new FakeRules { ReadsPlaces = true };
        Assert.Empty(world.Validate(rules));

        var session = GameSession.Create("test", "Test", rules, rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.English,
            seed: 7, setting: new GameSetting { World = world });
        var loaded = GameRepository.Deserialize(GameRepository.Serialize(session));
        Assert.Equal(3, loaded.World.LocationById("pit")!.Rules!.Value.GetProperty("depth").GetInt32());
        _ = new GameEngine(loaded, rules, new ScriptedProvider([]));
        var surveyed = Assert.Single(rules.Surveyed);
        Assert.Equal(("pit", "The Pit", 3), (surveyed.Id, surveyed.Name, surveyed.Data.GetProperty("depth").GetInt32()));
    }

    [Fact]
    public void NewGame_KeepsAFrozenCopy_ThatSurvivesTheContentsRemoval()
    {
        var loaded = GameRepository.Deserialize(GameRepository.Serialize(NewGame(Language.English)));

        // The system no longer ships anything: the game plays its own copy.
        var engine = new GameEngine(loaded, new FakeRules(), new ScriptedProvider([]));

        Assert.Equal("test-adventure", engine.Adventure!.Id);
        Assert.Equal("The Vale", loaded.Setting!.World!.Title.English);
        Assert.Equal("Shadows of the Vale", loaded.Setting.Campaign!.Title.English);
        Assert.Equal("The inn", loaded.World.CurrentLocation!.Name);
    }

    [Fact]
    public void Prompt_DetailsWhatIsNear_AndOnlyNamesTheRest()
    {
        var session = NewGame();
        var prompt = GmPrompts.System(session, Rules, Ana, WorldActions.Definitions(Language.French));

        Assert.Contains("## Cadre : Le Val", prompt);
        Assert.Contains("Un val paisible, des dieux oubliés.", prompt);
        Assert.Contains("La mairesse ment.", prompt);
        Assert.Contains("Lieu actuel : L'auberge — Bruyante.", prompt);
        Assert.Contains("Secret (MJ) : Une cave cachée.", prompt);
        Assert.Contains("Situé dans : Moulinet > Le Val", prompt);
        // The innkeeper is here: described; the hermit is far away: named only.
        Assert.Contains("- Gaspard [amical, L'auberge] : L'aubergiste.", prompt);
        Assert.Contains("Autres PNJ du monde : Odile (Moulinet, disparu), L'ermite (Cité lointaine)", prompt);
        Assert.DoesNotContain("Un vieil homme.", prompt);
        Assert.Contains("Autres lieux du monde (pas encore visités) : Le Val, Moulinet, La vieille tour, Cité lointaine", prompt);
        Assert.Contains("- La guilde : Des marchands.", prompt);
        Assert.Contains("La partie commence à : L'auberge.", GmPrompts.Opening(session));
    }

    [Fact]
    public void Prompt_ListsLinkedPlacesWithTheirTravel()
    {
        var session = NewGame();
        session.World.CurrentLocationId = "mill-town";

        var text = GmPrompts.DescribeWorld(session.World, Language.French);

        Assert.Contains("- La vieille tour (une heure à pied, pas encore visité) : En ruine.", text);
        Assert.Contains("- L'auberge : Bruyante.", text);
        // The campaign's version of the mayor replaces the world's one (no faction, no secret), and she is missing: not present.
        Assert.Contains("Autres PNJ du monde : Odile (Moulinet, disparu), L'ermite (Cité lointaine)", text);
        Assert.DoesNotContain("Elle doit de l'argent.", text);
        session.World.CurrentLocationId = "far-city";
        Assert.Contains("- L'ermite [indifférent, Cité lointaine] : Un vieil homme.", GmPrompts.DescribeWorld(session.World, Language.French));
    }

    [Fact]
    public void CreateNpc_IntroducesAnNpcOfTheWorld()
    {
        var world = NewGame().World;

        var result = WorldActions.Apply(GmAction.Create("create_npc", new { name = "gaspard", description = "Un gros homme.", attitude = "hostile" }), world);

        var npc = world.FindNpc("Gaspard")!;
        Assert.Equal("PNJ rencontré : Gaspard (hostile)", Assert.IsType<GmActionApplied>(result).Note.French);
        Assert.True(npc.Met);
        Assert.Equal(NpcAttitude.Hostile, npc.Attitude);
        Assert.Equal("L'aubergiste.", npc.Description);
        Assert.Single(world.Npcs, n => n.Name == "Gaspard");
        // Met now: created again = an update, the description kept.
        Assert.Equal("PNJ : Gaspard (amical)", Assert.IsType<GmActionApplied>(
            WorldActions.Apply(GmAction.Create("create_npc", new { name = "Gaspard", description = "x", attitude = "amical" }), world)).Note.French);
        Assert.Equal("L'aubergiste.", npc.Description);
    }

    [Fact]
    public void UpdateNpc_ChangesTheStatus_AndTheDeadCannotComeBack()
    {
        var world = NewGame().World;

        var result = WorldActions.Apply(GmAction.Create("update_npc", new { name = "L'ermite", attitude = "inchangée", status = "mort", note = "Tué par des loups." }), world);

        var hermit = world.FindNpc("L'ermite")!;
        Assert.Equal("PNJ : L'ermite (indifférent, mort)", Assert.IsType<GmActionApplied>(result).Note.French);
        Assert.Equal(NpcStatus.Dead, hermit.Status);
        Assert.True(hermit.Met);
        Assert.Equal("far-city", hermit.LocationId);
        Assert.Equal("L'ermite est mort.",
            Assert.IsType<GmActionRejected>(WorldActions.Apply(GmAction.Create("create_npc", new { name = "L'ermite", description = "x", attitude = "amical" }), world)).Reason.French);
        // Without "status" (older scripts): unchanged.
        Assert.IsType<GmActionApplied>(WorldActions.Apply(GmAction.Create("update_npc", new { name = "Gaspard", attitude = "amical", note = "" }), world));
        Assert.IsType<GmActionRejected>(WorldActions.Apply(GmAction.Create("update_npc", new { name = "Gaspard", attitude = "amical", status = "zombie", note = "" }), world));
    }

    [Fact]
    public void ChangeLocation_ToAPlaceOfTheWorld_MarksItVisited()
    {
        var world = NewGame().World;

        WorldActions.Apply(GmAction.Create("change_location", new { location = "la vieille tour", description = "" }), world);

        Assert.Equal("old-tower", world.CurrentLocationId);
        Assert.True(world.CurrentLocation!.Visited);
        Assert.Equal(5, world.Locations.Count);
    }

    [Fact]
    public void Setup_ResolvesCampaignWorldAndAdventures()
    {
        var library = new SettingLibrary(Rules, new Rpg.Storage.SavesDatabase(_saves).Space("test"));

        var (setting, first) = library.Setup(null, "Les ombres du val", null);
        Assert.Equal("vale", setting!.World!.Id);
        Assert.Equal(["test-adventure"], setting.Adventures.Select(a => a.Id));
        Assert.Null(first);

        var (worldOnly, none) = library.Setup("vale", null, null);
        Assert.Null(worldOnly!.Campaign);
        Assert.Empty(worldOnly.Adventures);
        Assert.Null(none);

        Assert.Equal((null, null), library.Setup(null, null, " "));
        Assert.Throws<LocalizedException>(() => library.Setup("other", "vale-shadows", null));
        Assert.Throws<LocalizedException>(() => library.Setup(null, "nope", null));
    }

    [Fact]
    public void PlayerContent_HasOneLanguage_AndPlainTexts()
    {
        var store = new Rpg.Storage.SavesDatabase(_saves).Space("test");
        store.Write("worlds", "isle", """
            {
              "id": "isle", "language": "fr",
              "title": "L'île", "summary": "Une île.", "description": "Brumeuse.",
              "locations": [ { "id": "port", "name": "Le port", "description": "Des bateaux." } ],
              "npcs": [ { "id": "fisher", "name": "Marin", "description": "Un pêcheur.", "location": "port", "creature": "rat" } ]
            }
            """);
        store.Write("worlds", "no-language", """{ "id": "nolang", "title": "x", "summary": "x", "description": "x" }""");
        store.Write("worlds", "clash", """{ "id": "vale", "language": "en", "title": "x", "summary": "x", "description": "x" }""");
        store.Write("worlds", "broken", "{ nope");

        var library = new SettingLibrary(Rules, store);

        Assert.Equal(["vale", "isle"], library.Worlds.Select(w => w.Id));
        var isle = library.FindWorld("l'ile");
        Assert.Equal(Language.French, isle.Language);
        Assert.Equal("Le port", isle.Locations[0].Name.English);
        Assert.Equal(3, library.Errors.Count);
        Assert.Contains(library.Errors, e => e.StartsWith("no-language: ") && e.Contains("\"language\""));
        Assert.Contains(library.Errors, e => e.StartsWith("clash: ") && e.Contains("already used"));
        Assert.Contains(library.Errors, e => e.StartsWith("broken: "));

        var (setting, _) = library.Setup("isle", null, null);
        Assert.Throws<LocalizedException>(() => GameSession.Create("g", "G", Rules, Ana, Language.English, 1, setting: setting));
        Assert.Equal("Le port", GameSession.Create("g", "G", Rules, Ana, Language.French, 1, setting: setting).World.Locations[0].Name);
    }

    [Fact]
    public void PlayerContent_IsSavedAsPlainTexts_AndReloaded()
    {
        var library = new SettingLibrary(Rules, new Rpg.Storage.SavesDatabase(_saves).Space("test"));
        var world = new WorldDefinition
        {
            Id = "isle",
            Language = Language.English,
            Title = LocalizedText.Invariant("The Isle"),
            Summary = LocalizedText.Invariant("An isle."),
            Description = LocalizedText.Invariant("Misty."),
            Locations = [new SettingLocation { Id = "port", Name = LocalizedText.Invariant("Port"), Description = LocalizedText.Invariant("Boats."), Kind = LocationKind.Settlement }],
        };

        library.Save(world);
        var json = new Rpg.Storage.SavesDatabase(_saves).Space("test").Read("worlds", "isle")!;
        var reloaded = new SettingLibrary(Rules, new Rpg.Storage.SavesDatabase(_saves).Space("test")).FindWorld("isle");

        Assert.Contains("\"title\": \"The Isle\"", json);
        Assert.Contains("\"language\": \"en\"", json);
        Assert.Equal("Port", reloaded.Locations[0].Name.English);
        Assert.Equal(LocationKind.Settlement, reloaded.Locations[0].Kind);
        Assert.Throws<LocalizedException>(() => library.Save(world with { Id = "isle2", Language = null }));
        Assert.Throws<LocalizedException>(() => library.Save(world with { Id = "vale" }));
    }

    [Fact]
    public void SystemContent_StaysBilingual()
    {
        Assert.Throws<JsonException>(() => Parse<WorldDefinition>("""{ "id": "x", "title": "Plain", "summary": "x", "description": "x" }"""));
    }
}
