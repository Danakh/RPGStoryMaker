using System.Text.Json;
using Rpg.AI;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>The NPCs going along with the character, the items left in places, and the checks of answers forgetting them.</summary>
public class PartyAndItemsTests
{
    private static readonly FakeRules Rules = new();

    private static GmAction Action(string type, object arguments) => GmAction.Create(type, arguments);

    /// <summary>The village and the crypt, linked; Tobie met at the village, where the character is.</summary>
    private static WorldState NewWorld()
    {
        var world = new WorldState { CurrentLocationId = "village" };
        world.Locations.Add(new Location { Id = "village", Name = "Village", Description = "Des chaumières.", Links = [new LocationLink("crypt", "une heure")] });
        world.Locations.Add(new Location { Id = "crypt", Name = "Crypte", Description = "Des niches vides." });
        world.Npcs.Add(new Npc { Id = "tobie", Name = "Tobie", Description = "Un garçon.", LocationId = "village", Attitude = NpcAttitude.Friendly });
        return world;
    }

    private static FakeCharacter Ana(params string[] items) => new(new FakeCharacter.State("Ana", 0, Items: items));

    [Fact]
    public void CreatingAnNpcAlreadyMet_UpdatesThem()
    {
        var world = NewWorld();
        var tobie = world.FindNpc("Tobie")!;
        GmAction Create(string attitude) => Action(WorldActions.CreateNpc, new { name = "Tobie", description = "Un autre garçon.", attitude });

        Assert.Null(WorldActions.Validate(Create("amical"), world));
        Assert.Equal(LocalizedText.Empty, Assert.IsType<GmActionApplied>(WorldActions.Apply(Create("amical"), world)).Note);

        world.CurrentLocationId = "crypt";
        var applied = Assert.IsType<GmActionApplied>(WorldActions.Apply(Create("hostile"), world));

        Assert.Equal("PNJ : Tobie (hostile)", applied.Note.French);
        Assert.Equal(("crypt", NpcAttitude.Hostile, "Un garçon."), (tobie.LocationId, tobie.Attitude, tobie.Description));
        Assert.Single(world.Npcs);
        tobie.Status = NpcStatus.Dead;
        Assert.Equal("Tobie est mort.", WorldActions.Validate(Create("amical"), world)?.French);
    }

    [Fact]
    public void Companions_GoWhereTheCharacterGoes_UntilTheyLeave()
    {
        var world = NewWorld();
        var tobie = world.FindNpc("Tobie")!;
        var joins = Action(WorldActions.NpcFollow, new { name = "Tobie", party = "rejoint le personnage" });

        var applied = Assert.IsType<GmActionApplied>(WorldActions.Apply(joins, world));
        Assert.Equal("Tobie accompagne le personnage", applied.Note.French);
        Assert.True(tobie.Following);
        Assert.Equal(LocalizedText.Empty, Assert.IsType<GmActionApplied>(WorldActions.Apply(joins, world)).Note);

        WorldActions.Apply(Action(WorldActions.Travel, new { to = "Crypte" }), world);
        Assert.Equal("crypt", tobie.LocationId);
        WorldActions.Apply(Action(WorldActions.ChangeLocation, new { location = "Galerie", description = "Une galerie.", light = "inchangée" }), world);
        Assert.Equal("galerie", tobie.LocationId);

        // Sent away: he stays where the character sent him.
        var leaves = Assert.IsType<GmActionApplied>(WorldActions.Apply(Action(WorldActions.NpcFollow, new { name = "Tobie", party = "quitte le personnage" }), world));
        Assert.Equal("Tobie quitte le personnage (reste à : Galerie)", leaves.Note.French);
        WorldActions.Apply(Action(WorldActions.ChangeLocation, new { location = "Village", description = "", light = "inchangée" }), world);
        Assert.Equal("galerie", tobie.LocationId);
        Assert.Empty(world.Party);
    }

    [Fact]
    public void ADeadCompanion_LeavesTheParty_AndCannotJoin()
    {
        var world = NewWorld();
        WorldActions.Apply(Action(WorldActions.NpcFollow, new { name = "Tobie", party = "joins the character" }), world);
        WorldActions.Apply(Action(WorldActions.UpdateNpc, new { name = "Tobie", attitude = "inchangée", status = "mort", note = "" }), world);

        Assert.False(world.FindNpc("Tobie")!.Following);
        Assert.Equal("Tobie est mort.", WorldActions.Validate(Action(WorldActions.NpcFollow, new { name = "Tobie", party = "rejoint le personnage" }), world)?.French);
        Assert.NotNull(WorldActions.Validate(Action(WorldActions.NpcFollow, new { name = "Tobie", party = "peut-être" }), world));
    }

