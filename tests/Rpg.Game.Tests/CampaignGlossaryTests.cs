using System.Text.Json;
using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>The campaign glossary: the places and NPCs the character knows of, from the content then through play.</summary>
public class CampaignGlossaryTests
{
    private const string WorldJson = """
        {
          "id": "vale",
          "title": { "fr": "Le Val", "en": "The Vale" },
          "summary": { "fr": "Une vallée.", "en": "A valley." },
          "description": { "fr": "Un val paisible.", "en": "A quiet vale." },
          "known": ["town"],
          "locations": [
            { "id": "town", "kind": "settlement", "name": { "fr": "Moulinet", "en": "Millton" }, "description": { "fr": "Un bourg.", "en": "A town." },
              "links": [ { "to": "tower", "travel": { "fr": "une journée", "en": "a day" } } ] },
            { "id": "mill", "kind": "building", "parent": "town", "name": { "fr": "Le Moulin des Saules", "en": "The Willow Mill" }, "description": { "fr": "Sa roue grince.", "en": "Its wheel creaks." } },
            { "id": "tower", "kind": "site", "name": { "fr": "Tour de Ventbrume", "en": "Windmist Tower" }, "description": { "fr": "Une tour.", "en": "A tower." },
              "secret": { "fr": "Un nécromant y vit.", "en": "A necromancer lives there." } }
          ],
          "npcs": [
            { "id": "mayor", "name": { "fr": "Odile", "en": "Odile" }, "description": { "fr": "La mairesse.", "en": "The mayor." }, "location": "town" },
            { "id": "miller", "name": { "fr": "Bastien", "en": "Bastien" }, "description": { "fr": "Le meunier.", "en": "The miller." }, "location": "mill" },
            { "id": "mage", "name": { "fr": "Maître Aldric Ventbrume", "en": "Master Aldric Windmist" }, "description": { "fr": "Un mage.", "en": "A mage." },
              "location": "tower", "secret": { "fr": "C'est le nécromant.", "en": "He is the necromancer." } }
          ]
        }
        """;

    private const string CampaignJson = """
        {
          "id": "vale-saga",
          "world": "vale",
          "title": { "fr": "La saga du Val", "en": "The Vale Saga" },
          "summary": { "fr": "Une aventure.", "en": "An adventure." },
          "start": "town",
          "known": ["mayor"],
          "adventures": ["rats"]
        }
        """;

    private const string AdventureJson = """
        {
          "id": "rats",
          "world": "vale",
          "title": { "fr": "Les rats", "en": "The rats" },
          "summary": { "fr": "Résumé.", "en": "Summary." },
          "hook": { "fr": "Accroche.", "en": "Hook." },
          "background": { "fr": "Fond.", "en": "Background." },
          "known": ["guard", "cellar", "tower"],
          "npcs": [
            { "id": "guard", "name": { "fr": "Sergent Brac", "en": "Sergeant Brac" }, "description": { "fr": "Un garde.", "en": "A guard." }, "creature": "wolf",
              "secret": { "fr": "Il boit.", "en": "He drinks." } },
            { "id": "thief", "name": { "fr": "Lisette", "en": "Lisette" }, "description": { "fr": "Une voleuse.", "en": "A thief." } }
          ],
          "scenes": [
            { "id": "square", "place": "town", "title": { "fr": "La place", "en": "The square" }, "goal": { "fr": "But.", "en": "Goal." }, "notes": { "fr": "Notes.", "en": "Notes." },
              "npcs": ["guard"], "exits": [ { "scene": "cellar", "when": { "fr": "Quand il descend.", "en": "When he goes down." } } ] },
            { "id": "cellar", "title": { "fr": "La cave", "en": "The cellar" }, "goal": { "fr": "But.", "en": "Goal." }, "notes": { "fr": "Notes.", "en": "Notes." },
              "location": { "name": { "fr": "Cave de l'Hôtel de Ville", "en": "Town Hall Cellar" }, "description": { "fr": "Une cave humide.", "en": "A damp cellar." } },
              "npcs": ["thief"] }
          ]
        }
        """;

