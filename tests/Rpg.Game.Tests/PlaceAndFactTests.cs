using System.Text.Json;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>Facts about subjects, selected for the GM's prompt; places created, linked and reached.</summary>
public class PlaceAndFactTests
{
    private const string WorldJson = """
        {
          "id": "vale",
          "title": { "fr": "Le Val", "en": "The Vale" },
          "summary": { "fr": "Une vallée.", "en": "A valley." },
          "description": { "fr": "Un val paisible.", "en": "A quiet vale." },
          "locations": [
            { "id": "town", "kind": "settlement", "name": { "fr": "Moulinet", "en": "Millton" }, "description": { "fr": "Un bourg.", "en": "A town." },
              "links": [ { "to": "mill", "travel": { "fr": "dix minutes", "en": "ten minutes" } } ] },
            { "id": "mill", "kind": "building", "name": { "fr": "Le moulin", "en": "The mill" }, "description": { "fr": "Sa roue grince.", "en": "Its wheel creaks." } },
            { "id": "city", "kind": "settlement", "name": { "fr": "Cité lointaine", "en": "Far City" }, "description": { "fr": "Loin.", "en": "Far." } }
          ],
          "npcs": [
            { "id": "mayor", "name": { "fr": "Odile", "en": "Odile" }, "description": { "fr": "La mairesse.", "en": "The mayor." }, "location": "town" },
            { "id": "duke", "name": { "fr": "Le duc", "en": "The duke" }, "description": { "fr": "Il règne sur la cité.", "en": "He rules the city." }, "location": "city" }
          ],
          "facts": [ { "fr": "Le pont est tombé.", "en": "The bridge fell." } ]
        }
        """;

    private static readonly WorldDefinition World = JsonSerializer.Deserialize<WorldDefinition>(WorldJson, Adventure.JsonOptions)!;

    private static WorldState NewWorld()
    {
        var world = WorldState.From(new ResolvedSetting(World, null), Language.French);
        world.CurrentLocationId = "town";
        return world;
    }

    private static GmActionResult Apply(WorldState world, string type, object arguments, int chapter = 0) =>
        WorldActions.Apply(GmAction.Create(type, arguments), world, chapter);

    private static LocalizedText? Validate(WorldState world, string type, object arguments) =>
        WorldActions.Validate(GmAction.Create(type, arguments), world);

    [Theory]
    [InlineData("moulin")] // article left out
    [InlineData("Le Moulin — Sa roue grince au bord de l'eau.")] // description glued after the name
    [InlineData("Le moulin : au bord de l'eau")]
    [InlineData("Le moulin (au nord)")]
    [InlineData("L'moulin")]
    public void AMoveWithoutDescription_ToAKnownPlacesNameDressedUp_ReachesThatPlace(string name)
    {
        // Qwen4 wrote "Harvest Temple" for "The Harvest Temple", "Crypt of Melissa — The sealed crypt…".
        var world = NewWorld();

        Assert.Null(Validate(world, WorldActions.ChangeLocation, new { location = name }));
        Apply(world, WorldActions.ChangeLocation, new { location = name });

        Assert.Equal("mill", world.CurrentLocationId);
        Assert.Equal(3, world.Locations.Count);
    }

    [Fact]
    public void AMoveWithADescription_ToAKnownPlacesNameWithAQualifier_CreatesANewPlace()
    {
        var world = NewWorld();

        Apply(world, WorldActions.ChangeLocation, new { location = "Le moulin — le grenier", description = "Sous les combles du moulin." });

        Assert.Equal("Le moulin — le grenier", world.CurrentLocation!.Name);
        Assert.Equal(4, world.Locations.Count);
    }

    [Fact]
    public void AMoveWithoutDescription_ToAnUnknownName_IsStillAskedForOne()
    {
        var world = NewWorld();

        Assert.NotNull(Validate(world, WorldActions.ChangeLocation, new { location = "La forge (au nord)" }));
    }

