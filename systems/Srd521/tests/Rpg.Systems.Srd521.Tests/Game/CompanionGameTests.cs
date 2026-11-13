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

public class CompanionGameTests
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

    private static GameSession NewGame(string tactics = "healer") =>
        GameSession.Create("party", "Le groupe", Rules, Rules.CreateCharacter(FightTests.Thorin()), Language.French, 3, "Un sentier.",
            companions: [new NewCompanion(Rules.CreateCharacter(SpellActionTests.Mira()), tactics)]);

    [Fact]
    public void ANewGame_HasTheCompanion_AsAnNpcFollowingTheCharacter()
    {
        var session = NewGame();
        var companion = Assert.Single(session.Companions);
        Assert.Equal("mira", companion.Id);
        Assert.Equal("healer", companion.Tactics);
        var npc = Assert.Single(session.World.Npcs);
        Assert.Equal(companion.NpcId, npc.Id);
        Assert.True(npc is { Companion: true, Following: true, Met: true, Attitude: NpcAttitude.Friendly });
        Assert.Contains("Clerc niveau 1", npc.Description);

        Assert.Throws<LocalizedException>(() => GameSession.Create("x", "x", Rules, Rules.CreateCharacter(FightTests.Thorin()), Language.French, 1,
            companions: [new NewCompanion(Rules.CreateCharacter(SpellActionTests.Mira()), "berserk")]));
        Assert.Throws<LocalizedException>(() => GameSession.Create("x", "x", Rules, Rules.CreateCharacter(FightTests.Thorin()), Language.French, 1,
            companions: [new NewCompanion(Rules.CreateCharacter(FightTests.Thorin()))]));
    }

    /// <summary>What the character earns, the companion earns: they gain the level too, their choices made for them.</summary>
    [Fact]
    public async Task TheCompanion_SharesTheExperience_AndGainsLevels()
    {
        var session = NewGame();
        var gm = new QueueGm("""{ "narration": "Le village vous acclame.", "actions": [ { "type": "award_xp", "amount": 900, "reason": "Village sauvé" } ] }""");
        var engine = new GameEngine(session, Rules, gm);

        var lines = (await engine.PlayAsync("Je salue la foule.")).Outputs.Select(o => o.Text.French).ToList();

        Assert.Contains(lines, line => line.Contains("Niveau 3 atteint") && line.Contains("Compagnons — Mira : niveau 3."));
        var mira = ((Srd521PlayerCharacter)engine.Companions[0].Character).Sheet;
        Assert.Equal((3, 900), (mira.Level, mira.Experience));
        var evaluation = CharacterEvaluator.Evaluate(mira, Catalog);
        Assert.True(evaluation.IsComplete, string.Join(" ", evaluation.PendingChoices.Select(c => c.ChoiceId)));
        Assert.Equal(["life-domain"], mira.Choices["class.cleric.subclass"]);
        Assert.Equal(evaluation.Stats!.MaxHitPoints, mira.CurrentHitPoints); // the new Hit Points come with the level
        Assert.Contains("Clerc niveau 3", session.World.Npcs.Single().Description);
        // Only the hero has choices to make.
        Assert.NotNull(engine.Character.PendingChoices);
    }

    /// <summary>A wounded party is offered a rest: a Short Rest while a Hit Point Die is left, else a Long Rest.</summary>
    [Fact]
    public void AWoundedParty_IsOfferedARest()
    {
        var hero = (Srd521PlayerCharacter)Rules.CreateCharacter(FightTests.Thorin());
        var mira = (Srd521PlayerCharacter)Rules.CreateCharacter(SpellActionTests.Mira() with { CurrentHitPoints = 3 });
        Assert.Empty(hero.SuggestedInputs);
        _ = new Srd521Party(new Party(hero, [new PartyMember("mira", mira)]));

        var rest = Assert.Single(hero.SuggestedInputs);
        Assert.Equal("Je prends un repos court pour panser les blessures.", rest.French);
        // The rule system hears it as a rest, and the rest decision answers it.
        Assert.NotNull(hero.MissedIntent(rest.French, [], []));
        Assert.NotNull(hero.MissedIntent(rest.English, [], []));
        Assert.Null(hero.MissedIntent(rest.French, [Rules.Decisions(Language.French)[0].Choices[1].Action!], []));

        var spent = (Srd521PlayerCharacter)Rules.CreateCharacter(FightTests.Thorin() with { CurrentHitPoints = 2, ExpendedHitDice = 1 });
        Assert.Equal("I settle down for a night's sleep (long rest).", Assert.Single(spent.SuggestedInputs).English);
        Assert.NotNull(spent.MissedIntent(spent.SuggestedInputs[0].French, [], []));
    }

    [Fact]
    public async Task TheCompanion_FightsAtTheCharactersSide_AndKeepsTheFightsConsequences()
    {
        var session = NewGame();
        var gm = new QueueGm(
            """{ "narration": "Deux gobelins surgissent.", "actions": [ { "type": "start_combat", "monster": "Combattant gobelin", "count": 2, "distance": "au contact" } ] }""",
            """{ "narration": "Le silence retombe ; Mira essuie sa masse.", "actions": [] }""");
        var engine = new GameEngine(session, Rules, gm, options: new GameEngineOptions { NarrateEncounterHighlights = false });

        // The GM sees the companion and how to treat them.
        var lines = (await engine.PlayAsync("J'avance.")).Outputs.Select(o => o.Text.French).ToList();
        var prompt = gm.Requests[0].Messages[0].Content;
        Assert.Contains("Mira (compagnon)", prompt);
        Assert.Contains("Les compagnons du personnage le suivent toujours", prompt);

        Assert.NotNull(engine.Encounter);
        Assert.Contains(engine.Encounter!.View.Participants, p => p.Name.French == "Mira");
        for (int i = 0; i < 40 && engine.Encounter is not null; i++)
            lines.AddRange((await engine.ActAsync("auto")).Outputs.Select(o => o.Text.French));
        Assert.Contains(lines, l => l.Contains("Mira lance") || l.Contains("Mira →"));
        Assert.Null(engine.Encounter);

        var report = Assert.Single(session.Log.OfType<EncounterEnded>()).Report.French;
        Assert.Contains("Mira (compagnon) :", report);
        var mira = (Srd521PlayerCharacter)engine.Companions[0].Character;
        var npc = session.World.Npcs.Single(n => n.Companion);
        Assert.Equal(mira.Summary.French, npc.Description);
        Assert.Equal(mira.IsDead ? NpcStatus.Dead : NpcStatus.Alive, npc.Status);

        // Reloaded, the companion is the same.
        var reloaded = new GameEngine(GameRepository.Deserialize(GameRepository.Serialize(session)), Rules, gm);
        Assert.Equal(mira.Save().GetRawText(), reloaded.Companions[0].Character.Save().GetRawText());
    }

    [Fact]
    public async Task TheGm_CannotSendACompanionAway()
    {
        var session = NewGame();
        var gm = new QueueGm(
            """{ "narration": "Mira s'en va.", "actions": [ { "type": "npc_follow", "name": "Mira", "party": "quitte le personnage" } ] }""",
            """{ "narration": "Mira reste à tes côtés.", "actions": [] }""");
        var engine = new GameEngine(session, Rules, gm);
        await engine.PlayAsync("Mira, rentre au village.");
        var rejected = Assert.Single(session.Log.OfType<GmAnswerRejected>());
        Assert.Contains(rejected.Errors, e => e.Contains("compagnon du personnage"));
        Assert.True(session.World.Npcs.Single(n => n.Companion).Following);
    }

    [Fact]
    public async Task TheCompanion_RestsWithTheCharacter_AndItsTacticsCanBeChanged()
    {
        var session = GameSession.Create("party", "Le groupe", Rules, Rules.CreateCharacter(FightTests.Thorin()), Language.French, 3, "Un sentier.",
            companions: [new NewCompanion(Rules.CreateCharacter(SpellActionTests.Mira() with { CurrentHitPoints = 2 }))]);
        var gm = new QueueGm("""{ "narration": "Vous dormez.", "actions": [ { "type": "rest", "kind": "long" } ] }""");
        var engine = new GameEngine(session, Rules, gm);
        await engine.PlayAsync("Nous dormons.");
        var mira = (Srd521PlayerCharacter)engine.Companions[0].Character;
        Assert.Equal(10, mira.Sheet.CurrentHitPoints);

        engine.SetCompanionTactics("mira", "guardian");
        Assert.Equal("guardian", session.Companions[0].Tactics);
        Assert.Throws<LocalizedException>(() => engine.SetCompanionTactics("mira", "berserk"));
        Assert.Throws<LocalizedException>(() => engine.SetCompanionTactics("pip", "fighter"));
    }

    [Fact]
    public async Task OutOfFights_ACompanionDoesWhatThePlayerAsks_WithTheirOwnSkills()
    {
        var session = NewGame();
        var gm = new QueueGm(
            """{ "narration": "Mira se penche sur les traces.", "actions": [ { "type": "request_check", "by": "Mira", "test": "Perception", "dc": 12, "mode": "normal", "reason": "repérer des traces" } ] }""",
            """{ "narration": "Mira trouve une piste.", "actions": [] }""");
        var engine = new GameEngine(session, Rules, gm);
        var asked = await engine.PlayAsync("Mira, regarde s'il y a des traces.");

        // The GM is offered "by" with the character and the companion.
        var schema = gm.Requests[0].JsonSchema!.Schema.GetRawText();
        Assert.Contains("\"by\"", schema);
        Assert.Contains("\"Mira\"", schema);
        Assert.StartsWith("Mira — ", Assert.Single(session.PendingRolls).Description.French);

        var rolled = await engine.RollAsync();
        var detail = rolled.Outputs.First(o => o.Kind == GameOutputKind.Roll).Text.French;
        Assert.StartsWith("Mira — ", detail);
        // Mira's Perception: Wisdom +3, Proficiency +2 (Thorin's would be +3 in all).
        Assert.Contains("+3 SAG", detail.Replace("Sag", "SAG"));
        Assert.Contains("+2", detail);
    }

    [Fact]
    public async Task ACompanion_HealsTheCharacter_WithTheirOwnSpellSlot()
    {
        var session = GameSession.Create("party", "Le groupe", Rules, Rules.CreateCharacter(FightTests.Thorin() with { CurrentHitPoints = 3 }), Language.French, 3,
            "Un sentier.", companions: [new NewCompanion(Rules.CreateCharacter(SpellActionTests.Mira()))]);
        var gm = new QueueGm(
            """{ "narration": "Mira pose les mains sur tes plaies.", "actions": [ { "type": "cast_spell", "by": "Mira", "spell": "Soins", "target": "Thorin", "mode": "normal" } ] }""",
            """{ "narration": "Tes plaies se referment.", "actions": [] }""");
        var engine = new GameEngine(session, Rules, gm);
        await engine.PlayAsync("Mira, soigne-moi.");
        await engine.RollAsync();

        var thorin = (Srd521PlayerCharacter)engine.Character;
        var mira = (Srd521PlayerCharacter)engine.Companions[0].Character;
        Assert.True(thorin.Sheet.CurrentHitPoints > 3);
        Assert.Equal(1, mira.Sheet.ExpendedUses.GetValueOrDefault(CharacterStats.SpellSlotId(1)));
        Assert.Contains("Thorin +", session.Log.OfType<RollResolved>().Single().Detail.French);
    }

    [Fact]
    public async Task AnActionBySomeoneOutsideTheParty_IsRejected()
    {
        var session = NewGame();
        var gm = new QueueGm(
            """{ "narration": "Bram cherche.", "actions": [ { "type": "request_check", "by": "Bram", "test": "Perception", "dc": 12, "mode": "normal", "reason": "chercher" } ] }""",
            """{ "narration": "Personne ne trouve rien.", "actions": [] }""");
        var engine = new GameEngine(session, Rules, gm);
        await engine.PlayAsync("Bram, cherche.");
        Assert.Contains(Assert.Single(session.Log.OfType<GmAnswerRejected>()).Errors, e => e.Contains("ni le personnage ni un de ses compagnons"));
    }

    [Fact]
    public void WithoutCompanions_ActionsHaveNoActorParameter()
    {
        var session = GameSession.Create("solo", "Seul", Rules, Rules.CreateCharacter(FightTests.Thorin()), Language.French, 3, "Un sentier.");
        var engine = new GameEngine(session, Rules, new QueueGm());
        Assert.DoesNotContain(engine.Actions.SelectMany(a => a.Parameters), p => p.Name == GmAction.ActorParameter);
    }
}
