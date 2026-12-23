using System.Text.Json;
using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>What NPCs know, told the character and how they relate; places that change.</summary>
public class NpcMemoryTests
{
    [Fact]
    public void AShortenedName_FindsTheOnlyNpcWhoseNameHoldsIt()
    {
        var world = new WorldState();
        world.Npcs.Add(new Npc { Id = "pell", Name = "Pell le colporteur", Description = "x" });
        world.Npcs.Add(new Npc { Id = "roderic", Name = "Capitaine Roderic", Description = "x" });
        world.Npcs.Add(new Npc { Id = "smith", Name = "Jean le forgeron", Description = "x" });
        world.Npcs.Add(new Npc { Id = "miller", Name = "Jean le meunier", Description = "x" });

        Assert.Equal("pell", world.FindNpc("Pell")?.Id);
        Assert.Equal("roderic", world.FindNpc("roderic")?.Id);
        Assert.Null(world.FindNpc("Jean")); // two of them: a new NPC
        Assert.Null(world.FindNpc("Pell le marchand"));
        Assert.Equal("Pell le colporteur", Assert.Single(world.Npcs, n => n.Id == "pell").Name);
    }

    /// <summary>Numbered NPCs ("Bandit (2)", "Bandit (3)") are different people: numbers are not dropped like short words.</summary>
    [Fact]
    public void ANumberInTheName_TellsNpcsApart()
    {
        var world = new WorldState();
        world.Npcs.Add(new Npc { Id = "bandit-2", Name = "Bandit (2)", Description = "x" });

        Assert.Null(world.FindNpc("Bandit (3)"));
        Assert.Equal("bandit-2", world.FindNpc("Bandit 2")?.Id);
        Assert.Equal("bandit-2", world.FindNpc("Bandit")?.Id);
    }

    private const string WorldJson = """
        {
          "id": "vale",
          "title": { "fr": "Le Val", "en": "The Vale" },
          "summary": { "fr": "Une vallée.", "en": "A valley." },
          "description": { "fr": "Un val paisible.", "en": "A quiet vale." },
          "locations": [
            { "id": "town", "kind": "settlement", "name": { "fr": "Moulinet", "en": "Millton" }, "description": { "fr": "Un bourg.", "en": "A town." } },
            { "id": "mill", "kind": "building", "parent": "town", "name": { "fr": "Le moulin", "en": "The mill" }, "description": { "fr": "Sa roue grince.", "en": "Its wheel creaks." } }
          ],
          "npcs": [
            { "id": "mayor", "name": { "fr": "Odile", "en": "Odile" }, "description": { "fr": "La mairesse.", "en": "The mayor." }, "location": "town",
              "relations": [ { "npc": "miller", "relation": { "fr": "son frère", "en": "her brother" } } ] },
            { "id": "miller", "name": { "fr": "Bastien", "en": "Bastien" }, "description": { "fr": "Le meunier.", "en": "The miller." }, "location": "mill" }
          ]
        }
        """;

    private static readonly WorldDefinition World = JsonSerializer.Deserialize<WorldDefinition>(WorldJson, Adventure.JsonOptions)!;
    private static readonly FakeRules Rules = new() { Worlds = [World] };

    private static WorldState NewWorld() => WorldState.From(new ResolvedSetting(World, null), Language.French);

    private static GmAction Action(string type, object arguments) => GmAction.Create(type, arguments);

