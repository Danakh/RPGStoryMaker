using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Tests.Characters;
using Rpg.Systems.Srd521.Tests.Game;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>Grapple and Shove (Unarmed Strike), the Grappler feat, Help, Hide and Search, cover, Influence, Knocking Out.</summary>
public class ManeuverTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    private static Fight Start(CharacterSheet sheet, EnemyGroup enemy, params int[] dice) =>
        Fight.Start(Catalog, sheet, [enemy], new ScriptedRandomSource(dice));

    private static Fight Thorin(params int[] dice) =>
        Start(FightTests.Thorin(), new EnemyGroup("goblin-warrior", 1, CombatRange.Melee), dice);

    private static Fight Restored(Fight fight) =>
        Fight.Restore(Catalog, JsonSerializer.Deserialize<FightState>(JsonSerializer.Serialize(fight.Save(), CharacterSheetJson.Options), CharacterSheetJson.Options)!,
            new ScriptedRandomSource([1]));

    [Fact]
    public void Grapple_NeedsAFreeHand_ThenTheTargetSavesOrIsGrappled_AndIsDraggedAlong()
    {
        // Thorin (STR 17, PB 2: DC 13) against a goblin (DEX save +2 better than STR −1).
        var fight = Thorin(20, 1, /* save */ 5, /* goblin's scimitar */ 2);
        Assert.Contains("main libre", fight.CanGrapple("goblin-warrior")!.French); // the greatsword takes both hands
        fight.Stow("greatsword");
        fight.Grapple("goblin-warrior");

        var goblin = fight.Enemies[0];
        Assert.Contains("Thorin → Combattant gobelin, Lutte : Combattant gobelin, jet de sauvegarde de Dextérité : [5] +2 Dex = 7 contre DD 13 → échec", Text(fight));
        Assert.True(goblin.Conditions.Has(Condition.Grappled));
        Assert.Equal(Fight.HeroId, goblin.GrappledBy);
        Assert.Equal(0, fight.Speed(goblin));
        Assert.True(fight.Player.ActionUsed);
        Assert.Equal(0, fight.Player.AttacksLeft);
        // Retreating drags the goblin: twice the movement (no Fast Wrestler).
        Assert.Equal(50, fight.RetreatCost);
        Assert.Same(goblin, fight.GrappledByOf(fight.Player));

        // Saved and restored with the fight.
        var restored = Restored(fight);
        Assert.Equal(Fight.HeroId, restored.Enemies[0].GrappledBy);

        fight.Release();
        Assert.Null(goblin.GrappledBy);
        Assert.False(goblin.Conditions.Has(Condition.Grappled));
        Assert.Contains("n’est plus Agrippé (lâché)", Text(fight));
    }

    [Fact]
    public void Grapple_AGrappledCreature_AttacksOthersThanTheGrapplerWithDisadvantage_AndEscapesWhenItCantFight()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("goblin-warrior", 1, CombatRange.Melee)], new ScriptedRandomSource([20, 2, 1, /* save */ 1]),
            companions: [new FightCompanion("mira", SpellActionTests.Mira(), CompanionTactics.Default)]);
        fight.Stow("greatsword");
        fight.Grapple("goblin-warrior");
        var goblin = fight.Enemies[0];
        var mira = fight.CompanionOf("mira")!;
        var scimitar = fight.AttacksOf(goblin)[0];

        Assert.Contains(fight.BuildAttack(goblin, scimitar, mira, CombatRange.Melee).AdvantageSources, s => s.Source.French.StartsWith("Agrippé"));
        Assert.DoesNotContain(fight.BuildAttack(goblin, scimitar, fight.Player, CombatRange.Melee).AdvantageSources, s => s.Source.French.StartsWith("Agrippé"));
    }

    [Fact]
    public void Shove_KnocksProne_OrPushesOutOfReach()
    {
        var prone = Thorin(20, 1, /* save */ 3);
        prone.Shove("goblin-warrior", prone: true);
        Assert.True(prone.Enemies[0].Conditions.Has(Condition.Prone));
        Assert.Contains("Bousculade", Text(prone));

        var push = Thorin(20, 1, /* save */ 3);
        push.Shove("goblin-warrior", prone: false);
        Assert.Equal(CombatRange.Near, push.Enemies[0].Range);
        Assert.Contains("est repoussé de 1,50 m, hors d’allonge (proche", Text(push));

        var saved = Thorin(20, 1, /* save */ 18);
        saved.Shove("goblin-warrior", prone: true);
        Assert.False(saved.Enemies[0].Conditions.Has(Condition.Prone));
        Assert.Equal(CombatRange.Melee, saved.Enemies[0].Range);
    }

    [Fact]
    public void Shove_IsOneAttackOfTheAttackAction_AndCommandsWork()
    {
        var fight = Thorin(20, 1, /* save */ 3, /* goblin turn: stands up, attacks */ 2);
        Assert.True(FightCommands.Execute(fight, "bousculade 1"));
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Prone));
        Assert.Contains("action de ce tour est déjà utilisée", fight.CanShove("goblin-warrior", prone: false)!.French);
        Assert.Throws<LocalizedException>(() => FightCommands.Execute(fight, "lutte 1"));
    }

    [Fact]
    public void Help_GivesAnAllysNextAttackAdvantage_UntilTheHelpersNextTurn()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("goblin-warrior", 1, CombatRange.Melee)], new ScriptedRandomSource([20, 2, 1]),
            companions: [new FightCompanion("mira", SpellActionTests.Mira(), CompanionTactics.Default)]);
        Assert.True(FightCommands.Execute(fight, "soutien 1"));
        var goblin = fight.Enemies[0];
        var mira = fight.CompanionOf("mira")!;

        Assert.Equal(Fight.HeroId, goblin.HelpedBy);
        Assert.Contains(fight.BuildAttack(mira, fight.AttacksOf(mira)[0], goblin, CombatRange.Melee).AdvantageSources, s => s.Source.French == "Soutien de Thorin");
        Assert.DoesNotContain(fight.BuildAttack(fight.Player, fight.AttacksOf(fight.Player)[0], goblin, CombatRange.Melee).AdvantageSources, s => s.Source.French == "Soutien de Thorin");
        Assert.Contains("action Soutien", Text(fight));
    }

    [Fact]
    public void Hide_NeedsToBeOutOfSight_ThenTheMonsterSearches_AndAnAttackRevealsTheCharacter()
    {
        // In the open: no hiding.
        var open = Start(FightTests.Pip(), new EnemyGroup("goblin-warrior", 1, CombatRange.Near), 20, 1);
        Assert.Contains("hors de vue", open.CanHide()!.French);

        // Behind Three-Quarters Cover, no enemy in melee: DC 15 Stealth (+7 with Expertise).
        var fight = Fight.Start(Catalog, FightTests.Pip(), [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)],
            new ScriptedRandomSource([20, 1, /* Stealth */ 10, /* goblin's Search */ 5, /* then it hides too (Nimble Escape): 2 + 6 fails */ 2, /* round 2: thrown dagger */ 15, 4]), cover: FightCover.ThreeQuarters);
        Assert.Contains("Abri supérieur", Text(fight));
        Assert.True(FightCommands.Execute(fight, "cacher"));
        var pip = fight.Player;
        Assert.Equal(17, pip.HideDc);
        Assert.True(pip.Conditions.Has(Condition.Invisible));

        fight.EndTurn(); // the goblin sees no one: it searches (WIS −1: 4 < 17)
        Assert.Contains("Combattant gobelin entreprend l’action Observation", Text(fight));
        Assert.True(Fight.Hidden(pip));
        Assert.Equal(fight.Player, fight.Current);

        // Invisible (Advantage) and long range (Disadvantage) cancel out; the attack roll ends the hiding.
        fight.Attack("dagger-thrown", "goblin-warrior");
        Assert.Contains("Avantage et Désavantage s’annulent", Text(fight));
        Assert.Contains("Pip n’est plus caché (attaque)", Text(fight));
        Assert.Equal(0, pip.HideDc);
        Assert.False(pip.Conditions.Has(Condition.Invisible));
    }

    [Fact]
    public void Hide_TheMonstersSearch_FindsTheCharacter()
    {
        var fight = Fight.Start(Catalog, FightTests.Pip(), [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)],
            new ScriptedRandomSource([20, 1, /* Stealth */ 8, /* goblin's Search */ 20, /* then it hides too: fails */ 1]), cover: FightCover.ThreeQuarters);
        fight.Hide();
        Assert.Equal(15, fight.Player.HideDc);
        fight.EndTurn();
        Assert.Contains("Pip n’est plus caché (Combattant gobelin le repère)", Text(fight));
        Assert.False(Fight.Hidden(fight.Player));
    }

    [Fact]
    public void TotalCover_ForbidsRangedAttacksAndThrowsOutOfMelee_NotMeleeOnes()
    {
        var fight = Fight.Start(Catalog, FightTests.Pip(), [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)],
            new ScriptedRandomSource([20, 1]), cover: FightCover.Total);
        Assert.Contains("Abri total", Text(fight));
        var goblin = fight.Enemies[0];
        var thrown = fight.AttacksOf(fight.Player).Single(o => o.Id == "dagger-thrown");
        Assert.Contains("Abri total", fight.CheckAttack(fight.Player, thrown, goblin)!.French);
        Assert.Throws<Rpg.Localization.LocalizedException>(() => fight.Attack("dagger-thrown", goblin.Id));
        // Behind it one can hide.
        Assert.Null(fight.CanHide());
        Assert.Equal(FightCover.Total, Restored(fight).Cover);
    }

    [Fact]
    public void Cover_ProtectsFromRangedAttacksOutOfMelee_AndDexteritySaves()
    {
        var fight = Fight.Start(Catalog, FightTests.Pip(), [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)], new ScriptedRandomSource([20, 1]),
            cover: FightCover.Half);
        var goblin = fight.Enemies[0];
        var shortbow = fight.AttacksOf(goblin).Single(o => !o.Melee);
        var setup = fight.BuildAttack(goblin, shortbow, fight.Player, CombatRange.Near);
        Assert.Contains(setup.Modifiers, m => m.Source.French == "Abri partiel de la cible" && m.Value == -2);
        var scimitar = fight.AttacksOf(goblin).Single(o => o.Melee);
        Assert.DoesNotContain(fight.BuildAttack(goblin, scimitar, fight.Player, CombatRange.Melee).Modifiers, m => m.Source.French.StartsWith("Abri"));
        Assert.Contains("Abris : Abri partiel hors du contact", FightCommands.Status(fight).French);
        Assert.Equal(FightCover.Half, Restored(fight).Cover);
    }

    [Fact]
    public void Influence_ABloodiedEnemy_Surrenders_AliveAndOutOfTheFight()
    {
        // A wounded goblin (3/10 HP): Thorin's Intimidation (CHA −1) against DC 15.
        var fight = Start(FightTests.Thorin(), new EnemyGroup("goblin-warrior", 1, CombatRange.Melee, HitPoints: 3), 20, 1, /* check */ 20);
        Assert.True(FightCommands.Execute(fight, "influence 1"));

        var goblin = fight.Enemies[0];
        Assert.True(goblin.Surrendered);
        Assert.True(goblin.Dead);
        Assert.False(goblin.Killed);
        Assert.Equal(CombatOutcome.Victory, fight.Outcome);
        Assert.Equal(50, fight.ExperienceEarned);
        Assert.Contains("jette ses armes et se rend", Text(fight));
        Assert.Contains(fight.Log, e => e.Highlight?.French.Contains("reddition") == true);
        Assert.Equal("s’est rendu (vivant)", Fight.OutOfFightName(goblin).French);
    }

    [Fact]
    public void Influence_IsRefused_ByMindlessCreatures_AndUnhurtEnemiesWithAllies()
    {
        var zombie = Start(FightTests.Thorin(), new EnemyGroup("zombie", 1, CombatRange.Melee, HitPoints: 2), 20, 1);
        Assert.Contains("ne se laisse pas influencer", zombie.CanInfluence("zombie")!.French);

        var pack = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("goblin-warrior", 2, CombatRange.Melee)], new ScriptedRandomSource([20, 1, 1]));
        Assert.Contains("pas prêt à céder", pack.CanInfluence("goblin-warrior-1")!.French);

        // A failed attempt is not repeated in the fight.
        var failed = Start(FightTests.Thorin(), new EnemyGroup("goblin-warrior", 1, CombatRange.Melee, HitPoints: 3), 20, 1, /* check */ 2, /* goblin's turn */ 2);
        failed.Influence("goblin-warrior");
        Assert.Contains("refuse et continue le combat", Text(failed));
        Assert.False(failed.Enemies[0].Dead);
        failed.EndTurn();
        Assert.Contains("déjà refusé", failed.CanInfluence("goblin-warrior")!.French);
    }

    [Fact]
    public void KnockOut_AMeleeBlowAtZeroHitPoints_LeavesTheEnemyUnconsciousAtOneHitPoint()
    {
        // Greatsword 2d6 [6, 6] + 3 = 15 against a goblin (10 HP); Savage Attacker's second roll [1, 1].
        var fight = Thorin(20, 1, /* attack */ 15, 6, 6, 1, 1);
        Assert.True(FightCommands.Execute(fight, "assommer"));
        Assert.True(fight.Player.NonLethal);
        fight.Attack("greatsword", "goblin-warrior");

        var goblin = fight.Enemies[0];
        Assert.True(goblin.KnockedOut);
        Assert.False(goblin.Killed);
        Assert.Equal(1, goblin.HitPoints);
        Assert.True(goblin.Conditions.Has(Condition.Unconscious));
        Assert.Equal(CombatOutcome.Victory, fight.Outcome);
        Assert.Contains("assommé : tombe Inconscient à 1 point de vie", Text(fight));
        Assert.Contains(fight.Log, e => e.Highlight?.French.StartsWith("Thorin assomme Combattant gobelin") == true);
    }

    [Fact]
    public void KnockOut_IsOnlyForMeleeAttacks_AndCanBeTurnedOff()
    {
        var fight = Thorin(20, 1, 15, 6, 6, 1, 1);
        FightCommands.Execute(fight, "assommer");
        FightCommands.Execute(fight, "assommer non");
        Assert.False(fight.Player.NonLethal);
        fight.Attack("greatsword", "goblin-warrior");
        Assert.True(fight.Enemies[0].Killed);
    }

    [Fact]
    public void Grappler_PunchAndGrab_AndAdvantageAgainstTheGrappledCreature_AndFastWrestler()
    {
        var thorin = Level4Tests.Level4(FightTests.Thorin(), "champion").WithChoice("class.fighter.weaponMastery4", ["longbow"])
            .WithChoice("class.fighter.feat4", ["grappler"]).WithChoice("class.fighter.feat4/feat.grappler.increase", ["Strength"]);
        thorin = CharacterCreation.WithFullHitPoints(thorin, Catalog);
        // Unarmed Strike: STR 18 (+4), PB 2 → +6, 1 + 4 = 5 Bludgeoning; then the grapple's save (DC 14).
        var fight = Start(thorin, new EnemyGroup("ogre", 1, CombatRange.Melee), /* Remarkable Athlete: Advantage */ 20, 1, /* ogre */ 1, /* attack */ 15, /* save */ 3);
        fight.Stow("greatsword");
        fight.Attack(AttackOptions.UnarmedStrikeId, "ogre");

        var ogre = fight.Enemies[0];
        Assert.Contains("Empoigneur, Frappe et empoignade", Text(fight));
        Assert.Equal(Fight.HeroId, ogre.GrappledBy);
        var unarmed = fight.AttacksOf(fight.Player).Single(o => o.Id == AttackOptions.UnarmedStrikeId);
        Assert.Contains(fight.BuildAttack(fight.Player, unarmed, ogre, CombatRange.Melee).AdvantageSources, s => s.Source.French == "Empoigneur");
        // Fast Wrestler only for a creature of the grappler's size or smaller: the ogre is Large.
        Assert.Equal(50, fight.RetreatCost);
    }

    [Fact]
    public void EncounterView_OffersTheManeuvers()
    {
        var character = Rpg.Systems.Srd521.Game.Srd521GameRules.Instance.CreateCharacter(FightTests.Pip());
        var action = Rpg.Game.Rules.GmAction.Create(Rpg.Systems.Srd521.Game.Srd521GameRules.StartCombat, new { monster = "Combattant gobelin", count = 1, distance = "au contact", cover = "abri partiel" });
        var encounter = character.StartEncounter([action], new ScriptedRandomSource([20, 1]));
        var view = encounter.View;
        var goblin = view.Commands[0].Commands;
        Assert.Contains(goblin, c => c.Command == "shove 1" && c.Label.French == "Bousculade : à terre");
        Assert.Contains(goblin, c => c.Command == "shove 1 push");
        Assert.DoesNotContain(goblin, c => c.Command == "help 1"); // no companion
        Assert.DoesNotContain(goblin, c => c.Command == "influence 1"); // unhurt
        Assert.Contains(view.Commands[^1].Commands, c => c.Command == "knockout");
        Assert.Contains("Abri partiel", encounter.Status.French);
        foreach (var command in goblin.Concat(view.Commands[^1].Commands).Select(c => c.Command).Where(c => c.StartsWith("shove") || c == "knockout"))
            Assert.Null(Record.Exception(() => FightCommands.Execute(((Rpg.Systems.Srd521.Game.Srd521Encounter)character.StartEncounter([action], new ScriptedRandomSource([20, 1, 10]))).Fight, command)));
    }
}