    [Fact]
    public void RecordFact_KeepsItsSubjects_AndAddsNewOnesToAKnownFact()
    {
        var world = NewWorld();

        Apply(world, WorldActions.RecordFact, new { fact = "Le duc a vendu le moulin.", about = "Le duc, Le moulin, Inconnu" }, chapter: 2);
        var fact = Assert.Single(world.Facts, f => f.Text == "Le duc a vendu le moulin.");
        Assert.Equal(["npc:duke", "location:mill"], fact.Subjects);
        Assert.Equal(2, fact.Chapter);

        var again = Apply(world, WorldActions.RecordFact, new { fact = "le duc a vendu le moulin", about = "Odile" });
        Assert.Equal(LocalizedText.Empty, Assert.IsType<GmActionApplied>(again).Note);
        Assert.Equal(["npc:duke", "location:mill", "npc:mayor"], world.Facts.Single(f => f.Text == "Le duc a vendu le moulin.").Subjects);
    }

    [Fact]
    public void Facts_AreSavedWithTheirSubjects_AndOldSavesStillLoad()
    {
        var world = NewWorld();
        Apply(world, WorldActions.RecordFact, new { fact = "Odile ment.", about = "Odile" }, chapter: 1);

        Assert.Equal(world.Facts, world.Clone().Facts);
        var json = JsonSerializer.Serialize(world, GameRepository.JsonOptions);
        Assert.Equal(world.Facts, JsonSerializer.Deserialize<WorldState>(json, GameRepository.JsonOptions)!.Facts);
        var old = JsonSerializer.Deserialize<WorldState>("""{ "facts": ["Un vieux fait."] }""", GameRepository.JsonOptions)!;
        Assert.Equal([new Fact("Un vieux fait.")], old.Facts);
    }

    [Fact]
    public void ThePrompt_ShowsTheFactsThatMatterHere_AndOnlyNamesTheOthers()
    {
        var world = NewWorld();
        Apply(world, WorldActions.RecordFact, new { fact = "Le duc prépare une guerre.", about = "Le duc" }, chapter: 1);
        Apply(world, WorldActions.RecordFact, new { fact = "La roue du moulin cache une clé.", about = "Le moulin" }, chapter: 1);
        Apply(world, WorldActions.RecordFact, new { fact = "La cité manque de blé.", about = "Cité lointaine" }, chapter: 2);

        // Chapter 3: the duke and the city are far away and their facts are old.
        var prompt = GmPrompts.DescribeWorld(world, Language.French, chapter: 3);

        Assert.Contains("- Le pont est tombé.", prompt); // no subject: always shown
        Assert.Contains("- La roue du moulin cache une clé. [Le moulin]", prompt); // the mill is nearby
        Assert.DoesNotContain("guerre", prompt);
        Assert.DoesNotContain("blé", prompt);
        Assert.Contains("Autres faits, sur des sujets éloignés (reviennent quand ils comptent à nouveau) : Le duc (1), Cité lointaine (1)", prompt);

        // Facts of the current chapter are shown, and so are those about an NPC once met.
        Assert.Contains("- La cité manque de blé. [Cité lointaine]", GmPrompts.DescribeWorld(world, Language.French, chapter: 2));
        world.FindNpc("Le duc")!.Met = true;
        Assert.Contains("- Le duc prépare une guerre. [Le duc]", GmPrompts.DescribeWorld(world, Language.French, chapter: 3));
    }

    [Fact]
    public void CreateLocation_AddsAPlaceInsideAndNearKnownOnes_WithoutGoingThere()
    {
        var world = NewWorld();

        Assert.NotNull(Validate(world, WorldActions.CreateLocation, new { name = "Le moulin", description = "x", inside = "", near = "", travel = "" }));
        Assert.NotNull(Validate(world, WorldActions.CreateLocation, new { name = "La grotte", description = "x", inside = "Nulle part", near = "", travel = "" }));
        Assert.NotNull(Validate(world, WorldActions.CreateLocation, new { name = "La grotte", description = "", inside = "", near = "", travel = "" }));

        var applied = Apply(world, WorldActions.CreateLocation, new { name = "La grotte", description = "Humide.", inside = "Moulinet", near = "Moulinet", travel = "une heure à pied" });
        Assert.Equal("Lieu connu : La grotte", Assert.IsType<GmActionApplied>(applied).Note.French);
        var cave = world.FindLocation("La grotte")!;
        Assert.Equal("town", cave.ParentId);
        Assert.True(cave is { Visited: false, Known: true });
        Assert.Equal("town", world.CurrentLocationId);
        Assert.Contains("- La grotte (une heure à pied, connu du personnage, pas encore visité) : Humide.", GmPrompts.DescribeWorld(world, Language.French));
    }