    [Fact]
    public void ThePrompt_ShowsWhoIsWithTheCharacter_AndWhoIsNotHere()
    {
        var world = NewWorld();
        WorldActions.Apply(Action(WorldActions.NpcFollow, new { name = "Tobie", party = "rejoint le personnage" }), world);

        var described = GmPrompts.DescribeWorld(world, Language.French, context: []);
        Assert.Contains("Avec le personnage (le suivent partout) : Tobie", described);
        Assert.Contains("- Tobie [amical, avec le personnage] : Un garçon.", described);
        Assert.Equal("Avec le personnage, ici (Village) : Tobie.", GmPrompts.Party(world, Language.French, []));

        WorldActions.Apply(Action(WorldActions.NpcFollow, new { name = "Tobie", party = "quitte le personnage" }), world);
        Assert.Contains("- Tobie [amical, ici : Village] : Un garçon.", GmPrompts.DescribeWorld(world, Language.French, context: []));
        WorldActions.Apply(Action(WorldActions.Travel, new { to = "Crypte" }), world);
        // Named in the scene but left at the village: the end of the conversation says so.
        Assert.Equal("Aucun PNJ n'accompagne le personnage. Pas ici (ni ne parlent ni n'agissent) : Tobie (Village).",
            GmPrompts.Party(world, Language.French, ["Je renvoie Tobie au village."]));
        Assert.Equal("", GmPrompts.Party(world, Language.French, ["J'entre dans la crypte."]));
    }

    [Fact]
    public void ItemsLeftInAPlace_StayThere_UntilTakenBack()
    {
        var world = NewWorld();
        var ana = Ana("Calice d'argent");
        var holder = new ItemHolder(ana, Language.French);
        var leave = Action(WorldActions.LeaveItem, new { item = "calice d'argent", quantity = 1, where = "sur l'autel" });

        Assert.Equal("pas de corde", WorldActions.Validate(Action(WorldActions.LeaveItem, new { item = "corde", quantity = 1, where = "" }), world, ana)?.French);
        var left = Assert.IsType<GmActionApplied>(WorldActions.Apply(leave, world, items: holder));
        Assert.Equal("Objet laissé à Village : Calice d'argent (sur l'autel)", left.Note.French);
        Assert.Empty(ana.CarriedItems);
        Assert.Equal(new PlacedItem("Calice d'argent", 1, "sur l'autel"), Assert.Single(world.CurrentLocation!.Items));
        Assert.Contains("Objets ici, pas sur le personnage (pick_up_item quand il les prend) : Calice d'argent (sur l'autel)",
            GmPrompts.DescribeWorld(world, Language.French));

        // Elsewhere it cannot be taken back.
        WorldActions.Apply(Action(WorldActions.Travel, new { to = "Crypte" }), world);
        Assert.StartsWith("Aucun objet « calice » dans « Objets ici »",
            WorldActions.Validate(Action(WorldActions.PickUpItem, new { item = "calice", quantity = 1 }), world)?.French);
        WorldActions.Apply(Action(WorldActions.Travel, new { to = "Village" }), world);

        var taken = Assert.IsType<GmActionApplied>(WorldActions.Apply(Action(WorldActions.PickUpItem, new { item = "calice", quantity = 1 }), world, items: holder));
        Assert.Equal("Objet repris : Calice d'argent", taken.Note.French);
        Assert.Empty(world.CurrentLocation!.Items);
        Assert.Equal("Calice d'argent", Assert.Single(ana.CarriedItems).French);
    }

    [Fact]
    public void AnItemGainedThroughTheRules_LeavesThePlace()
    {
        var world = NewWorld();
        world.CurrentLocation!.Items.Add(new PlacedItem("Torche", 2));
        world.CurrentLocation!.Items.Add(new PlacedItem("Calice d'argent"));

        WorldActions.ItemsGained(world, [new ItemCount(new("Torche", "Torch"), 1), new ItemCount(LocalizedText.Invariant("Calice"), 1)], Language.French);

        Assert.Equal([new PlacedItem("Torche", 1)], world.CurrentLocation.Items);
    }