    private static readonly WorldDefinition World = JsonSerializer.Deserialize<WorldDefinition>(WorldJson, Adventure.JsonOptions)!;
    private static readonly CampaignDefinition Campaign = JsonSerializer.Deserialize<CampaignDefinition>(CampaignJson, Adventure.JsonOptions)!;
    private static readonly Adventure Rats = Adventure.Parse(AdventureJson);
    private static readonly FakeRules Rules = new() { Adventures = [Rats], Worlds = [World], Campaigns = [Campaign] };
    private static readonly IPlayerCharacter Ana = Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0)));

    private static GameSession NewGame() => GameSession.Create("g", "G", Rules, Ana, Language.French, seed: 1,
        setting: new GameSetting { World = World, Campaign = Campaign, Adventures = [Rats] });

    private static GmAction Action(string type, object parameters) =>
        new(type, JsonSerializer.SerializeToElement(new Dictionary<string, object>(
            JsonSerializer.SerializeToElement(parameters).EnumerateObject().Select(p => new KeyValuePair<string, object>(p.Name, p.Value))) { ["type"] = type }));

    [Fact]
    public void AGame_StartsWithWhatTheWorldTheCampaignAndTheAdventureListAsKnown()
    {
        var glossary = CampaignGlossary.Of(NewGame().World);

        // The starting place is visited; the world's town, the campaign's mayor and the adventure's guard, cellar and tower are known.
        Assert.Equal(["Cave de l'Hôtel de Ville", "Moulinet", "Tour de Ventbrume"], glossary.Places.Select(p => p.Name));
        Assert.Equal(["Odile", "Sergent Brac"], glossary.Npcs.Select(n => n.Name));
        Assert.True(glossary.Places.Single(p => p.Name == "Moulinet") is { Visited: true, Here: true });
        Assert.All(glossary.Npcs, n => Assert.False(n.Met));
        Assert.Null(glossary.Npcs.Single(n => n.Name == "Odile").Attitude);
        // The way between two known places is known.
        Assert.Equal([new GlossaryWay("Tour de Ventbrume", "une journée")], glossary.Places.Single(p => p.Name == "Moulinet").Ways);
    }

    [Fact]
    public void AnAdventureNpcKnownAtStart_IsMetAndGetsItsCreature_WhenTheGmIntroducesIt()
    {
        var session = NewGame();
        var brac = session.World.FindNpc("Sergent Brac")!;
        Assert.True(brac is { Met: false, Known: true, SourceId: "guard", Creature: "wolf", Secret: "Il boit." });

        WorldActions.Apply(Action(WorldActions.CreateNpc, new { name = "Sergent Brac", description = "", attitude = "amical" }), session.World);

        Assert.Same(brac, Assert.Single(session.World.Npcs, n => n.Name == "Sergent Brac"));
        Assert.True(brac.Met);
        Assert.Equal("town", brac.LocationId);
    }

    [Fact]
    public void ASceneHeardOf_IsReachedByItsName_AndLinkedToWhereTheCharacterCameFrom()
    {
        var session = NewGame();
        var cellar = session.World.FindLocation("Cave de l'Hôtel de Ville")!;
        Assert.False(cellar.Visited);

        WorldActions.Apply(Action(WorldActions.ChangeLocation, new { location = "Cave de l'Hôtel de Ville", description = "" }), session.World);

        Assert.Same(cellar, Assert.Single(session.World.Locations, l => l.Name == cellar.Name));
        Assert.True(cellar.Visited);
        Assert.Contains(session.World.LocationById("town")!.Links, k => k.To == cellar.Id);
    }

    [Fact]
    public void ContentKnowingWhatDoesNotExist_IsRefused()
    {
        var world = World with { Known = ["town", "nowhere", "town"] };
        var campaign = Campaign with { Known = ["ghost"] };
        var adventure = Rats with { Known = ["guard", "square", "missing"] };

        Assert.Contains("vale: known \"nowhere\" is neither a place nor an NPC.", world.Validate());
        Assert.Contains("vale: \"town\" listed twice in \"known\".", world.Validate());
        Assert.Contains("vale-saga: known \"ghost\" is neither a place nor an NPC.", campaign.Validate(World, _ => Rats));
        Assert.Equal(["rats: known \"missing\" is neither an NPC of the adventure, a scene with a place, nor a place or NPC of its world."],
            adventure.Validate(Rules, id => id == "vale" ? World : null));
        Assert.Empty(Rats.Validate(Rules, id => id == "vale" ? World : null));
    }

    [Theory]
    [InlineData("Bastien vous salue.", "Bastien")]
    [InlineData("Vous apercevez le Moulin des Saules.", "Le Moulin des Saules")]
    [InlineData("On parle d'Aldric, le mage.", "Maître Aldric Ventbrume")]
    [InlineData("Maître Aldric Ventbrume vous attend.", "Maître Aldric Ventbrume")]
    public void TheNameOfAPlaceOrAnNpc_HeardByThePlayer_EntersTheGlossary(string text, string learned)
    {
        var world = NewGame().World;

        Assert.Equal([learned], CampaignGlossary.Learn(world, text));
        Assert.True((world.FindLocation(learned)?.InGlossary ?? world.FindNpc(learned)!.InGlossary));
    }

    [Theory]
    [InlineData("Un vieux moulin grince près de la rivière.")] // not a name: lowercase
    [InlineData("Ventbrume, dit-on, est maudit.")] // a word shared by a place and an NPC tells neither apart
    [InlineData("bastien n'est pas là.")]
    [InlineData("")]
    public void AMentionThatIsNotAName_TeachesNothing(string text)
    {
        var world = NewGame().World;

        Assert.Empty(CampaignGlossary.Learn(world, text));
        Assert.DoesNotContain(world.Npcs, n => n.Name is "Bastien" or "Maître Aldric Ventbrume" && n.InGlossary);
    }

    [Fact]
    public void WhatIsAlreadyInTheGlossary_IsNotLearnedAgain()
    {
        var world = NewGame().World;

        Assert.Empty(CampaignGlossary.Learn(world, "Odile et Moulinet."));
    }

    [Fact]
    public void TheGlossary_ShowsWhatTheCharacterKnows_NeverTheGmSecrets()
    {
        var world = NewGame().World;
        WorldActions.Apply(Action(WorldActions.CreateNpc, new { name = "Odile", description = "", attitude = "amical" }), world);
        WorldActions.Apply(Action(WorldActions.NpcTold, new { name = "Odile", info = "Le mage de la tour est étrange." }), world);
        WorldActions.Apply(Action(WorldActions.RecordFact, new { fact = "La tour brille la nuit.", about = "Tour de Ventbrume" }), world);
        CampaignGlossary.Learn(world, "Aldric, de la Tour de Ventbrume, est venu au bourg.");

        var glossary = CampaignGlossary.Of(world);

        var odile = glossary.Npcs.Single(n => n.Name == "Odile");
        Assert.True(odile is { Met: true, Attitude: NpcAttitude.Friendly, SeenAt: "Moulinet" });
        Assert.Equal(["Le mage de la tour est étrange."], odile.Told);
        var aldric = glossary.Npcs.Single(n => n.Name == "Maître Aldric Ventbrume");
        // Heard of, not met: neither attitude nor where he is.
        Assert.True(aldric is { Met: false, Attitude: null, SeenAt: null });
        var tower = glossary.Places.Single(p => p.Name == "Tour de Ventbrume");
        Assert.Equal(["La tour brille la nuit."], tower.Facts);
        Assert.Equal(["Odile"], glossary.Places.Single(p => p.Name == "Moulinet").Npcs);
        var shown = JsonSerializer.Serialize(glossary);
        Assert.DoesNotContain("nécromant", shown);
        Assert.DoesNotContain("Il boit", shown);
    }

    [Fact]
    public void TheGmPrompt_SaysWhatTheCharacterHasHeardOf()
    {
        var world = NewGame().World;

        var prompt = GmPrompts.DescribeWorld(world, Language.French);

        Assert.Contains("- Odile [indifférent, Moulinet, connu de nom] : La mairesse.", prompt);
        Assert.Contains("- Bastien [indifférent, Le Moulin des Saules] : Le meunier.", prompt);
        Assert.Contains("Autres PNJ du monde : Sergent Brac (connu de nom)", prompt);
        Assert.Contains("Cave de l'Hôtel de Ville (connu de nom)", prompt);
        Assert.Contains("Tour de Ventbrume (une journée, connu du personnage, pas encore visité)", prompt);
    }

    [Fact]
    public async Task TheEngine_AddsTheNamesOfTheNarration_AndTellsThePlayer()
    {
        var session = NewGame();
        var provider = new ScriptedProvider([JsonSerializer.Serialize(new
        {
            narration = "Odile hausse les épaules : « Demandez à Bastien, au Moulin des Saules. »",
            actions = Array.Empty<object>(),
        })]);
        var engine = new GameEngine(session, Rules, provider);

        var outcome = await engine.PlayAsync("Je demande qui a vu les rats.");

        Assert.Contains(outcome.Outputs, o => o.Text.French == "Glossaire de campagne : Le Moulin des Saules, Bastien");
        Assert.True(session.World.FindNpc("Bastien")!.Known);
        Assert.Contains(GameHistory.Replay(session), o => o.Text.English == "Campaign glossary: Le Moulin des Saules, Bastien");
        Assert.Contains("glossaire des lieux et PNJ", provider.Requests[0].Messages[0].Content);
    }
}