    [Fact]
    public void LinkLocations_KeepsOneLinkPerPair()
    {
        var world = NewWorld();

        Assert.NotNull(Validate(world, WorldActions.LinkLocations, new { from = "Moulinet", to = "Moulinet", travel = "" }));
        Assert.NotNull(Validate(world, WorldActions.LinkLocations, new { from = "Moulinet", to = "Atlantide", travel = "" }));

        // The world links the town to the mill: written the other way, the same link gets the new travel.
        Apply(world, WorldActions.LinkLocations, new { from = "Le moulin", to = "Moulinet", travel = "un quart d'heure" });
        Assert.Equal([new LocationLink("mill", "un quart d'heure")], world.LocationById("town")!.Links);
        Assert.Empty(world.LocationById("mill")!.Links);
        Assert.Equal(LocalizedText.Empty, Assert.IsType<GmActionApplied>(Apply(world, WorldActions.LinkLocations, new { from = "Moulinet", to = "Le moulin", travel = "" })).Note);

        Apply(world, WorldActions.LinkLocations, new { from = "Moulinet", to = "Cité lointaine", travel = "trois jours" });
        Assert.Contains(new LocationLink("city", "trois jours"), world.LocationById("town")!.Links);
    }

    [Fact]
    public void Travel_FollowsTheShortestKnownWay_InBothDirections_AndThroughContainingPlaces()
    {
        var world = NewWorld();
        Apply(world, WorldActions.CreateLocation, new { name = "La grotte", description = "Humide.", inside = "", near = "Le moulin", travel = "une heure à pied" });
        Apply(world, WorldActions.CreateLocation, new { name = "L'auberge", description = "Bruyante.", inside = "Moulinet", near = "", travel = "" });

        var applied = Assert.IsType<GmActionApplied>(Apply(world, WorldActions.Travel, new { to = "La grotte" }));

        Assert.Equal("Trajet : Moulinet → Le moulin (dix minutes) → La grotte (une heure à pied)", applied.Note.French);
        Assert.Equal("La grotte", world.CurrentLocation!.Name);
        Assert.True(world.FindLocation("Le moulin")!.Visited);
        Assert.True(world.FindLocation("La grotte")!.Visited);

        // Back the other way, then into a building of the town (no link: it is inside).
        Assert.Equal("Trajet : La grotte → Le moulin (une heure à pied) → Moulinet (dix minutes) → L'auberge",
            Assert.IsType<GmActionApplied>(Apply(world, WorldActions.Travel, new { to = "L'auberge" })).Note.French);
        Assert.Equal("Trajet : L'auberge → Moulinet", Assert.IsType<GmActionApplied>(Apply(world, WorldActions.Travel, new { to = "Moulinet" })).Note.French);
    }

    /// <summary>Two places of the same region are not joined through the region: the way follows the known paths.</summary>
    [Fact]
    public void Travel_NeverGoesThroughARegion()
    {
        var world = NewWorld();
        Apply(world, WorldActions.CreateLocation, new { name = "Le Val", description = "Une région.", inside = "", near = "", travel = "" });
        var region = world.FindLocation("Le Val")!;
        region.Kind = LocationKind.Region;
        world.LocationById("town")!.ParentId = region.Id;
        world.LocationById("city")!.ParentId = region.Id;

        Assert.NotNull(Validate(world, WorldActions.Travel, new { to = "Cité lointaine" }));
        Assert.Equal("Trajet : Moulinet → Le Val", Assert.IsType<GmActionApplied>(Apply(world, WorldActions.Travel, new { to = "Le Val" })).Note.French);
    }