    [Fact]
    public void TheChecks_SpotAnItemPutDownOrTakenBack_WithoutItsAction()
    {
        var world = NewWorld();
        IReadOnlyList<LocalizedText> carried = [LocalizedText.Invariant("Calice d'argent")];
        GmResponse Answer(string narration, IReadOnlyList<string>? remaining = null) => new(narration, []) { Remaining = remaining };

        IReadOnlyList<GmIntent> put = [new("replacer le calice sur l'autel", GmIntent.Give)];
        Assert.StartsWith("le joueur se sépare de « Calice d'argent »", ContinuityChecks.Missed(put, Answer("Vous le posez."), [], world, carried)?.French);
        Assert.Null(ContinuityChecks.Missed(put, Answer("Vous le posez."),
            [Action(WorldActions.LeaveItem, new { item = "Calice d'argent", quantity = 1, where = "" })], world, carried));
        Assert.Null(ContinuityChecks.Missed(put, Answer("…", ["replacer le calice"]), [], world, carried));
        Assert.Null(ContinuityChecks.Missed([new("regarder le calice", GmIntent.Search)], Answer("Il brille."), [], world, carried));
        // An item named after an NPC, whom the player gives something else.
        IReadOnlyList<LocalizedText> kit = [new LocalizedText("Lettre pour Tobie", "Letter for Tobie")];
        Assert.Null(ContinuityChecks.Missed([new("give Tobie the names", GmIntent.Give)], Answer("He listens."), [], world, kit));

        world.CurrentLocation!.Items.Add(new PlacedItem("Calice d'argent"));
        IReadOnlyList<GmIntent> taken = [new("reprendre le calice", GmIntent.Take)];
        Assert.StartsWith("le joueur reprend « Calice d'argent »", ContinuityChecks.Missed(taken, Answer("Voilà."), [], world, [])?.French);
        // Kinds not known: nothing is guessed from the words.
        Assert.Null(ContinuityChecks.Missed(null, Answer("Voilà."), [], world, carried));
    }

    /// <summary>
    /// Sentences of saved games (up to 2026-12-22) that sent the answer back as "X goes along with the character" or "X leaves
    /// the character": whoever is with the character is never guessed from words.
    /// </summary>
    [Theory]
    [InlineData(false, "Follow Tobie's trail into the dark passage", "A thread of grey wool snags on a jagged edge.")]
    [InlineData(false, "Head for the western drain", "Tobie's voice follows you across the wet slate.")]
    [InlineData(true, "Take the southern lane", "You leave the square, Tobie swinging his pole over one shoulder.")]
    [InlineData(true, "Look at the purse", "Tobie's hand stays on the purse while he thinks.")]
    public void WhoGoesAlong_IsNotGuessedFromWords(bool following, string input, string narration)
    {
        var world = NewWorld();
        var npc = world.FindNpc("Tobie")!;
        (npc.Met, npc.Following) = (true, following);

        Assert.Null(ContinuityChecks.Missed([new(input, GmIntent.Other)], new GmResponse(narration, []), [], world, []));
    }

    /// <summary>An item given or taken is looked for in the intents of that kind only.</summary>
    [Fact]
    public void AnItemGivenOrTaken_IsReadInTheKindsOfTheIntents()
    {
        var world = NewWorld();
        IReadOnlyList<LocalizedText> carried = [new("Médaille d'argent", "Silver Medal"), new("Calice d'argent", "Silver Chalice"), new("Registre du sceau", "Register of the Seal")];
        LocalizedText? Check(string text, string kind, params GmAction[] actions) =>
            ContinuityChecks.Missed([new(text, kind)], new GmResponse("…", actions), actions, world, carried);

        // The item named best, not the first one sharing a word.
        Assert.Contains("\"Silver Chalice\"", Check("put the silver chalice back", GmIntent.Give)?.English);
        Assert.Contains("\"Silver Chalice\"", Check("let the chalice fall", GmIntent.Give)?.English);
        Assert.Null(Check("put the silver chalice back", GmIntent.Give,
            Action(WorldActions.LeaveItem, new { item = "Silver Chalice", quantity = 1, where = "" })));
        Assert.Null(Check("look at the seal", GmIntent.Search));
        Assert.Null(Check("show the medal", GmIntent.Talk));
        // Nothing carried is named: nothing to say.
        Assert.Null(Check("give the watchword", GmIntent.Give));

        world.CurrentLocation!.Items.Add(new PlacedItem("Lanterne de cuivre"));
        Assert.StartsWith("le joueur reprend « Lanterne de cuivre »", Check("emporter la lanterne", GmIntent.Take)?.French);
        Assert.Null(Check("regarder la lanterne", GmIntent.Search));
    }

