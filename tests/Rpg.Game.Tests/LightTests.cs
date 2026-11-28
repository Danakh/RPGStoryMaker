using System.Text.Json;
using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>The light of places and adventure scenes, set by content and the GM, told to the character and the GM.</summary>
public class LightTests
{
    private static GmAction Action(string type, object arguments) => GmAction.Create(type, arguments);

    private static WorldState NewWorld()
    {
        var world = new WorldState();
        world.Locations.Add(new Location { Id = "mill", Name = "Le moulin", Description = "Un vieux moulin." });
        world.CurrentLocationId = "mill";
        return world;
    }

    [Fact]
    public void TheGm_SetsThePlacesLight_WithChangeLocationAndUpdateLocation()
    {
        var world = NewWorld();
        Assert.Equal(LightLevel.Bright, world.CurrentLocation!.Light);

        var cave = Assert.IsType<GmActionApplied>(WorldActions.Apply(
            Action(WorldActions.ChangeLocation, new { location = "La grotte", description = "Humide.", light = "ténèbres" }), world));
        Assert.Equal("Lieu : La grotte (ténèbres)", cave.Note.French);
        Assert.Equal(LightLevel.Darkness, world.CurrentLocation!.Light);

        // "unchanged" (and older answers without the parameter) keep the light.
        WorldActions.Apply(Action(WorldActions.ChangeLocation, new { location = "Le moulin", description = "", light = "inchangée" }), world);
        WorldActions.Apply(Action(WorldActions.ChangeLocation, new { location = "La grotte", description = "" }), world);
        Assert.Equal(LightLevel.Darkness, world.CurrentLocation!.Light);
        Assert.NotNull(WorldActions.Validate(Action(WorldActions.ChangeLocation, new { location = "La grotte", description = "", light = "violette" }), world));

        var lit = Assert.IsType<GmActionApplied>(WorldActions.Apply(
            Action(WorldActions.UpdateLocation, new { name = "La grotte", description = "", state = "inchangé", light = "dim light" }), world));
        Assert.Equal("Lieu changé : La grotte (lumière faible)", lit.Note.French);
        Assert.Equal(LightLevel.Dim, world.CurrentLocation!.Light);
        Assert.Equal(LocalizedText.Empty, Assert.IsType<GmActionApplied>(WorldActions.Apply(
            Action(WorldActions.UpdateLocation, new { name = "La grotte", description = "", state = "inchangé", light = "lumière faible" }), world)).Note);

        Assert.Contains("Lieu actuel : La grotte (lumière faible) — Humide.", GmPrompts.DescribeWorld(world, Language.French));
        Assert.Contains("light (lumière qui y règne maintenant", string.Join("\n", WorldActions.Definitions(Language.French)
            .Single(a => a.Type == WorldActions.ChangeLocation).Parameters.Select(p => $"{p.Name} ({p.Description.French}")));
    }

    [Fact]
    public void APlaceOfTheWorld_KeepsItsLight()
    {
        var setting = new Settings.ResolvedSetting(new Settings.WorldDefinition
        {
            Id = "w",
            Title = new("Monde", "World"),
            Summary = new("Un monde.", "A world."),
            Description = new("Un monde.", "A world."),
            Locations = [new Settings.SettingLocation { Id = "crypt", Name = new("Crypte", "Crypt"), Description = new("Froide.", "Cold."), Light = LightLevel.Darkness }],
        }, null);

        var world = WorldState.From(setting, Language.French);

        Assert.Equal(LightLevel.Darkness, world.LocationById("crypt")!.Light);
    }

