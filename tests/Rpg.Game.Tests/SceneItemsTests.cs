using System.Text.Json;
using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>Items written in the content (world places, adventure scenes): visible, hidden, found by searching or by a planned check.</summary>
public class SceneItemsTests
{
    private const string Json = """
        {
          "id": "items-adventure",
          "title": { "fr": "Le moulin", "en": "The mill" },
          "summary": { "fr": "Un moulin.", "en": "A mill." },
          "hook": { "fr": "Un moulin abandonné.", "en": "An abandoned mill." },
          "background": { "fr": "Le meunier a fui.", "en": "The miller fled." },
          "scenes": [
            { "id": "mill", "title": { "fr": "Le moulin", "en": "The mill" }, "goal": { "fr": "Fouiller.", "en": "Search." },
              "notes": { "fr": "Un moulin vide.", "en": "An empty mill." },
              "location": { "name": { "fr": "Moulin", "en": "Mill" }, "description": { "fr": "Vide.", "en": "Empty." } },
              "items": [
                { "id": "bucket", "name": { "fr": "Seau", "en": "Bucket" }, "spot": { "fr": "près du puits", "en": "by the well" } },
                { "id": "key", "name": { "fr": "Clé rouillée", "en": "Rusty key" }, "spot": { "fr": "sous le paillasson", "en": "under the mat" }, "hidden": true },
                { "id": "purse", "name": { "fr": "Bourse du meunier", "en": "Miller's purse" }, "spot": { "fr": "dans le grenier", "en": "in the loft" }, "hidden": true }
              ],
              "checks": [ { "action": { "fr": "Fouiller le grenier", "en": "Searching the loft" }, "check": { "fr": "Investigation, DD 1", "en": "Investigation, DC 1" },
                            "roll": { "type": "roll", "dc": 1, "reason": "Fouiller le grenier" }, "success": { "fr": "une bourse", "en": "a purse" }, "reveals": [ "purse" ] } ],
              "exits": [ { "scene": "end", "when": { "fr": "Il part.", "en": "They leave." } } ] },
            { "id": "end", "title": { "fr": "La fin", "en": "The end" }, "goal": { "fr": "Rentrer.", "en": "Go home." }, "notes": { "fr": "Fin.", "en": "End." } }
          ]
        }
        """;

    private static readonly Adventure Sample = Adventure.Parse(Json);
    private static readonly FakeRules Rules = new() { Adventures = [Sample] };

