using Rpg.AI;
using Rpg.Game;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Tests.Combat;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>A game with a companion: what each member of the party does, carries and sees.</summary>
public class PartyGameTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();
    private static readonly Srd521GameRules Rules = new(Catalog);

    /// <summary>A GM answering in order; narrations of decisive moments are empty answers.</summary>
    private sealed class QueueGm(params string[] answers) : ILlmProvider
    {
        private readonly Queue<string> _answers = new(answers);

        public List<LlmRequest> Requests { get; } = [];

        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            var content = request.JsonSchema?.Name == GmResponse.NarrationSchema.Name ? """{ "narration": "…", "actions": [] }""" : _answers.Dequeue();
            return Task.FromResult(new LlmResponse(content, "stop", null));
        }

        public IAsyncEnumerable<string> StreamAsync(LlmRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }

    /// <summary>Thorin with Mira (cleric, a lamp in her pack), in an inn's common room.</summary>
    private static GameSession NewGame(CharacterSheet? hero = null, CharacterSheet? companion = null)
    {
        var session = GameSession.Create("party", "Le groupe", Rules, Rules.CreateCharacter(hero ?? FightTests.Thorin()), Language.French, 3, "Une auberge.",
            companions: [new NewCompanion(Rules.CreateCharacter(companion ?? SpellActionTests.Mira()))]);
        session.World.Locations.Add(new Location { Id = "salle", Name = "Salle commune", Description = "Une salle enfumée." });
        session.World.CurrentLocationId = "salle";
        return session;
    }

    private static Srd521PlayerCharacter Mira(GameEngine engine) => (Srd521PlayerCharacter)engine.Companions[0].Character;

    private static Srd521PlayerCharacter Thorin(GameEngine engine) => (Srd521PlayerCharacter)engine.Character;

    [Fact]
    public async Task ACompanion_PutsDownAndPicksUp_TheirOwnItems()
    {
        var session = NewGame();
        var gm = new QueueGm(
            """{ "narration": "Mira pose sa lampe sur la table.", "actions": [ { "type": "leave_item", "by": "Mira", "item": "Lampe", "quantity": 1, "where": "sur la table" } ] }""",
            """{ "narration": "Mira la reprend.", "actions": [ { "type": "pick_up_item", "by": "Mira", "item": "Lampe", "quantity": 1 } ] }""");
        var engine = new GameEngine(session, Rules, gm);

        var outputs = (await engine.PlayAsync("Mira, pose ta lampe sur la table.")).Outputs.Select(o => o.Text.French).ToList();
        Assert.Contains(outputs, o => o.StartsWith("Mira — Objet laissé à Salle commune : Lampe", StringComparison.Ordinal));
        Assert.DoesNotContain(Mira(engine).Sheet.Inventory, e => e.ItemId == "lamp");
        Assert.Single(session.World.CurrentLocation!.Items, i => i.Name == "Lampe");

        await engine.PlayAsync("Mira, reprends ta lampe.");
        Assert.Contains(Mira(engine).Sheet.Inventory, e => e.ItemId == "lamp");
        Assert.DoesNotContain(Thorin(engine).Sheet.Inventory, e => e.ItemId == "lamp");
        Assert.Empty(session.World.CurrentLocation!.Items);
    }

    [Fact]
    public async Task AnItemGiven_ThenPickedUp_InOneAnswer_IsTakenOnce_WithoutAWarning()
    {
        // Seen with Qwen4: "I pick up Toby's sling" answered with give_item then pick_up_item for the same item.
        var session = NewGame();
        session.World.CurrentLocation!.Items.Add(new PlacedItem("Fronde de Tobie", 1, "dans les ronces"));
        var gm = new QueueGm(
            """{ "narration": "Vous décrochez la fronde.", "actions": [ { "type": "give_item", "by": "Thorin", "item": "Fronde de Tobie", "quantity": 1 }, { "type": "pick_up_item", "by": "Thorin", "item": "Fronde de Tobie", "quantity": 1 } ] }""");
        var engine = new GameEngine(session, Rules, gm);

        var outputs = (await engine.PlayAsync("Je ramasse la fronde de Tobie.")).Outputs;
        Assert.DoesNotContain(outputs, o => o.Kind == GameOutputKind.Warning);
        Assert.Equal(1, Assert.Single(Thorin(engine).Sheet.StoryItems, i => i.Name == "Fronde de Tobie").Quantity);
        Assert.Empty(session.World.CurrentLocation!.Items);
    }

    [Fact]
    public async Task AMemberHandsAnItem_ToAnother()
    {
        var session = NewGame();
        var gm = new QueueGm(
            """{ "narration": "Mira te tend sa lampe.", "actions": [ { "type": "pass_item", "from": "Mira", "to": "Thorin", "item": "Lampe", "quantity": 1 } ] }""");
        var engine = new GameEngine(session, Rules, gm);
        Assert.Contains(engine.Actions, a => a.Type == EngineActions.PassItem);

        var outputs = (await engine.PlayAsync("Mira, passe-moi ta lampe.")).Outputs.Select(o => o.Text.French).ToList();

        Assert.Contains("Mira donne à Thorin : Lampe", outputs);
        Assert.DoesNotContain(Mira(engine).Sheet.Inventory, e => e.ItemId == "lamp");
        Assert.Contains(Thorin(engine).Sheet.Inventory, e => e.ItemId == "lamp");
    }

    [Fact]
    public async Task HandingAnItemOneDoesNotHave_IsSentBack()
    {
        var session = NewGame();
        var gm = new QueueGm(
            """{ "narration": "Thorin tend sa lampe.", "actions": [ { "type": "pass_item", "from": "Thorin", "to": "Mira", "item": "Lampe", "quantity": 1 } ] }""",
            """{ "narration": "Mira te tend sa lampe.", "actions": [ { "type": "pass_item", "from": "Mira", "to": "Thorin", "item": "Lampe", "quantity": 1 } ] }""");
        var engine = new GameEngine(session, Rules, gm);

        await engine.PlayAsync("Échangeons la lampe.");

        Assert.Equal(2, gm.Requests.Count);
        Assert.Contains("pass_item", gm.Requests[1].Messages[^1].Content);
        Assert.Contains(Thorin(engine).Sheet.Inventory, e => e.ItemId == "lamp");
    }

    [Fact]
    public void WithoutCompanions_ThereIsNoPassItem_NorActor()
    {
        var session = GameSession.Create("solo", "Seul", Rules, Rules.CreateCharacter(FightTests.Thorin()), Language.French, 3);
        var engine = new GameEngine(session, Rules, new QueueGm());
        Assert.DoesNotContain(engine.Actions, a => a.Type == EngineActions.PassItem);
        Assert.DoesNotContain(engine.Actions.Single(a => a.Type == WorldActions.LeaveItem).Parameters, p => p.Name == GmAction.ActorParameter);
    }

    /// <summary>In the dark, Thorin (a dwarf) sees with Darkvision while Mira sees nothing: the GM is told who sees.</summary>
    [Fact]
    public void TheGm_IsToldWhoSees_InTheDark()
    {
        var session = NewGame();
        session.World.CurrentLocation!.Light = LightLevel.Darkness;
        var engine = new GameEngine(session, Rules, new QueueGm());

        var sight = engine.PartyRules.Describe().French;
        Assert.Contains("Vision du groupe : Thorin voit en Lumière faible (Vision dans le noir", sight);
        Assert.Contains("Mira ne voit rien", sight);
        var situation = engine.PartyRules.Situation.French;
        Assert.StartsWith("Mira ne voit rien (Ténèbres) ; Thorin voit", situation);

        session.World.CurrentLocation.Light = LightLevel.Bright;
        engine = new GameEngine(session, Rules, new QueueGm());
        Assert.DoesNotContain("Vision du groupe", engine.PartyRules.Describe().French);
        Assert.Equal("", engine.PartyRules.Situation.French);
    }

    /// <summary>"le groupe" makes a group check: each member rolls with their own sheet, the party succeeds if half of them do.</summary>
    [Fact]
    public async Task TheWholeParty_MakesAGroupCheck()
    {
        var session = NewGame();
        var gm = new QueueGm(
            """{ "narration": "Vous vous glissez le long du mur.", "roll": "jet de dés", "actions": [ { "type": "request_check", "by": "le groupe", "test": "Discrétion", "dc": 10, "mode": "normal", "reason": "passer sans bruit" } ] }""",
            """{ "narration": "Personne ne vous entend.", "actions": [] }""");
        var engine = new GameEngine(session, Rules, gm);
        var by = engine.Actions.Single(a => a.Type == Srd521GameRules.RequestCheck).Parameters.Single(p => p.Name == GmAction.ActorParameter);
        Assert.Contains("le groupe", by.Schema.ToJsonString());
        Assert.Contains("Perception passive du groupe : ", engine.PartyRules.Describe().French);

        var turn = await engine.PlayAsync("Nous passons sans bruit.");
        Assert.StartsWith("Test de groupe — ", Assert.Single(turn.PendingRolls).Description.French);
        var roll = (await engine.RollAsync()).Outputs.Single(o => o.Kind == GameOutputKind.Roll).Text.French;

        Assert.StartsWith("Test de groupe — Test de Dextérité (Discrétion) DD 10 : Thorin [Désavantage : Cotte de mailles] : [9, (11)]", roll);
        Assert.Contains("; Mira : [6] +1 Dex +2 Maîtrise = 9 contre DD 10 → échec", roll);
        Assert.Contains("/2 réussites : ", roll);
        Assert.Contains("Test de groupe — ", gm.Requests[^1].Messages[^1].Content);
    }

    /// <summary>Mira alone at night with Tobie (a boy following her) and Varek (a guard: a creature that fights).</summary>
    private static GameSession WithFollowers()
    {
        var session = GameSession.Create("suite", "La suite", Rules, Rules.CreateCharacter(SpellActionTests.Mira() with
        {
            Inventory = [.. SpellActionTests.Mira().Inventory.Where(e => e.ItemId is not ("lamp" or "torch"))],
        }), Language.French, 5, "Une crypte.");
        session.World.Locations.Add(new Location { Id = "crypte", Name = "Crypte", Description = "Noire.", Light = LightLevel.Darkness });
        session.World.CurrentLocationId = "crypte";
        session.World.Npcs.Add(new Npc { Id = "tobie", Name = "Tobie", Description = "Un garçon.", Following = true, LocationId = "crypte" });
        session.World.Npcs.Add(new Npc { Id = "varek", Name = "Varek", Description = "Un garde.", Following = true, LocationId = "crypte", Creature = "guard" });
        return session;
    }

    [Fact]
    public async Task AFollower_CarriesALight_ForTheWholeParty()
    {
        var session = WithFollowers();
        var gm = new QueueGm("""{ "narration": "Tobie allume sa torche.", "actions": [ { "type": "npc_light", "name": "Tobie", "light": "Torche" } ] }""");
        var engine = new GameEngine(session, Rules, gm);
        Assert.Contains("Mira est dans les Ténèbres", engine.PartyRules.Situation.French);
        Assert.Contains("Torche", engine.Actions.Single(a => a.Type == EngineActions.NpcLight).Parameters[1].Schema.ToJsonString());
        Assert.Equal(["Tobie", "Varek"], engine.Party.Followers.Select(f => f.Name));

        var outputs = (await engine.PlayAsync("Tobie, allume ta torche.")).Outputs.Select(o => o.Text.French).ToList();

        Assert.Contains("Tobie porte : Torche (allumée).", outputs);
        Assert.Equal("Torche", session.World.Npcs.Single(n => n.Id == "tobie").Light);
        Assert.Equal("", engine.PartyRules.Situation.French);
        Assert.Contains("Torche (Tobie)", engine.Character.Describe().French);
        Assert.Contains("Tobie (Torche allumée)", GmPrompts.Party(session.World, Language.French, []));
    }

    [Fact]
    public async Task ACompanion_HasNoNpcLight_AndAnNpcNotFollowing_NeitherDoes()
    {
        var session = NewGame();
        session.World.Npcs.Add(new Npc { Id = "bram", Name = "Bram", Description = "Un aubergiste.", LocationId = "salle" });
        var gm = new QueueGm(
            """{ "narration": "…", "actions": [ { "type": "npc_light", "name": "Mira", "light": "Torche" }, { "type": "npc_light", "name": "Bram", "light": "Torche" } ] }""",
            """{ "narration": "Rien.", "actions": [] }""");
        var engine = new GameEngine(session, Rules, gm);
        await engine.PlayAsync("Éclairez-moi.");
        var correction = gm.Requests[1].Messages[^1].Content;
        Assert.Contains("Mira est un compagnon", correction);
        Assert.Contains("Bram n'accompagne pas le personnage", correction);
    }

    [Fact]
    public async Task AFollowerWithACreature_FightsAtThePartysSide_AndTheirTorchLightsTheFight()
    {
        var session = WithFollowers();
        session.World.Npcs.Single(n => n.Id == "varek").Light = "Torche";
        var gm = new QueueGm("""{ "narration": "Des gobelins surgissent !", "roll": "combat", "actions": [ { "type": "start_combat", "monster": "Combattant gobelin", "count": 1, "distance": "proche" } ] }""");
        var engine = new GameEngine(session, Rules, gm);

        await engine.PlayAsync("J'avance.");

        var encounter = Assert.IsType<Srd521Encounter>(engine.Encounter);
        var varek = Assert.Single(encounter.Fight.Allies);
        Assert.Equal("Varek", varek.Npc);
        Assert.Contains(encounter.Fight.Lights, x => x.Name.French == "Torche (Varek)");
        Assert.Contains(encounter.View.Participants, p => p.Name.French == "Varek : Garde" && p.IsPlayer && p.State.French.StartsWith("accompagnant", StringComparison.Ordinal) && p.State.French.Contains("CA 16", StringComparison.Ordinal));
        Assert.Empty(encounter.Fight.Bystanders); // Tobie has no light
        // Saved and loaded with the game.
        var reloaded = new GameEngine(session, Rules, new QueueGm());
        Assert.Single(((Srd521Encounter)reloaded.Encounter!).Fight.Allies);
    }

    [Fact]
    public void FightingFollowers_RaiseThePartysBudget()
    {
        var alone = WithFollowers();
        alone.World.Npcs.RemoveAll(n => n.Id == "varek");
        var budget = new GameEngine(alone, Rules, new QueueGm()).PartyRules.Describe().French;
        var withGuard = new GameEngine(WithFollowers(), Rules, new QueueGm()).PartyRules.Describe().French;
        Assert.Equal("Accompagnants (PNJ qui suivent, joués par le moteur en combat) : Tobie (ne combat pas).", budget);
        Assert.Contains("Varek (Garde, combat aux côtés du groupe)", withGuard);
        var hero = (Srd521PlayerCharacter)new GameEngine(WithFollowers(), Rules, new QueueGm()).Character;
        var fight = GmAction.Create(Srd521GameRules.StartCombat, new { monster = "Combattant gobelin", count = 2, distance = "proche" });
        Assert.Null(hero.Validate(fight));
        var soloHero = (Srd521PlayerCharacter)new GameEngine(alone, Rules, new QueueGm()).Character;
        Assert.NotNull(soloHero.Validate(GmAction.Create(Srd521GameRules.StartCombat, new { monster = "Combattant gobelin", count = 3, distance = "proche" })));
    }

    /// <summary>harvest-requiem's guards have a creature: introduced by the GM, they can follow the character and fight.</summary>
    [Fact]
    public async Task AnAdventureNpcWithACreature_KeepsItWhenIntroduced()
    {
        var adventure = Rules.Adventures.Single(a => a.Id == "harvest-requiem");
        Assert.Equal("guard", adventure.FindNpc("guard-aldric")!.Creature);
        var broken = adventure with { Npcs = [.. adventure.Npcs.Select(n => n.Id == "guard-aldric" ? n with { Creature = "dragon" } : n)] };
        Assert.Contains(broken.Validate(Rules), e => e.Contains("NPC \"guard-aldric\""));

        var session = GameSession.Create("siege", "Le siège", Rules, Rules.CreateCharacter(FightTests.Thorin()), Language.French, 3, adventure: adventure);
        var gm = new QueueGm("""{ "narration": "Aldric vous salue.", "actions": [ { "type": "create_npc", "name": "Aldric", "description": "Un garde.", "attitude": "amical" }, { "type": "npc_follow", "name": "Aldric", "party": "rejoint le personnage" } ], "scene": "Le tocsin dans la brume", "check": "aucun", "fight": "aucun", "rewards": [] }""");
        var engine = new GameEngine(session, Rules, gm);
        await engine.PlayAsync("Je demande à Aldric de m'accompagner.");

        var aldric = session.World.FindNpc("Aldric")!;
        Assert.Equal("guard", aldric.Creature);
        Assert.Contains(engine.Party.Fighters, f => f.Name == "Aldric");
    }

    /// <summary>Find Steed: the Otherworldly Steed joins the party as a follower who fights; cast again, it replaces the first.</summary>
    [Fact]
    public async Task FindSteed_SummonsAFollowerWhoFights()
    {
        var (raised, _) = Advancement.Apply(Pregenerated.OfClass("paladin")! with { Experience = 6500 }, Catalog);
        raised = Builds.Complete(raised, Catalog);
        Assert.Equal(5, raised.Level);
        var session = GameSession.Create("steed", "Le destrier", Rules, Rules.CreateCharacter(raised), Language.French, 3, "Une plaine.");
        var cast = """{ "narration": "Une monture apparaît.", "actions": [ { "type": "cast_spell", "spell": "Appel de destrier", "target": "soi", "mode": "normal" } ] }""";
        var gm = new QueueGm(cast, cast,
            """{ "narration": "Des gobelins !", "roll": "combat", "actions": [ { "type": "start_combat", "monster": "Combattant gobelin", "count": 1, "distance": "proche" } ] }""");
        var engine = new GameEngine(session, Rules, gm);

        var outputs = (await engine.PlayAsync("J'appelle mon destrier.")).Outputs.Select(o => o.Text.French).ToList();

        Assert.Contains(outputs, o => o.Contains("La monture rejoint le groupe", StringComparison.Ordinal));
        var steed = Assert.Single(engine.Party.Followers);
        Assert.Equal($"Monture de {raised.Name}", steed.Name);
        Assert.Equal("otherworldly-steed-2", steed.Creature);
        Assert.DoesNotContain("Monture d’outre-monde", engine.Actions.Single(a => a.Type == Srd521GameRules.StartCombat).Parameters[0].Schema.ToJsonString());

        await engine.PlayAsync("Je l'appelle encore.");
        Assert.Single(engine.Party.Followers);
        Assert.Equal(2, session.World.Npcs.Count(n => n.SourceId == $"summon:find-steed:{raised.Id}"));

        await engine.PlayAsync("J'avance.");
        var fight = Assert.IsType<Srd521Encounter>(engine.Encounter).Fight;
        Assert.Equal("otherworldly-steed-2", Assert.Single(fight.Allies).Monster!.Id);
    }

    /// <summary>An NPC of the world joins the party for good: a sheet generated at the hero's level, a companion like the others.</summary>
    [Fact]
    public async Task AnNpc_IsRecruitedAsACompanion_WithAGeneratedSheet()
    {
        var session = GameSession.Create("recrue", "La recrue", Rules, Rules.CreateCharacter(FightTests.Thorin()), Language.French, 3, "Une auberge.");
        session.World.Locations.Add(new Location { Id = "salle", Name = "Salle commune", Description = "Enfumée." });
        session.World.CurrentLocationId = "salle";
        session.World.Npcs.Add(new Npc { Id = "brune", Name = "Brune", Description = "Une prêtresse errante.", LocationId = "salle", Attitude = NpcAttitude.Friendly });
        session.World.Npcs.Add(new Npc { Id = "grol", Name = "Grol", Description = "Un brigand.", LocationId = "salle", Attitude = NpcAttitude.Hostile });
        var gm = new QueueGm(
            """{ "narration": "Grol ricane.", "actions": [ { "type": "recruit_companion", "name": "Grol", "class": "Guerrier" } ] }""",
            """{ "narration": "Brune accepte de vous suivre.", "actions": [ { "type": "recruit_companion", "name": "Brune", "class": "Clerc" } ] }""");
        var engine = new GameEngine(session, Rules, gm);
        Assert.DoesNotContain(engine.Actions.Single(a => a.Type == Srd521GameRules.RequestCheck).Parameters, p => p.Name == GmAction.ActorParameter);

        var outputs = (await engine.PlayAsync("Brune, voulez-vous vous joindre à nous ?")).Outputs.Select(o => o.Text.French).ToList();

        Assert.Contains("Grol est hostile", gm.Requests[1].Messages[^1].Content);
        Assert.Contains(outputs, o => o.StartsWith("Brune rejoint le groupe comme compagnon : ", StringComparison.Ordinal) && o.Contains("Clerc niveau 1"));
        var brune = Assert.Single(engine.Companions);
        Assert.Equal("brune", brune.Id);
        Assert.Equal("Brune", brune.Name);
        Assert.True(session.World.FindNpc("Brune") is { Companion: true, Following: true });
        Assert.Contains("Brune", engine.Actions.Single(a => a.Type == Srd521GameRules.RequestCheck).Parameters.Single(p => p.Name == GmAction.ActorParameter).Schema.ToJsonString());
        // Saved with the game.
        var reloaded = new GameEngine(session, Rules, new QueueGm());
        Assert.Equal("Brune", Assert.Single(reloaded.Companions).Name);

        var raised = (Srd521PlayerCharacter)Rules.CreateCompanion(Recruit("Osric", "Paladin", 3))!;
        Assert.Equal(3, raised.Sheet.Level);
        Assert.Equal("Osric", raised.Name);
        Assert.Null(Rules.CreateCompanion(Recruit("Osric", "Nécromancien", 3)));
    }

    private static Recruit Recruit(string name, string characterClass, int level, string description = "", string? species = null, string? background = null) =>
        new(name, characterClass, level, description, new Dictionary<string, string>
        {
            [Srd521GameRules.RecruitSpecies] = species ?? "comme sa classe",
            [Srd521GameRules.RecruitBackground] = background ?? "comme sa classe",
        });

    /// <summary>The recruit looks like the NPC: the species and background named, the weapons and armor of their description.</summary>
    [Fact]
    public void ARecruit_HasTheSpeciesBackgroundAndGearOfTheNpc()
    {
        var recruit = (Srd521PlayerCharacter)Rules.CreateCompanion(Recruit("Varek", "Guerrier", 2,
            "Un nain bourru en cotte de mailles, une hache d'armes à la ceinture et un arc long dans le dos.", "Nain", "Criminel"))!;

        Assert.Equal(("dwarf", "criminal", 2), (recruit.Sheet.SpeciesId, recruit.Sheet.BackgroundId, recruit.Sheet.Level));
        Assert.Contains(recruit.Sheet.Inventory, e => e.ItemId == "chain-mail" && e.Equipped);
        Assert.Contains(recruit.Sheet.Inventory, e => e.ItemId == "battleaxe" && e.Equipped);
        Assert.Contains(recruit.Sheet.Inventory, e => e.ItemId == "longbow");
        Assert.Empty(CharacterEvaluator.Evaluate(recruit.Sheet, Catalog).Errors);
        Assert.Equal(CharacterEvaluator.Evaluate(recruit.Sheet, Catalog).Stats!.MaxHitPoints, recruit.Sheet.CurrentHitPoints);

        // A species the GM names wrong is refused with the list; "as their class" keeps the pregenerated character's.
        Assert.NotNull(Rules.ValidateRecruit(Recruit("Varek", "Guerrier", 2, species: "Orque")));
        Assert.Null(Rules.ValidateRecruit(Recruit("Varek", "Guerrier", 2)));
        var plain = (Srd521PlayerCharacter)Rules.CreateCompanion(Recruit("Varek", "Guerrier", 1))!;
        Assert.Equal(Pregenerated.OfClass("fighter")!.SpeciesId, plain.Sheet.SpeciesId);
    }

    [Fact]
    public async Task TheContinuityNet_KnowsWhatTheCompanionsCarry()
    {
        var session = NewGame();
        var gm = new QueueGm(
            """{ "narration": "Mira pose sa lampe sur la table.", "actions": [] }""",
            """{ "intents": [ { "by": "Mira", "text": "poser sa lampe sur la table", "kind": "give", "order": "none" } ] }""",
            """{ "narration": "Mira pose sa lampe sur la table.", "actions": [ { "type": "leave_item", "by": "Mira", "item": "Lampe", "quantity": 1, "where": "sur la table" } ] }""");
        var engine = new GameEngine(session, Rules, gm, options: new GameEngineOptions { ReadIntents = true });

        await engine.PlayAsync("Mira pose sa lampe sur la table.");

        Assert.Equal(3, gm.Requests.Count);
        Assert.Contains("Lampe", gm.Requests[2].Messages[^1].Content);
        Assert.DoesNotContain(Mira(engine).Sheet.Inventory, e => e.ItemId == "lamp");
    }

    /// <summary>The transfer of the previous message sent again: asked about, unless this message gives something too.</summary>
    [Theory]
    [InlineData("search", 1)]
    [InlineData("give", 2)]
    public async Task ATransferSentAgainWithTheNextMessage_IsAskedAbout(string kind, int handedOver)
    {
        const string pass = """{ "narration": "Mira donne une ration au chien.", "actions": [ { "type": "take_item", "by": "Mira", "item": "Rations", "quantity": 1 } ] }""";
        static string Kinds(string of) => $$"""{ "intents": [ { "by": "Thorin", "text": "les rations", "kind": "{{of}}", "order": "none" } ] }""";
        const string without = """{ "narration": "Tu fouilles les sacs éventrés.", "actions": [] }""";
        var gm = new QueueGm([pass, Kinds("give"), pass.Replace("Mira donne une ration au chien.", "Tu fouilles les sacs éventrés."), Kinds(kind), without]);
        var engine = new GameEngine(NewGame(), Rules, gm, options: new GameEngineOptions { ReadIntents = true });

        await engine.PlayAsync("Mira, donne une ration au chien.");
        await engine.PlayAsync("Je fouille les sacs.");

        Assert.Equal(handedOver, engine.Session.Log.OfType<ActionApplied>().Count(e => e.Type == "take_item"));
        Assert.Equal(kind == "search" ? 5 : 4, gm.Requests.Count);
    }
}