    [Fact]
    public void Travel_NeedsAKnownWayToAKnownPlace()
    {
        var world = NewWorld();
        var english = WorldState.From(new ResolvedSetting(World, null), Language.English);
        english.CurrentLocationId = "town";

        Assert.Equal("No known way from Millton to Far City: link them first (link_locations) or use change_location.",
            Validate(english, WorldActions.Travel, new { to = "Far City" })!.English);
        Assert.NotNull(Validate(world, WorldActions.Travel, new { to = "Atlantide" }));
        Assert.Equal("Le personnage est déjà à Moulinet.", Validate(world, WorldActions.Travel, new { to = "Moulinet" })!.French);
        world.CurrentLocationId = null;
        Assert.NotNull(Validate(world, WorldActions.Travel, new { to = "Le moulin" }));

        // Once linked, the far city can be reached.
        world.CurrentLocationId = "mill";
        Apply(world, WorldActions.LinkLocations, new { from = "Moulinet", to = "Cité lointaine", travel = "trois jours" });
        Assert.Equal("Trajet : Le moulin → Moulinet (dix minutes) → Cité lointaine (trois jours)",
            Assert.IsType<GmActionApplied>(Apply(world, WorldActions.Travel, new { to = "Cité lointaine" })).Note.French);
    }

    [Fact]
    public void Mentioned_FindsNamesByTheirTellingWords()
    {
        var world = NewWorld();
        world.Npcs.Add(new Npc { Id = "sister", Name = "Sœur Ysolde", Description = "x" });

        var mentioned = GmPrompts.Mentioned(world, ["Je demande au DUC des nouvelles d'ysolde.", "Une sœur passe."]);

        Assert.Contains("npc:duke", mentioned);
        Assert.Contains("npc:sister", mentioned); // "Ysolde", not "sœur"
        Assert.DoesNotContain("npc:mayor", mentioned);
        Assert.DoesNotContain("location:mill", mentioned); // "moulin" is not "Moulinet"
        Assert.Contains("location:town", GmPrompts.Mentioned(world, ["On rentre à Moulinet ?"]));
    }

    /// <summary>
    /// What the scene names is described wherever it is (an unmet NPC far away, a distant place with its way and secret,
    /// facts about them); known NPCs who are elsewhere and not named are listed in one line.
    /// </summary>
    [Fact]
    public void TheScenesNames_BringTheirSubjectsIntoThePrompt()
    {
        var world = NewWorld();
        Apply(world, WorldActions.LinkLocations, new { from = "Le moulin", to = "Cité lointaine", travel = "trois jours" });
        Apply(world, WorldActions.RecordFact, new { fact = "Le duc prépare une guerre.", about = "Le duc" }, chapter: 1);
        var mayor = world.FindNpc("Odile")!;
        mayor.Met = true;
        mayor.LocationId = "city";

        var quiet = GmPrompts.DescribeWorld(world, Language.French, chapter: 2, context: ["Je regarde autour de moi."]);
        Assert.DoesNotContain("Il règne sur la cité.", quiet);
        Assert.DoesNotContain("guerre", quiet);
        Assert.Contains("Autres PNJ connus, ailleurs (détaillés quand on les nomme) : Odile (Cité lointaine, indifférent)", quiet);
        Assert.DoesNotContain("- Odile [", quiet);

        var named = GmPrompts.DescribeWorld(world, Language.French, chapter: 2, context: ["Que sait-on du duc et d'Odile ?", "Il vit dans la cité lointaine."]);
        Assert.Contains("Lieux évoqués dans la scène :" + Environment.NewLine + "- Cité lointaine (par Le moulin : dix minutes → Cité lointaine : trois jours), pas encore visité : Loin.", named);
        Assert.Contains("- Le duc [indifférent, Cité lointaine] : Il règne sur la cité.", named);
        Assert.Contains("- Odile [indifférent, vu à : Cité lointaine] : La mairesse.", named);
        Assert.Contains("- Le duc prépare une guerre. [Le duc]", named);

        // Without a context (the player's view of the world), every known NPC is described.
        Assert.Contains("- Odile [indifférent, vu à : Cité lointaine] : La mairesse.", GmPrompts.DescribeWorld(world, Language.French));
    }

    [Fact]
    public void ANewPlaceReached_IsLinkedToThePlaceLeft()
    {
        var world = NewWorld();

        Apply(world, WorldActions.ChangeLocation, new { location = "La clairière", description = "Un cercle d'herbe." });

        Assert.Contains(world.LocationById("town")!.Links, k => world.LocationById(k.To)!.Name == "La clairière" && k.Travel == "");
        // Back in town, the clearing is nearby (no travel known: nothing in parentheses).
        Apply(world, WorldActions.ChangeLocation, new { location = "Moulinet", description = "" });
        Assert.Contains("- La clairière : Un cercle d'herbe.", GmPrompts.DescribeWorld(world, Language.French));
    }
}
