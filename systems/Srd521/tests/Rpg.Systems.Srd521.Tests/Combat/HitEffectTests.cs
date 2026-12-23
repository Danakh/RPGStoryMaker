using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Tests.Characters;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>What a hit does besides its damage (<see cref="HitEffect"/>), and the damage a spell leaves for later (<see cref="DelayedDamage"/>).</summary>
public class HitEffectTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static CharacterSheet Wielding(string item)
    {
        var thorin = FightTests.Thorin();
        return thorin with { Inventory = [.. thorin.Inventory.Select(e => e.ItemId == "greatsword" ? e with { ItemId = item } : e)] };
    }

    /// <summary>Thorin plays first (his Savage Attacker rolls the weapon's dice twice), <paramref name="dice"/> are what follows the two Initiative rolls.</summary>
    private static Fight Start(string item, string monster, params int[] dice) =>
        Fight.Start(Catalog, Wielding(item), [new EnemyGroup(monster, 1, CombatRange.Melee)], new ScriptedRandomSource([20, 1, .. dice]));

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.English));

    private static int Lost(Fight fight) => fight.Enemies[0].MaxHitPoints - fight.Enemies[0].HitPoints;

    [Fact]
    public void ANatural20_WithTheSwordOfSharpness_Deals14More_AndExhausts()
    {
        // Critical Hit: 2d8 (1, 1) + 3, then 14, never doubled.
        var fight = Start("sword-of-sharpness", "ogre", 20, 1, 1, 1, 1);
        fight.Attack("sword-of-sharpness", "ogre");
        Assert.Equal(2 + 3 + 14, Lost(fight));
        Assert.Equal(1, fight.Enemies[0].Conditions.ExhaustionLevel);

        var ordinary = Start("sword-of-sharpness", "ogre", 18, 1, 1);
        ordinary.Attack("sword-of-sharpness", "ogre");
        Assert.Equal(1 + 3, Lost(ordinary));
    }

    [Fact]
    public void TheSwordOfLifeStealing_GivesItsNecroticDamageAsTemporaryHitPoints_ButNotFromTheUndead()
    {
        var fight = Start("sword-of-life-stealing", "ogre", 20, 1, 1, 1, 1);
        fight.Attack("sword-of-life-stealing", "ogre");
        Assert.Equal(2 + 3 + 15, Lost(fight));
        Assert.Equal(15, fight.Player.TemporaryHitPoints);

        var undead = Start("sword-of-life-stealing", "ogre-zombie", 20, 1, 1, 1, 1);
        undead.Attack("sword-of-life-stealing", "ogre-zombie");
        Assert.Equal(2 + 3, Lost(undead));
        Assert.Equal(0, undead.Player.TemporaryHitPoints);
    }

    [Fact]
    public void TheMaceOfSmiting_HitsAConstructHarder_AndDestroysItOnANatural20()
    {
        var animated = Start("mace-of-smiting", "animated-armor", 20, 1, 1, 1, 1);
        var option = animated.AttacksOf(animated.Player).First(o => o.ItemId == "mace-of-smiting");
        animated.Attack(option.Id, "animated-armor");
        // 33 Hit Points: 2d6 (1, 1) + 3 + 1 + 2 more against a Construct, 14, and what is left is destroyed.
        Assert.True(animated.Enemies[0].Dead, Text(animated));
        Assert.Contains("+ 2 Mace of Smiting", Text(animated).Replace("+2", "+ 2"));

        var ogre = Start("mace-of-smiting", "ogre", 20, 1, 1, 1, 1);
        ogre.Attack(option.Id, "ogre");
        Assert.Equal(2 + 3 + 1 + 7, Lost(ogre));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(20, false)]
    public void TheMaceOfDisruption_DestroysAWeakUndead_OrFrightensIt(int save, bool destroyed)
    {
        // 1d6 + 3, 2d6 Radiant (1, 1), then the zombie's Wisdom save.
        var fight = Start("mace-of-disruption", "ogre-zombie", 18, 1, 1, 1, 1, save);
        fight.Enemies[0].HitPoints = 25;
        fight.Attack("mace-of-disruption", "ogre-zombie");
        Assert.Equal(destroyed, fight.Enemies[0].Dead);
        if (!destroyed)
            Assert.True(fight.Enemies[0].Conditions.Has(Condition.Frightened), Text(fight));
    }

    [Fact]
    public void TheSwordOfWounding_StopsHealing_UntilASaveAtTheEndOfATurn()
    {
        // 1d8 + 3, 2d6 Necrotic, a failed save; then the troll does not regenerate.
        var fight = Start("sword-of-wounding", "troll", 18, 1, 1, 1, 1, 1);
        fight.Attack("sword-of-wounding", "troll");
        Assert.Equal(15, fight.Enemies[0].WoundDc);
        Assert.Equal(1 + 3 + 2, Lost(fight));

        var restored = Fight.Restore(Catalog, fight.Save(), new SeededRandomSource(1));
        Assert.Equal(15, restored.Enemies[0].WoundDc);
        restored.EndTurn();
        Assert.Contains("doesn’t regenerate", Text(restored));
        Assert.Contains("(magic wound)", Text(restored));
    }

    [Fact]
    public void TheStaffOfStriking_SpendsTheChargesReadied_OnAHitOnly()
    {
        var staff = Catalog.Items["staff-of-striking"];
        // A miss spends nothing.
        var missed = Start("staff-of-striking", "ogre", 1);
        Assert.True(FightCommands.Execute(missed, "charge 3"));
        missed.Attack("staff-of-striking", "ogre");
        Assert.Equal(10, MagicItems.ChargesLeft(missed.ResultingSheet, staff));

        var fight = Start("staff-of-striking", "ogre", 18, 1, 1, 2, 2, 2);
        Assert.Contains(fight.UsableAbilities(), a => a.Command == "charge 3");
        Assert.True(FightCommands.Execute(fight, "charge 3"));
        fight.Attack("staff-of-striking", "ogre");
        Assert.Equal(1 + 3 + 3 + 6, Lost(fight));
        Assert.Equal(7, MagicItems.ChargesLeft(fight.ResultingSheet, staff));
        Assert.Equal(10, MagicItems.ChargesLeft(MagicItems.Dawn(fight.ResultingSheet, Catalog, new ScriptedRandomSource([1])).Sheet, staff));
    }

    [Fact]
    public void TheStaffOfWithering_WeakensStrengthAndConstitution()
    {
        var fight = Start("staff-of-withering", "ogre", 18, 1, 1, 1, 1, 1);
        Assert.True(FightCommands.Execute(fight, "charge"));
        fight.Attack("staff-of-withering", "ogre");
        Assert.Equal(1 + 3 + 2, Lost(fight));
        Assert.True(fight.Enemies[0].Withered, Text(fight));
        Assert.Equal(2, MagicItems.ChargesLeft(fight.ResultingSheet, Catalog.Items["staff-of-withering"]));
    }

    [Fact]
    public void TheStaffOfThunderAndLightning_UsesEachPropertyOnceUntilDawn()
    {
        // 1d8 + 3 + 2, 2d6 Lightning, a failed save: Stunned. Both at once takes the Bonus Action.
        var fight = Start("staff-of-thunder-and-lightning", "ogre", 18, 1, 1, 1, 1, 1);
        Assert.True(FightCommands.Execute(fight, "charge foudre et tonnerre"));
        fight.Attack("staff-of-thunder-and-lightning", "ogre");
        Assert.Equal(1 + 3 + 2 + 2, Lost(fight));
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Stunned), Text(fight));
        Assert.True(fight.Player.BonusActionUsed);

        var sheet = fight.ResultingSheet;
        Assert.Equal(["staff-of-thunder-and-lightning:lightning", "staff-of-thunder-and-lightning:thunder"], Fight.ReadiedHits(sheet));
        Assert.Equal(3, Fight.ReadiedHits(MagicItems.Dawn(sheet, Catalog, new ScriptedRandomSource([])).Sheet).Count);
    }

    [Theory]
    [InlineData(1, true, 4)]
    [InlineData(20, false, 5)]
    public void TheNineLivesStealer_LosesAChargeWhenItSlays(int save, bool slain, int left)
    {
        var fight = Start("nine-lives-stealer", "ogre", 20, 1, 1, 1, 1, save);
        fight.Attack("nine-lives-stealer", "ogre");
        Assert.Equal(slain, fight.Enemies[0].Dead);
        Assert.Equal(left, MagicItems.ChargesLeft(fight.ResultingSheet, Catalog.Items["nine-lives-stealer"]));
    }

    [Fact]
    public void AmmunitionOfSlaying_IsAnAttackOfItsOwn_SpentOnce()
    {
        var thorin = Wielding("longbow");
        thorin = thorin with { Inventory = [.. thorin.Inventory, new InventoryEntry("arrows"), new InventoryEntry("ammunition-of-slaying")] };
        var fight = Fight.Start(Catalog, thorin, [new EnemyGroup("troll", 1, CombatRange.Far)], new ScriptedRandomSource([20, 1, 18, 1, 1, 1, 2, 2, 2, 2, 2, 2]));
        Assert.Equal("arrows", fight.AttacksOf(fight.Player).First(o => o.Id == "longbow").AmmunitionId);
        // Dexterity damage, then a failed save (1): 6d10.
        fight.Attack("longbow-ammunition-of-slaying", "troll");
        Assert.True(Lost(fight) >= 12, Text(fight));
        Assert.DoesNotContain(fight.AttacksOf(fight.Player), o => o.Id == "longbow-ammunition-of-slaying");
        Assert.DoesNotContain(Ammunition.Recover(fight.ResultingSheet, Catalog, heldTheField: true).Sheet.Inventory, e => e.ItemId == "ammunition-of-slaying");
    }

    /// <summary>Elora (level 5) plays first against ogres in one band, reading the spell from a scroll.</summary>
    private static Fight Casting(string spell, int count, params int[] dice)
    {
        var elora = Level3SpellTests.Elora5();
        elora = elora with { Inventory = [.. elora.Inventory, new InventoryEntry("spell-scroll-" + spell)] };
        return Fight.Start(Catalog, elora, [new EnemyGroup("ogre", count, CombatRange.Far)], new ScriptedRandomSource([20, .. Enumerable.Repeat(1, count), .. dice]));
    }

    [Fact]
    public void AcidArrow_HurtsAgainAtTheEndOfTheTargetsNextTurn_AndSplashesOnAMiss()
    {
        var fight = Casting("acid-arrow", 1, 18, /* 4d4 */ 1, 1, 1, 1, /* 2d4 */ 2, 2);
        fight.CastSpell("acid-arrow", fight.Enemies[0].Id, scroll: true);
        Assert.Equal(4, Lost(fight));
        // The later damage is saved with the fight.
        var restored = Fight.Restore(Catalog, fight.Save(), new SeededRandomSource(1));
        restored.EndTurn();
        Assert.Empty(restored.Enemies[0].DelayedDamage);
        Assert.Equal(4 + 4, Lost(restored));

        var missed = Casting("acid-arrow", 1, 1, /* 4d4, halved */ 2, 2, 2, 2);
        missed.CastSpell("acid-arrow", missed.Enemies[0].Id, scroll: true);
        Assert.Equal(4, Lost(missed));
        Assert.Empty(missed.Enemies[0].DelayedDamage);
    }

    [Fact]
    public void IceKnife_BurstsEvenOnAMiss_OnTheTargetAndOneNeighbor()
    {
        var fight = Casting("ice-knife", 3, 1, /* 2d6 */ 3, 3, /* saves */ 1, 20);
        fight.CastSpell("ice-knife", fight.Enemies[0].Id, scroll: true);
        Assert.Equal([6, 0, 0], fight.Enemies.Select(e => e.MaxHitPoints - e.HitPoints));
    }

    [Fact]
    public void ABlackDragonsAcidArrow_HurtsTheCharacterAgain_AtTheEndOfTheirNextTurn()
    {
        // The level 3 version: 5d4, then 3d4 at the end of Thorin's next turn (this one, already begun, does not count).
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("adult-black-dragon", 1, CombatRange.Far)],
            new ScriptedRandomSource([20, 1, 15, 1, 1, 1, 1, 1, 1, 1, 1]));
        var dragon = fight.Enemies[0];
        int before = fight.Player.HitPoints;
        fight.MonsterCastSpell(dragon, dragon.Monster!.Spells.First(s => s.Spell == "acid-arrow"), fight.Player);
        Assert.Equal(5, before - fight.Player.HitPoints);
        Assert.Equal(3, Assert.Single(fight.Player.DelayedDamage).Amount);
        Assert.Equal(3, Assert.Single(Fight.Restore(Catalog, fight.Save(), new SeededRandomSource(1)).Player.DelayedDamage).Amount);
    }

    [Fact]
    public void TheGiantSlayer_KnocksAGiantDown()
    {
        // 1d10 (versatile, or 1d8) twice, 2d6, then a failed Strength save.
        var fight = Start("giant-slayer", "ogre", 18, 1, 1, 1, 1, 1);
        fight.Attack("giant-slayer", "ogre");
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Prone), Text(fight));
    }

    private static CharacterSheet Owning(string item, bool equipped = false)
    {
        var thorin = FightTests.Thorin();
        return thorin with { Inventory = [.. thorin.Inventory.Select(e => equipped ? e with { Equipped = false } : e), new InventoryEntry(item) { Equipped = equipped }] };
    }

    [Theory]
    [InlineData(21, false)]
    [InlineData(20, true)]
    public void TheHornOfBlasting_HurtsAndDeafens_AndMayExplode(int percent, bool explodes)
    {
        // 5d8, a failed save and a successful one, the percent roll, then 10d6 when it explodes.
        var fight = Fight.Start(Catalog, Owning("horn-of-blasting"), [new EnemyGroup("ogre", 2, CombatRange.Near)],
            new ScriptedRandomSource([20, 1, 1, 2, 2, 2, 2, 2, 1, 20, percent, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1]));
        int before = fight.Player.HitPoints;
        Assert.True(FightCommands.Execute(fight, "use horn-of-blasting"));
        Assert.Equal([10, 5], fight.Enemies.Select(e => e.MaxHitPoints - e.HitPoints));
        Assert.Equal([true, false], fight.Enemies.Select(e => e.Conditions.Has(Condition.Deafened)));
        Assert.Equal(explodes ? 10 : 0, before - fight.Player.HitPoints);
        Assert.Equal(!explodes, fight.ResultingSheet.Inventory.Any(e => e.ItemId == "horn-of-blasting"));
    }

    [Fact]
    public void TheJavelinOfLightning_StrikesOnceUntilDawn_AndStays()
    {
        var fight = Fight.Start(Catalog, Owning("javelin-of-lightning"), [new EnemyGroup("ogre", 1, CombatRange.Far)], new ScriptedRandomSource([20, 1, 2, 2, 2, 2, 20]));
        Assert.True(FightCommands.Execute(fight, "use javelin-of-lightning 1"));
        Assert.Equal(4, Lost(fight));
        Assert.Contains(fight.ResultingSheet.Inventory, e => e.ItemId == "javelin-of-lightning");
        Assert.Equal(0, MagicItems.ChargesLeft(fight.ResultingSheet, Catalog.Items["javelin-of-lightning"]));
        Assert.Equal(1, MagicItems.ChargesLeft(MagicItems.Dawn(fight.ResultingSheet, Catalog, new ScriptedRandomSource([])).Sheet, Catalog.Items["javelin-of-lightning"]));
    }

    [Theory]
    [InlineData("mace-of-terror", Condition.Frightened)]
    [InlineData("robe-of-scintillating-colors", Condition.Stunned)]
    [InlineData("thunderous-greatclub", Condition.Prone)]
    public void AnAttunedItem_ForcesItsSave(string item, Condition condition)
    {
        var fight = Fight.Start(Catalog, Owning(item, equipped: true), [new EnemyGroup("ogre", 1, CombatRange.Near)], new ScriptedRandomSource([20, 1, 1]));
        Assert.True(FightCommands.Execute(fight, "use " + item));
        Assert.True(fight.Enemies[0].Conditions.Has(condition), Text(fight));
        Assert.Contains(fight.ResultingSheet.Inventory, e => e.ItemId == item);
    }

    [Fact]
    public void ANecklaceOfFireballs_ThrowsItsBeads()
    {
        var fight = Fight.Start(Catalog, Owning("necklace-of-fireballs"), [new EnemyGroup("ogre", 1, CombatRange.Far)], new SeededRandomSource(3));
        while (!fight.IsOver && !fight.Current.IsPlayer)
            fight.EndTurn();
        fight.CastSpell("fireball", fight.Enemies[0].Id, scroll: true);
        Assert.True(Lost(fight) > 0, Text(fight));
        Assert.Equal(5, MagicItems.ChargesLeft(fight.ResultingSheet, Catalog.Items["necklace-of-fireballs"]));
    }

    [Fact]
    public void EveryEffectOnAHit_IsDescribedInBothLanguages()
    {
        var effects = Catalog.Items.Values.SelectMany(i => i.OnHit).ToList();
        Assert.True(effects.Count >= 12);
        Assert.All(effects, e => Assert.All(new[] { Language.French, Language.English }, l => Assert.NotEqual("", Rpg.Systems.Srd521.Text.HitEffectText.Describe(e)[l])));
    }
}