    private const string Json = """
        {
          "id": "dark-cave",
          "title": { "fr": "La grotte noire", "en": "The Dark Cave" },
          "summary": { "fr": "Une grotte.", "en": "A cave." },
          "hook": { "fr": "Un appel.", "en": "A call." },
          "background": { "fr": "Rien.", "en": "Nothing." },
          "scenes": [
            { "id": "village", "title": { "fr": "Le village", "en": "The village" }, "goal": { "fr": "Partir.", "en": "Leave." },
              "notes": { "fr": "Le village.", "en": "The village." },
              "location": { "name": { "fr": "Moulin", "en": "Mill" }, "description": { "fr": "Un vieux moulin.", "en": "An old mill." } },
              "exits": [ { "scene": "cave", "when": { "fr": "Il va à la grotte.", "en": "They go to the cave." } } ] },
            { "id": "cave", "title": { "fr": "La grotte", "en": "The cave" }, "goal": { "fr": "Explorer.", "en": "Explore." },
              "notes": { "fr": "Il fait noir.", "en": "It is dark." }, "light": "darkness",
              "location": { "name": { "fr": "Grotte", "en": "Cave" }, "description": { "fr": "Humide.", "en": "Damp." } } }
          ]
        }
        """;

    private static string GmIn(string scene, string narration, params object[] actions) => JsonSerializer.Serialize(new { narration, actions, scene });

    [Fact]
    public async Task AnAdventureScenesLight_HoldsAsSoonAsItStarts_ThenBecomesThePlacesLight()
    {
        var adventure = Adventure.Parse(Json);
        Assert.Equal(LightLevel.Darkness, adventure.FindScene("cave")!.Light);
        var rules = new FakeRules { Adventures = [adventure] };
        var session = GameSession.Create("test", "Test", rules, rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))),
            Language.French, seed: 7, adventure: adventure);
        var provider = new ScriptedProvider([
            GmIn("Le village", "Le moulin grince.", new { type = "change_location", location = "Moulin", description = "Un vieux moulin." }),
            GmIn("La grotte", "Vous partez vers la grotte."),
            "Résumé du village.",
            GmIn("La grotte", "Vous entrez dans la grotte."),
            // The GM says the cave is lit: the scene's own light wins the first time.
            GmIn("La grotte", "Il fait noir comme dans un four.", new { type = "change_location", location = "Grotte", description = "Humide.", light = "lumière vive" }),
            GmIn("La grotte", "Vous allumez les braseros.", new { type = "update_location", name = "Grotte", description = "", state = "inchangé", light = "lumière vive" }),
        ]);
        var engine = new GameEngine(session, rules, provider);
        var character = (FakeCharacter)engine.Character;
        await engine.StartAsync();
        Assert.Equal(new Surroundings("moulin", LightLevel.Bright), character.Surroundings with { Time = null });

        await engine.PlayAsync("Je vais à la grotte.");
        // Not moved yet (still at the mill): the scene's light already holds.
        Assert.Equal("cave", engine.Session.Adventure!.SceneId);
        Assert.Equal(LightLevel.Darkness, engine.CurrentLight);
        Assert.Equal(LightLevel.Bright, engine.Session.World.CurrentLocation!.Light);
        Assert.Equal(new Surroundings("moulin", LightLevel.Darkness), character.Surroundings with { Time = null });
        var request = provider.Requests[^1];
        Assert.Contains("Lumière : ténèbres (sauf source de lumière du personnage ou du lieu)", request.Messages[0].Content);
        Assert.EndsWith("Ana ne voit rien.", request.Messages[^1].Content);

        await engine.PlayAsync("J'avance à tâtons.");
        var cave = engine.Session.World.CurrentLocation!;
        Assert.Equal("Grotte", cave.Name);
        Assert.Equal(LightLevel.Darkness, cave.Light);
        Assert.Equal("cave", engine.Session.Adventure.LitScene);
        Assert.Equal(new Surroundings(cave.Id, LightLevel.Darkness), character.Surroundings with { Time = null });

        // Afterwards the GM changes it.
        await engine.PlayAsync("J'allume les braseros.");
        Assert.Equal(LightLevel.Bright, engine.CurrentLight);
        Assert.Equal(new Surroundings(cave.Id, LightLevel.Bright), character.Surroundings with { Time = null });

        // Saved and restored.
        var restored = GameRepository.Deserialize(GameRepository.Serialize(engine.Session));
        Assert.Equal(LightLevel.Bright, restored.World.CurrentLocation!.Light);
        Assert.Equal("cave", restored.Adventure!.LitScene);
    }
}
