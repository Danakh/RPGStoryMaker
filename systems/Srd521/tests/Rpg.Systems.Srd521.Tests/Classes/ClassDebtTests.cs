using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Tests.Game;

namespace Rpg.Systems.Srd521.Tests.Classes;

/// <summary>
/// Class rules of levels 1 to 5 that needed the cross-cutting rules: Pact of the Blade bonded to one weapon and Thirsting Blade,
/// Spirit Guardians halving the Speed, monsters casting spells and Counterspell, Wild Shape, Rage and Metamagic outside fights.
/// </summary>
public class ClassDebtTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static Srd521PlayerCharacter Character(CharacterSheet sheet) => (Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(sheet);

    private static CharacterStats Stats(CharacterSheet sheet) => CharacterEvaluator.Evaluate(sheet, Catalog).Stats!;

    /// <summary>Morwen at level 5 with Pact of the Blade and Thirsting Blade instead of the Tome and Repelling Blast.</summary>
    private static CharacterSheet BladeWarlock()
    {
        var sheet = WarlockTests.Morwen(5);
        var choices = sheet.Choices.Where(c => !c.Key.StartsWith("class.warlock.invocation1", StringComparison.Ordinal)).ToDictionary();
        choices["class.warlock.invocation1"] = ["pact-of-the-blade"];
        choices["class.warlock.invocation5"] = ["thirsting-blade"];
        return sheet with { Choices = choices };
    }

    [Fact]
    public void PactOfTheBlade_BondsWithOneWeapon_AndThirstingBladeAttacksTwiceWithItOnly()
    {
        var morwen = Character(BladeWarlock());
        var stats = Stats(morwen.Sheet);
        Assert.Equal(1, stats.AttacksPerAction);
        Assert.Equal(2, stats.PactWeaponAttacks);
        Assert.False(PactWeapon.IsPactWeapon(stats, "longsword"));

        // Conjured: a longsword in hand, the pact weapon.
        Assert.Contains("fait apparaître Épée longue", morwen.Command("pacte épée longue").French);
        stats = Stats(morwen.Sheet);
        Assert.True(PactWeapon.IsPactWeapon(stats, "longsword"));
        Assert.Contains(morwen.Sheet.Inventory, e => e.ItemId == "longsword" && e.Equipped);
        Assert.Equal(2, stats.AttacksWith("longsword"));
        Assert.Equal(1, stats.AttacksWith("dagger"));
        Assert.Contains("Épée longue (arme de pacte)", morwen.Describe().French);

        // Another bond: the conjured weapon disappears.
        var morwenSheet = morwen.Sheet with { Inventory = [.. morwen.Sheet.Inventory, new InventoryEntry("mace")] };
        var mace = Character(morwenSheet);
        var note = mace.Command("pact mace").French;
        Assert.Contains("disparaît", note);
        Assert.DoesNotContain(mace.Sheet.Inventory, e => e.ItemId == "longsword");
        Assert.Equal("mace", mace.Sheet.PactWeapon);
        Assert.False(mace.Sheet.PactWeaponConjured);
    }

    [Fact]
    public void ThirstingBlade_TheSecondAttackOfTheAction_IsThePactWeapons()
    {
        var morwen = Character(BladeWarlock());
        morwen.Command("pacte épée longue");
        var fight = Fight.Start(Catalog, morwen.Sheet, [new EnemyGroup("ogre", 1, CombatRange.Melee)], new ThenTen([20, 1]));
        if (fight.Current != fight.Player)
            return;
        var pact = fight.AttacksOf(fight.Player).First(o => o.ItemId == "longsword");
        fight.Attack(pact.Id, fight.Enemies[0].Id);
        Assert.Equal(1, fight.Player.AttacksLeft);
        // An Unarmed Strike for the second: refused.
        var other = fight.AttacksOf(fight.Player).First(o => o.ItemId != "longsword");
        var error = Assert.Throws<Rpg.Localization.LocalizedException>(() => fight.Attack(other.Id, fight.Enemies[0].Id));
        Assert.Contains("Lame assoiffée", error.Text.French);
    }

    [Fact]
    public void SpiritGuardians_HalveAnEnemysSpeed_InTheEmanation()
    {
        var mira = SpellActionTests.Mira() with { ActiveSpells = ["spirit-guardians"] };
        var fight = Fight.Start(Catalog, mira, [new EnemyGroup("goblin-warrior", 1, CombatRange.Near), new EnemyGroup("wolf", 1, CombatRange.Melee)], new ThenTen([20, 1, 1]));
        var goblin = fight.Enemies.First(e => e.Monster!.Id == "goblin-warrior");
        var wolf = fight.Enemies.First(e => e.Monster!.Id == "wolf");
        Assert.True(fight.SpiritGuardiansUp);
        Assert.Equal(wolf.Monster!.Speed / 2, fight.Speed(wolf));
        Assert.Equal(goblin.Monster!.Speed, fight.Speed(goblin));
        Assert.Equal(CombatRanges.StepCost(CombatRange.Near, CombatRange.Melee) + 10, fight.StepCostFor(goblin, CombatRange.Near, CombatRange.Melee));
        Assert.Equal(CombatRanges.StepCost(CombatRange.Near, CombatRange.Melee), fight.StepCostFor(fight.Player, CombatRange.Near, CombatRange.Melee));
    }

    [Fact]
    public void AMonsterCastsItsSpells_AndAWarlockCounterspells()
    {
        var fanatic = Catalog.Monsters["cultist-fanatic"];
        var hold = fanatic.Spells.Single(s => s.Spell == "hold-person");

        // Without Counterspell (level 3): Wisdom save 1 (rerolled by Halfling Luck: 1), Paralyzed, repeated at the end of its turns.
        var fight = Fight.Start(Catalog, WarlockTests.Morwen(3), [new EnemyGroup("cultist-fanatic", 1, CombatRange.Near)], new ThenTen([20, 1, 1, 1]));
        var cultist = fight.Enemies[0];
        Assert.NotNull(fight.BestMonsterSpell(cultist, [fight.Player], fight.Player, 0));
        fight.MonsterCastSpell(cultist, hold, fight.Player);
        Assert.True(fight.Player.Conditions.Has(Condition.Paralyzed), string.Join(" | ", fight.Log.Select(e => e.Text.French)));
        Assert.Contains(fight.Log, e => e.Text.French.Contains("lance Immobilisation de personne sur Morwen"));

        // With Counterspell (level 5): the cultist's Constitution save 1, the spell dissipates, its daily cast not used.
        var countered = Fight.Start(Catalog, WarlockTests.Morwen(5), [new EnemyGroup("cultist-fanatic", 1, CombatRange.Near)], new ThenTen([20, 1, 1]));
        var caster = countered.Enemies[0];
        countered.MonsterCastSpell(caster, hold, countered.Player);
        Assert.False(countered.Player.Conditions.Has(Condition.Paralyzed));
        Assert.True(countered.Player.ReactionUsed);
        Assert.Contains(countered.Log, e => e.Text.French.Contains("se dissipe sans effet"));
        Assert.Contains(countered.Log, e => e.Text.French.Contains("lance Contresort"));
        Assert.NotNull(countered.BestMonsterSpell(caster, [countered.Player], countered.Player, 0));
    }

    private static GmAction Use(string ability, string target) => GmAction.Create(Srd521GameRules.UseAbility, new { ability, target, amount = 0 });

    [Fact]
    public void WildShape_OutsideAFight_LastsItsHours_AndGoesOnInTheNextFight()
    {
        var brin = Character(DruidTests.Brin(2));
        var applied = Assert.IsType<GmActionApplied>(brin.Apply(Use("Forme sauvage", "Loup")));
        Assert.Contains("prend la forme d’un Loup", applied.Note.French);
        Assert.Equal("wolf", brin.Sheet.WildShapeForm);
        Assert.Contains("Forme sauvage", brin.Validate(GmAction.Create(Srd521GameRules.CastSpell, new { spell = "Soins", target = "soi-même", mode = "normal" }))!.French);

        var fight = Fight.Start(Catalog, brin.Sheet, [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], new ThenTen([20, 1]));
        Assert.Equal("wolf", fight.Player.WildShapeForm);

        // An hour later the form ends.
        Assert.Contains("Fin de : Forme sauvage", brin.Group.TimePasses(60).French);
        Assert.Null(brin.Sheet.WildShapeForm);
        Assert.Contains("Forme inconnue", brin.Validate(Use("Forme sauvage", "Dragon"))!.French);
    }

    [Fact]
    public void Rage_OutsideAFight_GivesAdvantageOnStrengthChecks_AndEndsAfterTheNextFight()
    {
        var korga = Character(BarbarianTests.Korga());
        Assert.IsType<GmActionApplied>(korga.Apply(Use("Rage", "soi-même")));
        Assert.True(korga.Sheet.Raging);
        var check = GmAction.Create(Srd521GameRules.RequestCheck, new { test = "Athlétisme", dc = 15, mode = "normal", reason = "enfoncer la porte" });
        var roll = korga.Roll(check, new ScriptedRandomSource([2, 15]));
        Assert.True(roll.Success);
        Assert.Contains("Rage", roll.Detail.French);

        var fight = Fight.Start(Catalog, korga.Sheet, [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], new ThenTen([20, 1]));
        Assert.True(fight.Player.Raging);
        Assert.False(fight.ResultingSheet.Raging);
        Assert.Contains("Fin de : Rage", Character(korga.Sheet).Group.TimePasses(10).French);
    }

    private static GmAction Cast(string spell, string metamagic) =>
        GmAction.Create(Srd521GameRules.CastSpell, new { spell, target = "soi-même", mode = "normal", metamagic });

    [Fact]
    public void Metamagic_OutsideAFight_ExtendsADuration_ForItsSorceryPoints()
    {
        var sheet = SorcererTests.Vesper(2);
        var choices = sheet.Choices.ToDictionary();
        choices["class.sorcerer.metamagic"] = ["extended", "subtle"];
        choices["class.sorcerer.prepared"] = ["mage-armor", "shield"];
        var vesper = Character(sheet with { Choices = choices });
        var points = Stats(vesper.Sheet).SorceryPoints!;
        int before = Stats(vesper.Sheet).RemainingUses(points);

        var applied = Assert.IsType<GmActionApplied>(vesper.Apply(Cast("Armure du mage", "Sort étendu")));
        Assert.Contains("durée doublée", applied.Note.French);
        Assert.Equal(2 * Catalog.Spells["mage-armor"].DurationMinutes, vesper.Sheet.MinutesLeft(TimedEffect.OfSpell("mage-armor")));
        Assert.Equal(before - 1, Stats(vesper.Sheet).RemainingUses(points));

        // Only in a fight, or unknown: refused.
        Assert.Contains("ne sert qu'en combat", vesper.Validate(Cast("Armure du mage", "Sort accéléré"))!.French);
        Assert.Contains("n'a pas de Métamagie", Character(SpellActionTests.Mira()).Validate(Cast("Bénédiction", "Sort étendu"))!.French);
        Assert.Null(vesper.Validate(Cast("Armure du mage", "aucune")));
    }
}