    private static GameSession NewSession() =>
        GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))),
            Language.French, seed: 7, adventure: Sample);

    private static string Gm(object answer) => JsonSerializer.Serialize(answer);

    [Fact]
    public void Sample_IsValid_AndBrokenItemsAreReported()
    {
        Assert.Empty(Sample.Validate(Rules));
        var scene = Sample.Scenes[0];
        var broken = Sample with
        {
            Scenes =
            [
                scene with
                {
                    Items = [.. scene.Items, scene.Items[0], new SettingItem("Bad Id", LocalizedText.Invariant("x")), new SettingItem("ghost", LocalizedText.Invariant("x"), Hidden: true)],
                    Checks = [scene.Checks[0] with { Reveals = ["bucket", "nothing"], Roll = null }],
                },
                Sample.Scenes[1],
            ],
        };

        var errors = broken.Validate(Rules);

        Assert.Contains("items-adventure/mill: duplicate item id \"bucket\".", errors);
        Assert.Contains("items-adventure/mill: item id \"Bad Id\" must be a lowercase slug.", errors);
        Assert.Contains("items-adventure/mill: hidden item \"ghost\" needs a \"spot\" (where searching finds it).", errors);
        Assert.Contains("items-adventure/mill: \"Searching the loft\" reveals items but has no roll.", errors);
        Assert.Contains("items-adventure/mill: \"Searching the loft\" reveals \"bucket\", which is not a hidden item of the scene.", errors);
        Assert.Contains("items-adventure/mill: \"Searching the loft\" reveals \"nothing\", which is not a hidden item of the scene.", errors);
    }

    [Fact]
    public async Task SceneItems_LieInThePlaceReached_HiddenOnesAreFound_BySearching_OrByTheirCheck()
    {
        var provider = new ScriptedProvider([
            Gm(new { narration = "Un moulin vide.", actions = new object[] { new { type = "change_location", location = "Moulin", description = "Vide.", light = "inchangée" } }, scene = "Le moulin" }),
            Gm(new { narration = "Sous le paillasson, une clé.", actions = Array.Empty<object>(), scene = "Le moulin" }),
            Gm(new { narration = "", actions = Array.Empty<object>(), scene = "Le moulin", check = "Fouiller le grenier" }),
            Gm(new { narration = "Une bourse dans la paille.", actions = Array.Empty<object>(), scene = "Le moulin", check = "aucun" }),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);

        await engine.StartAsync();
        var mill = engine.Session.World.CurrentLocation!;
        Assert.True(mill.Furnished);
        Assert.Equal(["mill"], engine.Session.Adventure!.Furnished);
        Assert.Equal(3, mill.Items.Count);
        var before = GmPrompts.DescribeWorld(engine.Session.World, Language.French, context: []);
        Assert.Contains("quelque chose sous le paillasson ; quelque chose dans le grenier (test prévu)", before);
        Assert.DoesNotContain("Clé rouillée", before);

        // Searching the mat finds the key; the GM never saw its name before.
        var outcome = await engine.PlayAsync("Je soulève le paillasson.");
        var prompt = provider.Requests[1].Messages[0].Content;
        Assert.Contains("Objets ici, pas sur le personnage (pick_up_item quand il les prend) : Seau (près du puits), Clé rouillée (sous le paillasson)", prompt);
        Assert.Contains("Caché ici (MJ seulement, n'en parle pas", prompt);
        Assert.Contains("quelque chose dans le grenier (test prévu)", prompt);
        Assert.DoesNotContain("Bourse", prompt);
        Assert.Contains("En fouillant, le personnage découvre : Clé rouillée (sous le paillasson).", provider.Requests[1].Messages[^1].Content);
        Assert.Contains(outcome.Outputs, o => o.Text.French == "Découverte : Clé rouillée (sous le paillasson)");
        Assert.False(mill.Items.Single(i => i.Id == "key").Hidden);

        // Searching the loft does not find the purse: its planned check does, when it succeeds.
        await engine.PlayAsync("Je fouille le grenier.");
        Assert.True(mill.Items.Single(i => i.Id == "purse").Hidden);
        var rolled = await engine.RollAsync();
        Assert.False(mill.Items.Single(i => i.Id == "purse").Hidden);
        Assert.Contains("Le test réussi fait découvrir : Bourse du meunier (dans le grenier).", provider.Requests[^1].Messages[^1].Content);
        Assert.Contains(rolled.Outputs, o => o.Text.French == "Découverte : Bourse du meunier (dans le grenier)");
        Assert.Contains(GameHistory.Replay(engine.Session), o => o.Text.French == "Découverte : Clé rouillée (sous le paillasson)");
    }

    [Fact]
    public void WorldPlaces_StartWithTheirItems_AndThePlayerNeverSeesWhatIsHidden()
    {
        var world = new WorldDefinition
        {
            Id = "vale",
            Title = LocalizedText.Invariant("Val"),
            Summary = LocalizedText.Invariant("Val"),
            Description = LocalizedText.Invariant("Val"),
            Locations =
            [
                new SettingLocation
                {
                    Id = "chapel", Name = new("Chapelle", "Chapel"), Description = new("Pierre blonde.", "Pale stone."),
                    Items =
                    [
                        new SettingItem("candles", new("Cierges", "Candles"), new("sur l'autel", "on the altar"), 3),
                        new SettingItem("relic", new("Relique", "Relic"), new("dans la crypte", "in the crypt"), Hidden: true),
                    ],
                },
            ],
        };
        Assert.Empty(world.Validate(Rules));

        var state = WorldState.From(new ResolvedSetting(world, null), Language.French);
        state.CurrentLocationId = "chapel";
        var chapel = state.CurrentLocation!;
        Assert.True(chapel.Furnished);
        Assert.Equal([new PlacedItem("Cierges", 3, "sur l'autel", "candles"), new PlacedItem("Relique", 1, "dans la crypte", "relic", Hidden: true)], chapel.Items);

        var gm = GmPrompts.DescribeWorld(state, Language.French, context: []);
        Assert.Contains("Cierges ×3 (sur l'autel)", gm);
        Assert.Contains("quelque chose dans la crypte", gm);
        Assert.Contains("Les objets notables de ce lieu sont ceux-là : n'en invente pas d'autres de valeur.", gm);
        var player = GmPrompts.DescribeWorld(state, Language.French);
        Assert.DoesNotContain("Caché", player);
        Assert.DoesNotContain("Relique", player);
        // A hidden item cannot be taken before it is found.
        Assert.NotNull(WorldActions.Validate(GmAction.Create(WorldActions.PickUpItem, new { item = "Relique", quantity = 1 }), state));
    }
}
