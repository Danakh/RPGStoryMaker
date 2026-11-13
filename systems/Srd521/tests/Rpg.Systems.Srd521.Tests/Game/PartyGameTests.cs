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
    public async Task AMemberHandsAnItem_ToAnother()
    {
        var session = NewGame();
        var gm = new QueueGm(
            """{ "narration": "Mira te tend sa lampe.", "actions": [ { "type": "pass_item", "from": "Mira", "to": "Thorin", "item": "Lampe", "quantity": 1 } ] }""");
        var engine = new GameEngine(session, Rules, gm);
        Assert.Contains(engine.Actions, a => a.Type == GameEngine.PassItem);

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
        Assert.DoesNotContain(engine.Actions, a => a.Type == GameEngine.PassItem);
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

    [Fact]
    public async Task TheContinuityNet_KnowsWhatTheCompanionsCarry()
    {
        var session = NewGame();
        var gm = new QueueGm(
            """{ "narration": "Mira pose sa lampe sur la table.", "actions": [] }""",
            """{ "narration": "Mira pose sa lampe sur la table.", "actions": [ { "type": "leave_item", "by": "Mira", "item": "Lampe", "quantity": 1, "where": "sur la table" } ] }""");
        var engine = new GameEngine(session, Rules, gm);

        await engine.PlayAsync("Mira pose sa lampe sur la table.");

        Assert.Equal(2, gm.Requests.Count);
        Assert.Contains("Lampe", gm.Requests[1].Messages[^1].Content);
        Assert.DoesNotContain(Mira(engine).Sheet.Inventory, e => e.ItemId == "lamp");
    }
}