    [Fact]
    public void AnItemPutDownOverThere_WaitsForTheNextScene()
    {
        IReadOnlyList<LocalizedText> carried = [LocalizedText.Invariant("Calice d'argent")];
        var answer = new GmResponse("Vous descendez et posez le calice sur l'autel.", []);

        var remark = ContinuityChecks.Missed([new("rendre le calice", GmIntent.Give)], answer, [], NewWorld(), carried, leaving: true);

        Assert.StartsWith("le joueur veut se séparer de « Calice d'argent », mais ta réponse emmène le personnage ailleurs", remark?.French);
        Assert.Contains("« remaining »", remark!.French);
        Assert.Null(ContinuityChecks.Missed([new("rendre le calice", GmIntent.Give)], answer with { Remaining = ["poser le calice sur l'autel"] },
            [], NewWorld(), carried, leaving: true));
    }

    [Fact]
    public void AnItemLeftElsewhere_CannotBeFoundHere()
    {
        var world = NewWorld();
        world.FindLocation("Crypte")!.Items.Add(new PlacedItem("Calice d'argent", Spot: "sur l'autel"));
        GmResponse Answer(string narration) => new(narration, []);

        var found = ContinuityChecks.Missed([], Answer("Sous une niche, vous le retirez avec précaution : c'est le calice d'argent cabossé."), [], world, []);

        Assert.StartsWith("« Calice d'argent » est resté à Crypte (sur l'autel) et le personnage ne l'a pas", found?.French);
        // Only mentioned, carried anyway, or one of the same kind lies here: nothing to say.
        Assert.Null(ContinuityChecks.Missed([], Answer("Le calice d'argent est resté dans la crypte, sur l'autel."), [], world, []));
        Assert.Null(ContinuityChecks.Missed([], Answer("Vous trouvez le calice d'argent dans votre sac."), [], world,
            [LocalizedText.Invariant("Calice d'argent")]));
        world.CurrentLocation!.Items.Add(new PlacedItem("Calice d'argent"));
        Assert.Null(ContinuityChecks.Missed([], Answer("Vous trouvez le calice d'argent."),
            [Action(WorldActions.PickUpItem, new { item = "Calice d'argent", quantity = 1 })], world, []));
    }

    [Fact]
    public async Task TheEngine_AsksOnce_ThenMovesTheItemToThePlace()
    {
        var session = GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0, Items: ["Calice d'argent"]))), Language.French, seed: 7);
        string Gm(string narration, params object[] actions) => JsonSerializer.Serialize(new { narration, actions });
        var provider = new ScriptedProvider([
            Gm("Une crypte.", new { type = "change_location", location = "Crypte", description = "Un autel nu.", light = "inchangée" }),
            Gm("Vous posez le calice sur l'autel."),
            """{ "intents": [{ "text": "poser le calice sur l'autel", "kind": "give" }] }""",
            Gm("Vous posez le calice sur l'autel.", new { type = "leave_item", item = "Calice d'argent", quantity = 1, where = "sur l'autel" }),
        ]);
        var engine = new GameEngine(session, Rules, provider, options: new GameEngineOptions { ReadIntents = true });

        await engine.StartAsync();
        var outcome = await engine.PlayAsync("Je pose le calice sur l'autel.");

        Assert.Single(engine.Session.Log.OfType<GmAnswerRejected>());
        Assert.Contains("leave_item", provider.Requests[^1].Messages[^1].Content);
        Assert.Contains(outcome.Outputs, o => o.Text.French == "Objet laissé à Crypte : Calice d'argent (sur l'autel)");
        Assert.Empty(((FakeCharacter)engine.Character).CarriedItems);
        Assert.Equal(new PlacedItem("Calice d'argent", 1, "sur l'autel"), Assert.Single(engine.Session.World.CurrentLocation!.Items));
    }
}
