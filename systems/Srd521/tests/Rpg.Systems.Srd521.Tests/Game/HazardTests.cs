using Rpg.AI;
using Rpg.Core.Dice;
using Rpg.Game;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Tests.Combat;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>Dangers outside fights: the GM's hazard action (traps, falls, poison, cold) and end_condition.</summary>
public class HazardTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static Srd521PlayerCharacter Character(CharacterSheet sheet) => (Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(sheet);

    /// <summary>Mira: 10 HP, Dexterity save +1, Constitution save +2.</summary>
    private static Srd521PlayerCharacter Mira(int hitPoints = 10) => Character(SpellActionTests.Mira() with { CurrentHitPoints = hitPoints });

    private static GmAction Hazard(string damage = "aucun", string type = "contondants", string save = "aucun", int dc = 10,
        string onSuccess = "moitié des dégâts", string condition = "aucun", string until = "repos long", string reason = "piège", string targets = "un personnage") =>
        GmAction.Create(Srd521GameRules.Hazard, new { damage, damage_type = type, save, dc, on_success = onSuccess, condition, until, targets, reason });

    [Fact]
    public void CollapsingRoof_IsAPendingRoll_FailedSaveTakesTheDamage()
    {
        var mira = Mira();
        var roof = Hazard("2d10", save: "Dextérité", dc: 13, reason: "éboulement");
        var roll = Assert.IsType<GmRollRequired>(mira.Apply(roof));
        Assert.Equal("Danger : 2d10 contondants, jet de sauvegarde de Dextérité DD 13 (réussite : moitié des dégâts) — éboulement", roll.Description.French);
        Assert.Equal(10, mira.Sheet.CurrentHitPoints);

        var resolution = mira.Roll(roof, new ScriptedRandomSource([3, 4, 2]));
        Assert.False(resolution.Success);
        Assert.Equal(3, mira.Sheet.CurrentHitPoints);
        Assert.Contains("2d10 [3, 4] = 7 → 7 contondants. Mira : PV 3/10.", resolution.Detail.French);
        Assert.Contains("ÉCHEC", resolution.GmReport.French);
    }

    [Fact]
    public void SuccessfulSave_HalvesTheDamage_OrAvoidsItAll()
    {
        var mira = Mira();
        mira.Roll(Hazard("2d10", save: "Dextérité", dc: 13), new ScriptedRandomSource([3, 4, 19]));
        Assert.Equal(7, mira.Sheet.CurrentHitPoints); // 7 halved = 3

        var darts = Hazard("1d6", type: "poison", save: "Dextérité", dc: 13, onSuccess: "aucun effet", reason: "fléchettes empoisonnées");
        var resolution = mira.Roll(darts, new ScriptedRandomSource([5, 19]));
        Assert.True(resolution.Success);
        Assert.Equal(7, mira.Sheet.CurrentHitPoints);
        Assert.Contains("Mira n’est pas affecté.", resolution.Detail.French);
    }

    [Fact]
    public void PoisonedNeedle_InflictsPoisoned_UntilAShortRest_OrEndCondition()
    {
        var mira = Mira();
        var needle = Hazard("1d10", type: "poison", save: "Constitution", dc: 11, condition: "Empoisonné", until: "repos court", reason: "aiguille empoisonnée");
        var resolution = mira.Roll(needle, new ScriptedRandomSource([4, 3]));
        Assert.Equal(6, mira.Sheet.CurrentHitPoints);
        Assert.Contains(Condition.Poisoned, mira.Sheet.ActiveConditions);
        Assert.Contains("Mira subit l’état Empoisonné (1 heure au plus, ou jusqu’au prochain repos court).", resolution.Detail.French);
        Assert.Contains("Empoisonné", mira.Describe().French);

        var rested = Rests.ShortRest(CharacterEvaluator.Evaluate(mira.Sheet, Catalog).Stats!, new ScriptedRandomSource([5]));
        Assert.DoesNotContain(Condition.Poisoned, rested.Sheet.ActiveConditions);
        Assert.Empty(rested.Sheet.Effects);
        Assert.Contains("Fin de l’état : Empoisonné.", rested.Text.French);

        // The GM may end it sooner; a condition the character does not have is refused.
        mira.Roll(needle, new ScriptedRandomSource([4, 3]));
        var end = GmAction.Create(Srd521GameRules.EndCondition, new { condition = "Empoisonné", reason = "le poison se dissipe" });
        Assert.IsType<GmActionApplied>(mira.Apply(end));
        Assert.DoesNotContain(Condition.Poisoned, mira.Sheet.ActiveConditions);
        Assert.Contains("n’a pas l’état Empoisonné", mira.Validate(end)!.French);
    }

    [Fact]
    public void ConditionWithoutSave_IsAppliedAtOnce_AndLastsUntilALongRest()
    {
        var mira = Mira();
        var applied = Assert.IsType<GmActionApplied>(mira.Apply(Hazard(condition: "Entravé", reason: "filet")));
        Assert.Contains("Entravé", applied.Note.French);
        Assert.Contains(Condition.Restrained, mira.Sheet.ActiveConditions);

        var shortRest = Rests.ShortRest(CharacterEvaluator.Evaluate(mira.Sheet, Catalog).Stats!, new ScriptedRandomSource([]));
        Assert.Contains(Condition.Restrained, shortRest.Sheet.ActiveConditions);
        var longRest = Rests.LongRest(CharacterEvaluator.Evaluate(mira.Sheet, Catalog).Stats!);
        Assert.DoesNotContain(Condition.Restrained, longRest.Sheet.ActiveConditions);
    }

    [Fact]
    public void Fall_ToZeroHitPoints_DeathSavesThenWakesUpWithOneHitPoint()
    {
        var mira = Mira(hitPoints: 3);
        var fall = Hazard("1d6", reason: "chute de 3 m");
        Assert.IsType<GmRollRequired>(mira.Apply(fall));
        // 5 damage (2 beyond 0), then Death Saving Throws: success, failure, success, success.
        var resolution = mira.Roll(fall, new ScriptedRandomSource([5, 15, 3, 12, 11]));
        Assert.Null(resolution.Success);
        Assert.False(mira.IsDead);
        Assert.Equal(1, mira.Sheet.CurrentHitPoints);
        Assert.DoesNotContain(Condition.Unconscious, mira.Sheet.ActiveConditions);
        Assert.Contains("tombe Inconscient", resolution.Detail.French);
        Assert.Contains("[15], [3], [12], [11]", resolution.Detail.French);
        Assert.Contains("1d4 heures plus tard avec 1 PV", resolution.GmReport.French);
    }

    [Fact]
    public void Fall_FailedDeathSaves_OrMassiveDamage_Kill()
    {
        var dying = Mira(hitPoints: 3);
        dying.Roll(Hazard("1d6"), new ScriptedRandomSource([5, 1, 4]));
        Assert.True(dying.IsDead);

        var crushed = Mira(hitPoints: 2);
        var resolution = crushed.Roll(Hazard("4d6"), new ScriptedRandomSource([6, 6, 6, 6]));
        Assert.True(crushed.IsDead);
        Assert.Contains("Dégâts massifs", resolution.Detail.French);
        Assert.Equal("Mira est mort.", crushed.Validate(Hazard("1d6"))!.French);
    }

    [Fact]
    public void DwarfResistance_HalvesPoison_AndWinsAHazardOfThatNature()
    {
        var thorin = Character(FightTests.Thorin());
        int max = thorin.Sheet.CurrentHitPoints;
        thorin.Roll(Hazard("2d6", type: "poison"), new ScriptedRandomSource([4, 5]));
        Assert.Equal(max - 4, thorin.Sheet.CurrentHitPoints);

        var fumes = Hazard(type: "poison", save: "Constitution", dc: 15, condition: "Empoisonné", reason: "vapeurs");
        var resolution = thorin.Roll(fumes, new ScriptedRandomSource([]));
        Assert.True(resolution.Success);
        Assert.DoesNotContain(Condition.Poisoned, thorin.Sheet.ActiveConditions);
    }

    [Fact]
    public void ExtremeCold_AddsAnExhaustionLevel_TheSixthKills()
    {
        var mira = Mira();
        var cold = Hazard(type: "froid", save: "Constitution", dc: 10, condition: "Épuisement", reason: "froid extrême");
        mira.Roll(cold, new ScriptedRandomSource([2]));
        Assert.Equal(1, mira.Sheet.ExhaustionLevel);

        var exhausted = Character(SpellActionTests.Mira() with { ExhaustionLevel = 5 });
        exhausted.Apply(Hazard(type: "froid", condition: "Épuisement"));
        Assert.True(exhausted.IsDead);
    }

    [Theory]
    [InlineData("beaucoup", "aucun")]
    [InlineData("30d6", "aucun")]
    [InlineData("aucun", "aucun")]
    [InlineData("aucun", "À terre")]
    public void InvalidHazards_AreRefused(string damage, string condition) =>
        Assert.NotNull(Mira().Validate(Hazard(damage, condition: condition)));

    [Fact]
    public void Hazard_IsOfferedToTheGm_AndAllowedAsAPlannedRoll()
    {
        var hazard = Srd521GameRules.Instance.Actions(Language.English).Single(a => a.Type == Srd521GameRules.Hazard);
        Assert.Equal(["poison", "damage", "damage_type", "save", "dc", "on_success", "condition", "until", "targets", "reason"], hazard.Parameters.Select(p => p.Name));
        Assert.Contains("Exhaustion", hazard.Parameters.Single(p => p.Name == "condition").Schema["enum"]!.AsArray().Select(v => v!.GetValue<string>()));
        Assert.Null(Srd521GameRules.Instance.ValidateRoll(Hazard("2d10", save: "Dextérité", dc: 13)));
        Assert.Contains("Pièges du SRD", Srd521GameRules.Instance.GmGuidelines.French);
    }

    private const string ShaftAdventure = """
        {
          "id": "shaft",
          "title": { "fr": "Le puits", "en": "The shaft" },
          "summary": { "fr": "Un puits.", "en": "A shaft." },
          "hook": { "fr": "Un puits effondré.", "en": "A collapsed shaft." },
          "background": { "fr": "La crypte est en bas.", "en": "The crypt is below." },
          "scenes": [
            { "id": "top", "title": { "fr": "Le puits", "en": "The shaft" }, "goal": { "fr": "Descendre.", "en": "Climb down." },
              "notes": { "fr": "Un puits glissant.", "en": "A slippery shaft." },
              "location": { "name": { "fr": "Puits", "en": "Shaft" }, "description": { "fr": "Étroit.", "en": "Narrow." } },
              "checks": [ { "action": { "fr": "Descendre par le puits", "en": "Climb down the shaft" }, "check": { "fr": "Acrobaties, DD 30", "en": "Acrobatics, DC 30" },
                            "failure": { "fr": "il tombe", "en": "they fall" },
                            "roll": { "type": "request_check", "test": "Acrobatics", "dc": 30, "mode": "normal" },
                            "onFailure": [ { "type": "hazard", "damage": "1d6", "damage_type": "Bludgeoning", "save": "none", "dc": 10, "on_success": "half damage", "condition": "none", "until": "long rest", "targets": "one character" } ] } ],
              "exits": [ { "scene": "end", "when": { "fr": "En bas.", "en": "Below." } } ] },
            { "id": "end", "title": { "fr": "La crypte", "en": "The crypt" }, "goal": { "fr": "Explorer.", "en": "Explore." }, "notes": { "fr": "Fin.", "en": "End." } }
          ]
        }
        """;

    [Fact]
    public void OnFailure_IsValidated_OnlyHazardsAreAccepted()
    {
        var rules = Srd521GameRules.Instance;
        var adventure = Rpg.Game.Adventures.Adventure.Parse(ShaftAdventure);
        Assert.Empty(adventure.Validate(rules));

        var check = adventure.Scenes[0].Checks[0];
        var gold = System.Text.Json.JsonSerializer.SerializeToElement(new { type = "give_money", amount = 5, currency = "po" });
        var broken = adventure with { Scenes = [adventure.Scenes[0] with { Checks = [check with { OnFailure = [gold], Roll = null }] }, adventure.Scenes[1]] };
        var errors = broken.Validate(rules);
        Assert.Contains("shaft/top: \"Climb down the shaft\" has consequences on failure but no roll.", errors);
        Assert.Contains(errors, e => e.Contains("A consequence on failure is a hazard, not give_money."));
    }

    /// <summary>A failed planned check applies its consequence: the engine rolls the hazard at once and tells the GM.</summary>
    [Fact]
    public async Task FailedPlannedCheck_AppliesItsHazard()
    {
        var rules = Srd521GameRules.Instance;
        var adventure = Rpg.Game.Adventures.Adventure.Parse(ShaftAdventure);
        var session = GameSession.Create("puits", "Le puits", rules, rules.CreateCharacter(SpellActionTests.Mira()), Language.French, 3, adventure: adventure);
        var provider = new ScriptedProvider([
            """{ "narration": "Un puits s'ouvre sous vos pieds.", "actions": [], "scene": "Le puits", "check": "aucun" }""",
            """{ "narration": "", "actions": [], "scene": "Le puits", "check": "Descendre par le puits" }""",
            """{ "narration": "Vous glissez et heurtez le fond.", "actions": [], "scene": "Le puits", "check": "aucun" }""",
        ]);
        var engine = new GameEngine(session, rules, provider);
        await engine.StartAsync();
        Assert.Contains("le moteur applique lui-même les dégâts", provider.Requests[0].Messages[0].Content);
        await engine.PlayAsync("Je descends par le puits.");
        Assert.Single(engine.Session.PendingRolls);

        var outcome = await engine.RollAsync();
        var mira = (Srd521PlayerCharacter)engine.Character;
        Assert.InRange(mira.Sheet.CurrentHitPoints, 4, 9);
        Assert.Contains(outcome.Outputs, o => o.Kind == GameOutputKind.Roll && o.Text.French.StartsWith("Danger : 1d6 contondants — Descendre par le puits"));
        Assert.Contains("Issue prévue par l'aventure : il tombe.", provider.Requests[^1].Messages[^1].Content);
        Assert.Contains("Danger : 1d6 contondants", provider.Requests[^1].Messages[^1].Content);
    }

    /// <summary>The whole party failed the check together: the consequence befalls every member.</summary>
    [Fact]
    public async Task FailedGroupCheck_AppliesItsHazard_ToEveryMember()
    {
        var rules = Srd521GameRules.Instance;
        var adventure = Rpg.Game.Adventures.Adventure.Parse(ShaftAdventure);
        var session = GameSession.Create("puits", "Le puits", rules, rules.CreateCharacter(FightTests.Thorin()), Language.French, 3, adventure: adventure,
            companions: [new NewCompanion(rules.CreateCharacter(SpellActionTests.Mira()))]);
        var provider = new ScriptedProvider([
            """{ "narration": "Un puits s'ouvre sous vos pieds.", "actions": [], "scene": "Le puits", "check": "aucun" }""",
            """{ "narration": "Vous descendez ensemble.", "roll": "jet de dés", "actions": [ { "type": "request_check", "by": "le groupe", "test": "Acrobaties", "dc": 30, "mode": "normal", "reason": "Descendre par le puits" } ], "scene": "Le puits", "check": "aucun" }""",
            """{ "narration": "Vous glissez et heurtez le fond.", "actions": [], "scene": "Le puits", "check": "aucun" }""",
        ]);
        var engine = new GameEngine(session, rules, provider);
        await engine.StartAsync();
        await engine.PlayAsync("Nous descendons tous par le puits.");

        var outcome = await engine.RollAsync();

        var dangers = outcome.Outputs.Where(o => o.Kind == GameOutputKind.Roll && o.Text.French.Contains("Danger : 1d6 contondants")).Select(o => o.Text.French).ToList();
        Assert.Equal(2, dangers.Count);
        Assert.Contains(dangers, d => d.StartsWith("Mira — ", StringComparison.Ordinal));
        Assert.True(((Srd521PlayerCharacter)engine.Companions[0].Character).Sheet.CurrentHitPoints < SpellActionTests.Mira().CurrentHitPoints);
    }

    [Theory]
    [InlineData("tour-du-guet-nord", "infiltration", "Repérer un piège dans le couloir bas", "Entravé")]
    [InlineData("harvest-requiem", "descente", "Repérer un piège dans la galerie latérale", "2d10 contondants")]
    public void ShippedTraps_AreSpottedByAPlannedCheck_ElseTheirHazardApplies(string adventureId, string sceneId, string action, string effect)
    {
        var adventure = Srd521GameRules.Instance.Adventures.Single(a => a.Id == adventureId);
        var check = adventure.FindScene(sceneId)!.Checks.Single(c => c.Action.French == action);
        var hazard = new GmAction(Srd521GameRules.Hazard, Assert.Single(check.OnFailure!));
        var roll = Assert.IsType<GmRollRequired>(Mira().Apply(hazard));
        Assert.Contains(effect, roll.Description.French);
        Assert.Contains("jet de sauvegarde de Dextérité", roll.Description.French);
        Assert.Contains("action hazard", adventure.FindScene(sceneId)!.Notes.French);
    }

    /// <summary>
    /// The fight's conditions end with it (Prone, Frightened…): only those inflicted outside fights remain, on the sheet and in
    /// the GM's report.
    /// </summary>
    [Fact]
    public void FightConditions_EndWithTheFight_ThoseOfAHazardRemain()
    {
        var sheet = FightTests.Thorin() with
        {
            ActiveConditions = [Condition.Frightened, Condition.Grappled, Condition.Poisoned],
            Effects = [new TimedEffect(TimedEffect.Of(Condition.Poisoned), EffectEnd.Short)],
        };
        var thorin = Character(sheet);
        var start = GmAction.Create(Srd521GameRules.StartCombat, new { monster = "Rat géant", count = 1, distance = "au contact", surprise = "aucune" });
        var encounter = thorin.StartEncounter([start], new SeededRandomSource(1));
        for (int turn = 0; turn < 50 && !encounter.IsOver; turn++)
            encounter.Act(encounter.AutoCommand!);

        Assert.True(encounter.IsOver);
        Assert.False(thorin.IsDead);
        Assert.Equal([Condition.Poisoned], thorin.Sheet.ActiveConditions);
        Assert.Equal(EffectEnd.Short, Assert.Single(thorin.Sheet.Effects, e => e.Condition == Condition.Poisoned).EndsWith);
        var report = encounter.Report.French;
        Assert.Contains("Empoisonné", report);
        Assert.DoesNotContain("Effrayé", report);
        Assert.DoesNotContain("Agrippé", report);
    }

    [Fact]
    public void Disease_LastsUntilCured_ALongRestDoesNotEndIt()
    {
        var mira = Mira();
        var resolution = mira.Roll(Hazard(type: "poison", save: "Constitution", dc: 30, condition: "Empoisonné", until: "guérison", reason: "fièvre des marais"), new ScriptedRandomSource([2]));
        Assert.Contains("Mira subit l’état Empoisonné (jusqu’à ce qu’on le guérisse).", resolution.Detail.French);
        Assert.Equal(EffectEnd.Cure, Assert.Single(mira.Sheet.Effects).EndsWith);

        var rested = Rests.LongRest(CharacterEvaluator.Evaluate(mira.Sheet, Catalog).Stats!);
        Assert.Contains(Condition.Poisoned, rested.Sheet.ActiveConditions);
        mira.Apply(GmAction.Create(Srd521GameRules.EndCondition, new { condition = "Empoisonné", reason = "le prêtre la soigne" }));
        Assert.Empty(mira.Sheet.ActiveConditions);
        Assert.Empty(mira.Sheet.Effects);
    }

    [Fact]
    public void Suffocation_AddsExhaustion_AllRemovedWhenBreathingAgain()
    {
        var mira = Character(SpellActionTests.Mira() with { ExhaustionLevel = 1 });
        var choking = Hazard(type: "contondants", condition: "Épuisement (asphyxie)", reason: "noyade");
        var applied = Assert.IsType<GmActionApplied>(mira.Apply(choking));
        Assert.Contains("end_condition « Épuisement (asphyxie) »", applied.Note.French);
        mira.Apply(choking);
        Assert.Equal((3, 2), (mira.Sheet.ExhaustionLevel, mira.Sheet.SuffocationExhaustion));

        var breathe = GmAction.Create(Srd521GameRules.EndCondition, new { condition = "Épuisement (asphyxie)", reason = "il remonte à la surface" });
        Assert.Contains("Épuisement 3 → 1", ((GmActionApplied)mira.Apply(breathe)).Note.French);
        Assert.Equal((1, 0), (mira.Sheet.ExhaustionLevel, mira.Sheet.SuffocationExhaustion));
        Assert.NotNull(mira.Validate(breathe));
    }

    [Fact]
    public void ExtremeHeat_IsSavedWithDisadvantage_InHeavyArmor()
    {
        // Mira wears Chain Mail: the 20 is dropped, the 2 kept.
        var mira = Mira();
        var heat = Hazard(type: "feu", save: "Constitution", dc: 10, condition: "Épuisement", reason: "chaleur extrême");
        var resolution = mira.Roll(heat, new ScriptedRandomSource([20, 2]));
        Assert.False(resolution.Success);
        Assert.Equal(1, mira.Sheet.ExhaustionLevel);
        Assert.Contains("chaleur, armures", resolution.Detail.French);
    }

    [Fact]
    public void WholePartyHazard_RollsTheDamageOnce_EachMemberSaves()
    {
        var hero = Mira();
        var companion = Character(SpellActionTests.Mira() with { Id = "mira2", Name = "Brune" });
        _ = new Srd521Party(new Party(hero, [new PartyMember("brune", companion)]));
        var roof = Hazard("2d10", save: "Dextérité", dc: 13, targets: "tout le groupe", reason: "éboulement");
        Assert.Contains("tout le groupe", ((GmRollRequired)hero.Apply(roof)).Description.French);

        // Damage 3 + 4 = 7; Mira fails (2), Brune succeeds (19): 7 and 3.
        var resolution = hero.Roll(roof, new ScriptedRandomSource([3, 4, 2, 19]));
        Assert.Equal((3, 7), (hero.Sheet.CurrentHitPoints, companion.Sheet.CurrentHitPoints));
        Assert.Contains("Mira — ", resolution.Detail.French);
        Assert.Contains("Brune — ", resolution.Detail.French);
        Assert.Contains("Brune — RÉUSSITE.", resolution.GmReport.French);
    }

    [Fact]
    public void NpcHealing_RollsDice_OrRestoresEverything()
    {
        var mira = Mira(hitPoints: 2);
        var priest = GmAction.Create(Srd521GameRules.Heal, new { hit_points = "2d8+3", reason = "le prêtre du temple" });
        Assert.Equal("Soins : 2d8+3 — le prêtre du temple", ((GmRollRequired)mira.Apply(priest)).Description.French);
        var resolution = mira.Roll(priest, new ScriptedRandomSource([1, 2]));
        Assert.Equal(8, mira.Sheet.CurrentHitPoints);
        Assert.Contains("[1, 2] = 6", resolution.Detail.French);

        Assert.IsType<GmActionApplied>(mira.Apply(GmAction.Create(Srd521GameRules.Heal, new { hit_points = "tous", reason = "source sacrée" })));
        Assert.Equal(10, mira.Sheet.CurrentHitPoints);
        Assert.Contains("déjà tous ses points de vie", mira.Validate(priest)!.French);
        Assert.NotNull(Mira(1).Validate(GmAction.Create(Srd521GameRules.Heal, new { hit_points = "beaucoup", reason = "x" })));
    }

    /// <summary>A trap kills the character: the GM narrates the epilogue and the game is over.</summary>
    [Fact]
    public async Task DeathByHazard_EndsTheGame_WithAnEpilogue()
    {
        var rules = Srd521GameRules.Instance;
        var session = GameSession.Create("piege", "Le piège", rules, rules.CreateCharacter(SpellActionTests.Mira() with { CurrentHitPoints = 1 }),
            Language.French, 1, "Une crypte piégée.");
        var provider = new ScriptedProvider([
            """{ "narration": "La crypte s'ouvre devant vous.", "actions": [] }""",
            """{ "narration": "Le plafond s'effondre !", "actions": [{ "type": "hazard", "damage": "20d6", "damage_type": "contondants", "save": "aucun", "dc": 10, "on_success": "moitié des dégâts", "condition": "aucun", "until": "repos long", "targets": "un personnage", "reason": "éboulement" }] }""",
            """{ "narration": "Les pierres recouvrent Mira pour toujours.", "actions": [] }""",
        ]);
        var engine = new GameEngine(session, rules, provider);
        await engine.StartAsync();
        await engine.PlayAsync("J'avance dans la crypte.");
        Assert.Single(engine.Session.PendingRolls);

        var outcome = await engine.RollAsync();
        Assert.True(engine.IsOver);
        Assert.Contains(engine.Session.Log, e => e is CharacterDied);
        Assert.Contains(outcome.Outputs, o => o.Text.French.Contains("Les pierres recouvrent Mira"));
        Assert.Equal(0, provider.RemainingResponses);
    }
}
