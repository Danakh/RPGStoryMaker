using System.Text.Json;
using Rpg.AI;
using Rpg.Core.Dice;
using Rpg.Game;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Magic;
using Rpg.Systems.Srd521.Tests.Combat;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>Reversible death (milestone 2a): Revivify, Raise Dead, Reincarnate, Gentle Repose, the end of the game and the GM's action.</summary>
public class ResurrectionTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();
    private static readonly Srd521GameRules Rules = new(Catalog);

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

    private static CharacterSheet DeadThorin(int? minutes = 0, Money? purse = null) =>
        FightTests.Thorin() with { Dead = true, CurrentHitPoints = 0, MinutesDead = minutes, Purse = purse ?? Money.Zero };

    private static CharacterSheet RichMira(long gp = 400) => Level3SpellTests.Mira5("spirit-guardians", "dispel-magic") with { Purse = Money.Gp(gp) };

    private static GameEngine Game(CharacterSheet hero, CharacterSheet companion, ILlmProvider? gm = null, ulong seed = 1)
    {
        var session = GameSession.Create("rez", "Retour", Rules, Rules.CreateCharacter(hero), Language.French, seed, "Un temple.",
            companions: [new NewCompanion(Rules.CreateCharacter(companion))]);
        return new GameEngine(session, Rules, gm ?? new QueueGm());
    }

    private static Srd521PlayerCharacter Hero(GameEngine engine) => (Srd521PlayerCharacter)engine.Character;

    private static Srd521PlayerCharacter Mira(GameEngine engine) => (Srd521PlayerCharacter)engine.Companions[0].Character;

    // ───────────── Content ─────────────

    [Fact]
    public void TheResurrectionSpells_AreInTheCatalog_WithTheirComponents()
    {
        var raise = Catalog.Spells["raise-dead"];
        Assert.Equal(("Rappel à la vie", "Raise Dead"), (raise.Name.French, raise.Name.English));
        Assert.Equal((5, SpellCastingTime.Hour, 500), (raise.Level, raise.CastingTime, raise.MaterialCostGp));
        Assert.Equal(["bard", "cleric", "paladin"], raise.Lists);
        var reincarnate = Catalog.Spells["reincarnate"];
        Assert.Equal(("Réincarnation", "Reincarnate"), (reincarnate.Name.French, reincarnate.Name.English));
        Assert.Equal(1000, reincarnate.MaterialCostGp);
        Assert.Equal(300, Catalog.Spells["revivify"].MaterialCostGp);
        Assert.All(new[] { "revivify", "raise-dead", "reincarnate", "gentle-repose" }, id => Assert.True(Resurrection.TargetsDead(Catalog.Spells[id])));
        Assert.All(Fight.SpecialSpellIds.Where(id => id is "revive" or "raise-dead" or "reincarnate" or "gentle-repose"), Assert.NotNull);
    }

    // ───────────── The rules ─────────────

    [Fact]
    public void TheWindows_RunOnTheGameClock_AndGentleReposeStopsIt()
    {
        var revivify = Catalog.Spells["revivify"];
        var raise = Catalog.Spells["raise-dead"];
        var dead = DeadThorin(0);
        Assert.Null(Resurrection.Cannot(dead, revivify));
        dead = Resurrection.Age(dead, 1);
        Assert.NotNull(Resurrection.Cannot(dead, revivify));
        Assert.Null(Resurrection.Cannot(dead, raise));

        var preserved = Resurrection.Preserve(dead);
        preserved = Resurrection.Age(preserved, 9 * Resurrection.DayMinutes);
        Assert.Equal(1, preserved.MinutesDead);
        Assert.Null(Resurrection.Cannot(preserved, raise));
        preserved = Resurrection.Age(preserved, 2 * Resurrection.DayMinutes);
        Assert.Equal(Resurrection.DayMinutes + 1, preserved.MinutesDead);

        Assert.NotNull(Resurrection.Cannot(DeadThorin(null), raise));
        Assert.NotNull(Resurrection.Cannot(DeadThorin(0) with { BecameMonster = "werewolf" }, revivify));
        Assert.NotNull(Resurrection.Cannot(DeadThorin(11 * Resurrection.DayMinutes), raise));
    }

    [Fact]
    public void RaiseDead_GivesAMinus4Penalty_ReducedByEachLongRest()
    {
        var (sheet, note) = Resurrection.Revive(DeadThorin(100) with { ActiveConditions = [global::Rpg.Systems.Srd521.Conditions.Condition.Poisoned], ExhaustionLevel = 2 }, Catalog.Spells["raise-dead"], Catalog, new ScriptedRandomSource());
        Assert.False(sheet.Dead);
        Assert.Equal((1, 4, 1), (sheet.CurrentHitPoints, sheet.D20Penalty, sheet.ExhaustionLevel));
        Assert.DoesNotContain(global::Rpg.Systems.Srd521.Conditions.Condition.Poisoned, sheet.ActiveConditions);
        Assert.Contains("−4", note.French);
        var check = CharacterEvaluator.Evaluate(sheet, Catalog).Stats!.BuildTest(global::Rpg.Systems.Srd521.Checks.D20TestSpec.Check(global::Rpg.Systems.Srd521.Abilities.Ability.Strength, 10));
        var without = CharacterEvaluator.Evaluate(sheet with { D20Penalty = 0 }, Catalog).Stats!.BuildTest(global::Rpg.Systems.Srd521.Checks.D20TestSpec.Check(global::Rpg.Systems.Srd521.Abilities.Ability.Strength, 10));
        Assert.Equal(without.TotalModifier - 4, check.TotalModifier);

        for (int rests = 1; rests <= 4; rests++)
            sheet = Rests.LongRest(CharacterEvaluator.Evaluate(sheet, Catalog).Stats!).Sheet;
        Assert.Equal(0, sheet.D20Penalty);
    }

    [Fact]
    public void Reincarnate_RollsTheNewSpecies_RollingAgainOnAOne()
    {
        // 1d10: a 1 (roll again), then a 5 = Gnome.
        var (sheet, note) = Resurrection.Revive(DeadThorin(100), Catalog.Spells["reincarnate"], Catalog, new ScriptedRandomSource(1, 5));
        Assert.Equal("gnome", sheet.SpeciesId);
        Assert.Contains("Gnome", note.French);
        Assert.Contains("Gnome", note.English);
    }

    // ───────────── The end of the game ─────────────

    [Fact]
    public void ADeadHero_EndsTheGame_OnlyWhenNothingCanBringThemBack()
    {
        // Mira prepares Revivify (level 5 Life Domain) and the party has 400 GP: the game goes on.
        var engine = Game(DeadThorin(0), RichMira());
        Assert.True(Hero(engine).IsDead);
        Assert.False(engine.IsOver);
        var options = ((Srd521Party)engine.PartyRules).BringBackOptions(Hero(engine));
        Assert.Contains(options, o => o.Caster?.Name == "Mira" && o.Spell.Id == "revivify");
        // Raise Dead by a priest costs 2,500 GP (the service and the component): not with 400, yes with 2,600.
        Assert.DoesNotContain(options, o => o.Caster is null);
        var rich = Game(DeadThorin(0), RichMira(2600));
        Assert.Contains(((Srd521Party)rich.PartyRules).BringBackOptions(Hero(rich)), o => o.Caster is null && o.Spell.Id == "raise-dead" && o.CostGp == 2500);

        // A minute later and without coins: nothing can.
        Assert.True(Game(DeadThorin(2), RichMira(0)).IsOver);
        // Coins but past the 10 days, or dead before the clock was kept (an older save).
        Assert.True(Game(DeadThorin(11 * Resurrection.DayMinutes), RichMira()).IsOver);
        Assert.True(Game(DeadThorin(null), RichMira()).IsOver);
        // Alone, nobody can carry the body: the game is over.
        var solo = GameSession.Create("solo", "Seul", Rules, Rules.CreateCharacter(DeadThorin(0) with { Purse = Money.Gp(900) }), Language.French, 1);
        Assert.True(new GameEngine(solo, Rules, new QueueGm()).IsOver);
        // Not dead: nothing to say.
        Assert.False(Game(FightTests.Thorin(), RichMira()).IsOver);
    }

    [Fact]
    public void TheGmIsToldWhoIsDead_AndHowTheyComeBack()
    {
        var engine = Game(DeadThorin(0), RichMira());
        var situation = engine.PartyRules.Situation;
        Assert.Contains("MORT", situation.French);
        Assert.Contains("Retour à la vie (Mira, 300 po)", situation.French);
        Assert.Contains("DEAD", situation.English);
        Assert.Contains("resurrect", situation.English);
    }

    // ───────────── Casting ─────────────

    [Fact]
    public void AMemberCastsRevivify_ThroughTheHeroCommand_PayingTheSlotAndTheComponent()
    {
        var engine = Game(DeadThorin(0), RichMira());
        var view = Hero(engine).View();
        var fallen = view.Sections.First(s => s.Title.English == "The party's dead");
        Assert.Contains(fallen.Entries.Single().Commands, c => c.Command == "resurrect Mira revivify Thorin");

        var note = engine.Character.Command("resurrect Mira revivify Thorin", new ScriptedRandomSource());

        Assert.Contains("Thorin revient à la vie avec 1 point de vie", note.French);
        Assert.False(Hero(engine).IsDead);
        Assert.Equal(1, Hero(engine).Sheet.CurrentHitPoints);
        Assert.Equal(Money.Gp(100), Mira(engine).Sheet.Purse);
        Assert.Equal(1, Mira(engine).Sheet.ExpendedUses[CharacterStats.SpellSlotId(3)]);
        Assert.False(engine.IsOver);
    }

    [Fact]
    public void Revivify_IsRefused_PastItsMinute_OrWithoutTheComponent()
    {
        var late = Game(DeadThorin(2), RichMira());
        var ex = Assert.Throws<LocalizedException>(() => late.Character.Command("resurrect Mira revivify Thorin", new ScriptedRandomSource()));
        Assert.Contains("trop longtemps", ex.Text.French);
        Assert.True(Hero(late).IsDead);

        var poor = Game(DeadThorin(0), RichMira(299));
        var broke = Assert.Throws<LocalizedException>(() => poor.Character.Command("resurrect Mira revivify Thorin", new ScriptedRandomSource()));
        Assert.Contains("300", broke.Text.French);
        Assert.Equal(Money.Gp(299), Mira(poor).Sheet.Purse);
        Assert.Equal(0, Mira(poor).Sheet.ExpendedUses.GetValueOrDefault(CharacterStats.SpellSlotId(3)));
    }

    private static CharacterSheet WithScroll(CharacterSheet sheet, string spell) =>
        sheet with { Inventory = [.. sheet.Inventory, new InventoryEntry(Crafting.ScrollId(spell))] };

    [Fact]
    public void ASpellScroll_RevivesWithoutSlotNorComponent_WhenTheCoinsAreMissing()
    {
        var engine = Game(DeadThorin(0), WithScroll(RichMira(0), "revivify"));
        var view = Hero(engine).View();
        var fallen = view.Sections.First(s => s.Title.English == "The party's dead");
        Assert.Contains(fallen.Entries.Single().Commands, c => c.Label.English.Contains("scroll"));

        var note = engine.Character.Command("resurrect Mira revivify Thorin", new ScriptedRandomSource());

        Assert.Contains("lit le parchemin de Retour à la vie", note.French);
        Assert.False(Hero(engine).IsDead);
        Assert.DoesNotContain(Mira(engine).Sheet.Inventory, e => e.ItemId == Crafting.ScrollId("revivify"));
        Assert.Equal(0, Mira(engine).Sheet.ExpendedUses.GetValueOrDefault(CharacterStats.SpellSlotId(3)));
    }

    [Fact]
    public void ASpellScroll_OfAHigherLevelThanTheReaderCasts_AsksAnAbilityCheck_AndIsLostOnAFailure()
    {
        // Raise Dead (level 5) read by a level 5 Cleric (slots up to level 3): Wisdom check DC 15.
        var failed = Game(DeadThorin(1000), WithScroll(RichMira(0), "raise-dead"));
        Assert.Contains(Hero(failed).Group.BringBackOptions(Hero(failed)), o => o.Scroll && o.Spell.Id == "raise-dead");
        var note = failed.Character.Command("resurrect Mira raise-dead Thorin", new ScriptedRandomSource([1]));
        Assert.Contains("s’efface du parchemin", note.French);
        Assert.True(Hero(failed).IsDead);
        Assert.DoesNotContain(Mira(failed).Sheet.Inventory, e => e.ItemId == Crafting.ScrollId("raise-dead"));

        var worked = Game(DeadThorin(1000), WithScroll(RichMira(0), "raise-dead"));
        worked.Character.Command("resurrect Mira raise-dead Thorin", new ScriptedRandomSource([20]));
        Assert.False(Hero(worked).IsDead);
        Assert.False(worked.IsOver);
    }

    [Fact]
    public void WithoutAScroll_NorCoins_NothingBringsTheHeroBack()
    {
        var engine = Game(DeadThorin(0), RichMira(0));
        Assert.Empty(Hero(engine).Group.BringBackOptions(Hero(engine)));
        Assert.True(engine.IsOver);
    }

    [Fact]
    public async Task ANpcPriest_RaisesTheHero_ByTheGmsAction_ForTheSpellcastingServicesPrice()
    {
        var gm = new QueueGm(
            """{ "narration": "Le prêtre accomplit le rite pendant une heure.", "actions": [ { "type": "resurrect", "target": "Thorin", "spell": "Rappel à la vie", "caster": "priest" } ] }""");
        // Dead for 3 days (past Revivify), the party has 2,600 GP: Raise Dead costs 2,000 GP (level 5) and its 500 GP diamond.
        var engine = Game(DeadThorin(3 * Resurrection.DayMinutes), RichMira(2600), gm);
        Assert.False(engine.IsOver);
        Assert.Contains(engine.Actions, a => a.Type == Srd521GameRules.Resurrect);

        var outputs = (await engine.PlayAsync("Nous portons Thorin au temple.")).Outputs.Select(o => o.Text.French).ToList();

        Assert.Contains(outputs, o => o.Contains("Un prêtre PNJ lance Rappel à la vie sur Thorin") && o.Contains("service et composante"));
        Assert.False(Hero(engine).IsDead);
        Assert.Equal(4, Hero(engine).Sheet.D20Penalty);
        Assert.Equal(Money.Gp(100), Mira(engine).Sheet.Purse);
    }

    [Fact]
    public async Task TheGmCannotRaiseTheDead_WithoutTheMoney()
    {
        // 2,600 GP: enough for Raise Dead (2,500 GP), not for Reincarnate (3,000 GP).
        var gm = new QueueGm(
            """{ "narration": "Le prêtre prie.", "actions": [ { "type": "resurrect", "target": "Thorin", "spell": "Réincarnation", "caster": "priest" } ] }""",
            """{ "narration": "Le prêtre demande son prix.", "actions": [] }""");
        var engine = Game(DeadThorin(3 * Resurrection.DayMinutes), RichMira(2600), gm);

        await engine.PlayAsync("Nous portons Thorin au temple.");

        Assert.True(Hero(engine).IsDead);
        Assert.Contains("Un prêtre demande", gm.Requests[1].Messages[^1].Content);
        Assert.Equal(Money.Gp(2600), Mira(engine).Sheet.Purse);
    }

    // ───────────── Fights ─────────────

    [Fact]
    public void ACompanion_RevivesTheFallenHero_InTheFight_WithoutTheFightEnding()
    {
        var hero = FightTests.Thorin() with { CurrentHitPoints = 1 };
        FightCompanion mira = new("mira", RichMira(), CompanionTactics.Parse("support"));
        var fight = Fight.Start(Catalog, hero, Encounters.Parse(Catalog, "goblin-warrior", CombatRange.Melee), new SeededRandomSource(3), companions: [mira]);
        var player = fight.Player;
        player.HitPoints = 0;
        player.Dead = true;

        Assert.Equal(["Thorin"], fight.Fallen.Select(f => f.Name.French));
        CombatTactics.AutoResolve(fight);

        var log = string.Join("\n", fight.Log.Select(e => e.Text.French));
        Assert.Contains("Mira lance Retour à la vie", log);
        Assert.Contains("Thorin revient à la vie avec 1 point de vie", log);
        Assert.Equal(Money.Gp(100), fight.CompanionOf("mira")!.Sheet.Purse);
    }

    [Fact]
    public void ADeadHero_DoesNotEndTheFight_WhileACompanionStands()
    {
        // Without Revivify (no coins): the companions go on fighting, the fight is lost only when they all are down.
        FightCompanion pip = new("pip", FightTests.Pip(), CompanionTactics.Parse("fighter"));
        var fight = Fight.Start(Catalog, FightTests.Thorin(), Encounters.Parse(Catalog, "goblin-warrior", CombatRange.Melee), new SeededRandomSource(5), companions: [pip]);
        fight.Player.HitPoints = 0;
        fight.Player.Dead = true;
        // The hero's death does not end it: the engine plays on until the companion wins or falls.
        CombatTactics.AutoResolve(fight);
        Assert.True(fight.IsOver);
        Assert.True(fight.Outcome == CombatOutcome.Victory || fight.CompanionOf("pip")!.IsDown);
    }

    [Fact]
    public void ARevivedCombatantState_IsSaved_WithItsDeadRounds()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), Encounters.Parse(Catalog, "goblin-warrior", CombatRange.Melee), new SeededRandomSource(5),
            companions: [new("mira", RichMira(), CompanionTactics.Parse("fighter"))]);
        var mira = fight.CompanionOf("mira")!;
        mira.HitPoints = 0;
        mira.Dead = true;
        mira.DeadRounds = 4;
        var restored = Fight.Restore(Catalog, JsonSerializer.Deserialize<FightState>(JsonSerializer.Serialize(fight.Save(), CharacterSheetJson.Options), CharacterSheetJson.Options)!, new SeededRandomSource(5));
        Assert.Equal(4, restored.CompanionOf("mira")!.DeadRounds);
    }

    // ───────────── Saves ─────────────

    [Fact]
    public void AnOlderSheet_DeadWithoutTheClock_LoadsAsTooOldToBeRaised()
    {
        const string old = """{"id":"t","name":"Thorin","speciesId":"dwarf","backgroundId":"soldier","classId":"fighter","dead":true,"baseAbilityScores":{"strength":15,"dexterity":10,"constitution":14,"intelligence":8,"wisdom":12,"charisma":10}}""";
        var sheet = JsonSerializer.Deserialize<CharacterSheet>(old, CharacterSheetJson.Options)!;
        Assert.True(sheet.Dead);
        Assert.Null(sheet.MinutesDead);
        Assert.Equal(0, sheet.D20Penalty);
        Assert.NotNull(Resurrection.Cannot(sheet, Catalog.Spells["raise-dead"]));
    }
}
