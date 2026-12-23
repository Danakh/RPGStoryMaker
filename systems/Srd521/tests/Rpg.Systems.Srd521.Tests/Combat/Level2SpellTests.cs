using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Tests.Characters;
using Rpg.Systems.Srd521.Tests.Game;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// Level 2 spells, cast by level 3 characters with scripted dice. Mira: Cleric WIS 17 (spell attack +5, DC 13).
/// Elora: Wizard INT 17 (spell attack +5, DC 13).
/// </summary>
public class Level2SpellTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static CharacterSheet Mira3(string prepared) => FightSpellTests.MiraLevel3().WithChoice("class.cleric.prepared3", [prepared]);

    private static CharacterSheet Elora3(string prepared, string other) => MagicTests.Elora()
        .WithChoice("class.wizard.spellbook2", ["shield", "charm-person"])
        .WithChoice("class.wizard.prepared2", ["thunderwave"])
        .WithChoice("class.wizard.scholar", ["Investigation"])
        .WithChoice("class.wizard.spellbook3", [prepared, other])
        .WithChoice("class.wizard.prepared3", [prepared])
        .WithChoice("class.wizard.subclass", ["evoker"])
        .WithChoice("class.wizard.evocationSavant", [prepared == "shatter" ? "scorching-ray" : "shatter", "magic-missile" == prepared ? "burning-hands" : "magic-missile"]) with { Level = 3, Experience = 2700 };

    private static Fight Start(CharacterSheet sheet, string monster, int count, CombatRange range, params int[] dice) =>
        Fight.Start(Catalog, sheet, [new EnemyGroup(monster, count, range)], new ScriptedRandomSource(dice));

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    private static Srd521PlayerCharacter Character(CharacterSheet sheet) => (Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(sheet);

    private static GmAction Cast(string spell, string target = "soi-même") =>
        GmAction.Create(Srd521GameRules.CastSpell, new { spell, target, mode = "normal" });

    [Fact]
    public void Level3_OffersSpellsOfLevels1And2()
    {
        var evaluation = CharacterEvaluator.Evaluate(SpellActionTests.Mira().WithChoice("class.cleric.prepared2", ["command"]) with { Level = 3 }, Catalog);
        Assert.Equal(["class.cleric.subclass", "class.cleric.prepared3"], evaluation.PendingChoices.Select(c => c.ChoiceId));
        var choice = evaluation.PendingChoices[1];
        Assert.Equal("class.cleric.prepared3", choice.ChoiceId);
        Assert.Contains(choice.Options, o => o.Id == "aid");
        Assert.Contains(choice.Options, o => o.Id == "sanctuary");
        Assert.DoesNotContain(choice.Options, o => o.Id == "cure-wounds"); // already prepared
        Assert.DoesNotContain(choice.Options, o => o.Id == "sacred-flame");

        var elora = CharacterEvaluator.Evaluate(Elora3("scorching-ray", "shatter"), Catalog);
        Assert.Empty(elora.Errors);
        Assert.Empty(elora.PendingChoices);
        Assert.Equal([4, 2], elora.Stats!.SpellSlots.Select(s => s.Maximum));
    }

    [Fact]
    public void ScorchingRay_MakesOneAttackPerRay_UntilNoEnemyIsLeft()
    {
        var fight = Start(Elora3("scorching-ray", "shatter"), "goblin-warrior", 1, CombatRange.Near, 20, 1, /* ray 1 */ 15, 3, 3, /* ray 2 */ 15, 3, 3);
        fight.CastSpell("Rayon ardent", "goblin-warrior");

        Assert.True(fight.Enemies[0].Dead);
        Assert.Contains("Elora lance Rayon ardent (emplacement du niveau 2) → Combattant gobelin.", Text(fight));
        Assert.Equal(2, fight.Log.Count(e => e.Text.French.StartsWith("Elora → Combattant gobelin, Rayon ardent")));
    }

    [Fact]
    public void Shatter_HitsTheGroupAtTheTargetsDistance()
    {
        var fight = Start(Elora3("shatter", "web"), "goblin-warrior", 2, CombatRange.Near, 20, 1, 1, /* 3d8 */ 4, 4, 4, /* saves */ 2, 18);
        fight.CastSpell("shatter", fight.Enemies[0].Id);

        Assert.True(fight.Enemies[0].Dead);
        Assert.Equal(10 - 6, fight.Enemies[1].HitPoints);
    }

    [Fact]
    public void HoldPerson_ParalyzesAHumanoid_WhoSavesAgainAtTheEndOfEachTurn()
    {
        var mira = Mira3("hold-person");
        Assert.Contains("Humanoïde", Start(mira, "goblin-warrior", 1, CombatRange.Near, 20, 1).CanCast("hold-person", "goblin-warrior")!.French);

        var fight = Start(mira, "bandit", 1, CombatRange.Near, 20, 1, /* save */ 2, /* end of its turn */ 19);
        fight.CastSpell("Immobilisation de personne", "bandit");
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Paralyzed));

        fight.EndTurn();
        Assert.Contains("Bandit n’a plus l’état Paralysé.", Text(fight));
        Assert.False(fight.Enemies[0].Conditions.Has(Condition.Paralyzed));
        Assert.Equal(fight.Player, fight.Current);
    }

    [Fact]
    public void SpiritualWeapon_AttacksWhenCast_ThenAsABonusActionOnLaterTurns()
    {
        var fight = Start(Mira3("spiritual-weapon"), "goblin-warrior", 1, CombatRange.Near, 20, 1,
            /* attack */ 15, /* 1d8 */ 4, /* the goblin misses */ 1, /* second attack */ 15, 4);
        fight.CastSpell("Arme spirituelle", "goblin-warrior");
        Assert.Equal(10 - 7, fight.Enemies[0].HitPoints); // 1d8 + 3
        Assert.NotNull(fight.CanSpiritualWeapon("goblin-warrior")); // the Bonus Action is spent

        fight.EndTurn();
        Assert.Null(fight.CanSpiritualWeapon("goblin-warrior"));
        Assert.True(FightCommands.Execute(fight, "arme 1"));
        Assert.True(fight.Enemies[0].Dead);
    }

    [Fact]
    public void MistyStep_TeleportsAwayWithoutOpportunityAttacks()
    {
        var fight = Start(Elora3("misty-step", "web"), "goblin-warrior", 1, CombatRange.Melee, 20, 1);
        fight.CastSpell("Foulée brumeuse");

        Assert.Equal(30, fight.Distance(fight.Player, fight.Enemies[0]));
        Assert.True(fight.Player.BonusActionUsed);
        Assert.False(fight.Player.ActionUsed);
        Assert.DoesNotContain("attaque d’Opportunité)", Text(fight).Replace("(sans attaque d’Opportunité)", ""));
    }

    [Fact]
    public void Invisibility_GivesAdvantage_AndEndsAfterTheAttack()
    {
        var elora = Character(Elora3("invisibility", "web"));
        Assert.IsType<GmActionApplied>(elora.Apply(Cast("Invisibilité")));
        Assert.Contains("invisibility", elora.Sheet.ActiveSpells);

        // Invisible: Advantage on the Initiative roll too.
        var fight = Start(elora.Sheet, "goblin-warrior", 1, CombatRange.Near, 20, 5, 1, /* Advantage */ 3, 15, /* 1d10 */ 8);
        Assert.True(fight.Player.Conditions.Has(Condition.Invisible));
        Assert.Contains("Elora, Initiative [Avantage : Invisible] : [20, (5)]", Text(fight));
        fight.CastSpell("fire-bolt", "goblin-warrior");

        Assert.Contains("Avantage", Text(fight));
        Assert.Contains("Invisibilité prend fin.", Text(fight));
        Assert.False(fight.Player.Conditions.Has(Condition.Invisible));
        Assert.DoesNotContain("invisibility", fight.ResultingSheet.ActiveSpells);
    }

    [Fact]
    public void Aid_RaisesMaximumAndCurrentHitPoints_UntilALongRest()
    {
        var mira = Character(Mira3("aid") with { CurrentHitPoints = 10 });
        int max = CharacterEvaluator.Evaluate(mira.Sheet, Catalog).Stats!.MaxHitPoints;

        Assert.IsType<GmActionApplied>(mira.Apply(Cast("Aide")));
        Assert.Equal(15, mira.Sheet.CurrentHitPoints);
        var stats = CharacterEvaluator.Evaluate(mira.Sheet, Catalog).Stats!;
        Assert.Equal(max + 5, stats.MaxHitPoints);

        var rested = Rests.LongRest(stats).Sheet;
        Assert.Equal(max, rested.CurrentHitPoints);
        Assert.Equal(max, CharacterEvaluator.Evaluate(rested, Catalog).Stats!.MaxHitPoints);

        // On someone else, nothing changes for the character.
        var other = Character(Mira3("aid") with { CurrentHitPoints = 10 });
        other.Apply(Cast("Aide", "Bram"));
        Assert.Equal(10, other.Sheet.CurrentHitPoints);
        Assert.DoesNotContain("aid", other.Sheet.ActiveSpells);
    }

    [Fact]
    public void LesserRestoration_EndsACondition()
    {
        var mira = Character(Mira3("lesser-restoration") with { ActiveConditions = [Condition.Poisoned] });
        var applied = Assert.IsType<GmActionApplied>(mira.Apply(Cast("Restauration partielle")));

        Assert.Contains("Fin de l’état Empoisonné.", applied.Note.French);
        Assert.Empty(mira.Sheet.ActiveConditions);

        var fight = Start(Mira3("lesser-restoration"), "goblin-warrior", 1, CombatRange.Near, 20, 1);
        Assert.NotNull(fight.CanCast("lesser-restoration", null)); // nothing to end
    }

    [Fact]
    public void PrayerOfHealing_TakesTenMinutes_AndHealsWithoutModifier()
    {
        var mira = Character(Mira3("prayer-of-healing") with { CurrentHitPoints = 2 });
        Assert.IsType<GmRollRequired>(mira.Apply(Cast("Prière de guérison")));
        var resolution = mira.Roll(Cast("Prière de guérison"), new ScriptedRandomSource([3, 4]));

        Assert.StartsWith("Prière de guérison (emplacement du niveau 2) : 2d8 [3, 4] +0 +4 Disciple de la Vie = 11", resolution.Detail.French);
        Assert.Equal(13, mira.Sheet.CurrentHitPoints);
        Assert.NotNull(Start(Mira3("prayer-of-healing"), "goblin-warrior", 1, CombatRange.Near, 20, 1).CanCast("prayer-of-healing", null));
    }
}