    private static IPlayerCharacter Ana => Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0)));

    [Fact]
    public void Relations_OfTheWorld_AreCheckedAndCopied()
    {
        Assert.Empty(World.Validate(Rules));
        var broken = World with
        {
            Npcs = [World.Npcs[0] with { Relations = [new SettingRelation("ghost", new("X", "X")), new SettingRelation("mayor", new("X", "X"))] }, World.Npcs[1]],
        };
        Assert.Contains("vale/mayor: relation with unknown NPC \"ghost\".", broken.Validate(Rules));
        Assert.Contains("vale/mayor: relation with itself.", broken.Validate(Rules));

        var world = NewWorld();
        Assert.Equal([new NpcRelation("miller", "son frère")], world.FindNpc("Odile")!.Relations);
    }

    [Fact]
    public void NpcTold_IsRemembered_WithItsScene_Once()
    {
        var world = NewWorld();
        var told = Action(WorldActions.NpcTold, new { name = "Bastien", info = "Le grain a été volé la nuit." });

        Assert.Null(WorldActions.Validate(told, world));
        var applied = Assert.IsType<GmActionApplied>(WorldActions.Apply(told, world, chapter: 1, scene: 3));
        Assert.Equal("Bastien vous a dit : Le grain a été volé la nuit.", applied.Note.French);
        var miller = world.FindNpc("Bastien")!;
        Assert.True(miller.Met);
        Assert.Equal([new NpcTold("Le grain a été volé la nuit.", 1, 3)], miller.Told);
        // Said again: nothing new.
        Assert.Equal(LocalizedText.Empty, Assert.IsType<GmActionApplied>(WorldActions.Apply(told, world, 1, 4)).Note);
        Assert.Single(miller.Told);
    }

    [Fact]
    public void NpcLearns_AndRelations_AreValidated()
    {
        var world = NewWorld();

        Assert.NotNull(WorldActions.Validate(Action(WorldActions.NpcLearns, new { name = "Personne", info = "x" }), world));
        Assert.NotNull(WorldActions.Validate(Action(WorldActions.NpcLearns, new { name = "Odile", info = "" }), world));
        var learned = WorldActions.Apply(Action(WorldActions.NpcLearns, new { name = "Odile", info = "Ana enquête sur le vol." }), world);
        Assert.Equal("Ce que sait Odile : Ana enquête sur le vol.", Assert.IsType<GmActionApplied>(learned).Note.French);
        Assert.Equal(["Ana enquête sur le vol."], world.FindNpc("Odile")!.Knows);

        Assert.NotNull(WorldActions.Validate(Action(WorldActions.NpcRelation, new { name = "Odile", other = "Odile", relation = "elle-même" }), world));
        Assert.NotNull(WorldActions.Validate(Action(WorldActions.NpcRelation, new { name = "Odile", other = "Personne", relation = "x" }), world));
        WorldActions.Apply(Action(WorldActions.NpcRelation, new { name = "Odile", other = "Bastien", relation = "son frère, qu'elle protège" }), world);
        Assert.Equal([new NpcRelation("miller", "son frère, qu'elle protège")], world.FindNpc("Odile")!.Relations);

        // The dead tell and learn nothing more.
        world.FindNpc("Bastien")!.Status = NpcStatus.Dead;
        Assert.Equal("Bastien est mort.", WorldActions.Validate(Action(WorldActions.NpcTold, new { name = "Bastien", info = "x" }), world)!.French);
    }

    [Fact]
    public void UpdateLocation_ChangesOrDestroysAPlace()
    {
        var world = NewWorld();

        Assert.NotNull(WorldActions.Validate(Action(WorldActions.UpdateLocation, new { name = "La tour", description = "", state = "détruit" }), world));
        Assert.NotNull(WorldActions.Validate(Action(WorldActions.UpdateLocation, new { name = "Le moulin", description = "", state = "brûlé" }), world));
        var applied = Assert.IsType<GmActionApplied>(WorldActions.Apply(
            Action(WorldActions.UpdateLocation, new { name = "Le moulin", description = "Des poutres calcinées.", state = "détruit" }), world));
        Assert.Equal("Lieu changé : Le moulin (détruit) — Des poutres calcinées.", applied.Note.French);
        var mill = world.FindLocation("Le moulin")!;
        Assert.True(mill.Destroyed);
        Assert.Equal("Des poutres calcinées.", mill.Description);
        // "unchanged" and "" keep everything: nothing to report.
        Assert.Equal(LocalizedText.Empty, Assert.IsType<GmActionApplied>(WorldActions.Apply(
            Action(WorldActions.UpdateLocation, new { name = "Le moulin", description = "", state = "inchangé" }), world)).Note);

        world.CurrentLocationId = "town";
        var prompt = GmPrompts.DescribeWorld(world, Language.French);
        Assert.Contains("- Le moulin (pas encore visité, détruit) : Des poutres calcinées.", prompt);
    }

    [Fact]
    public void ThePrompt_GivesEachNpcTheirTies_WhatTheyKnow_AndWhatTheySaid()
    {
        var world = NewWorld();
        world.CurrentLocationId = "town";
        WorldActions.Apply(Action(WorldActions.NpcTold, new { name = "Odile", info = "Le pont sera réparé au printemps." }), world, 1, 2);
        WorldActions.Apply(Action(WorldActions.NpcLearns, new { name = "Odile", info = "Ana a vu le voleur." }), world);

        var prompt = GmPrompts.DescribeWorld(world, Language.French);

        Assert.Contains("- Odile [indifférent, ici : Moulinet] : La mairesse. Liens : Bastien (son frère). Sait : Ana a vu le voleur. "
            + "A déjà dit au personnage (s'en souvient, ne le contredit pas) : Le pont sera réparé au printemps (scène 2).", prompt);
    }

    /// <summary>The engine keeps what was said with the scene it was said in, and an old save without these fields still loads.</summary>
    [Fact]
    public async Task TheEngine_RecordsWhatAnNpcSaid_InTheCurrentScene()
    {
        var session = GameSession.Create("g", "G", Rules, Ana, Language.French, seed: 1, setting: new GameSetting { World = World });
        var provider = new ScriptedProvider([JsonSerializer.Serialize(new
        {
            narration = "Odile soupire : « Le pont sera réparé au printemps. »",
            actions = new object[] { new { type = "create_npc", name = "Odile", description = "", attitude = "amical" }, new { type = "npc_told", name = "Odile", info = "Le pont sera réparé au printemps." } },
        })]);
        var engine = new GameEngine(session, Rules, provider);

        var outcome = await engine.PlayAsync("Je demande des nouvelles du pont.");

        Assert.Contains(outcome.Outputs, o => o.Text.French == "Odile vous a dit : Le pont sera réparé au printemps.");
        Assert.Equal([new NpcTold("Le pont sera réparé au printemps.", 1, 1)], session.World.FindNpc("Odile")!.Told);
        Assert.Contains("npc_told", provider.Requests[0].Messages[0].Content);

        var json = System.Text.RegularExpressions.Regex.Replace(GameRepository.Serialize(session), "\"told\"", "\"oldTold\"", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        Assert.Empty(GameRepository.Deserialize(json).World.FindNpc("Odile")!.Told);
    }
}
