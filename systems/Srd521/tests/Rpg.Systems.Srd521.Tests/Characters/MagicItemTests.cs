using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Magic;
using Rpg.Systems.Srd521.Tests.Combat;

namespace Rpg.Systems.Srd521.Tests.Characters;

/// <summary>
/// Magic items: +1/+2/+3 weapons, armor and shields generated from the equipment, worn items whose grants
/// work once equipped (and attuned, 3 at most), wands with charges regained at dawn, Potions of Resistance.
/// </summary>
public class MagicItemTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static CharacterStats Stats(CharacterSheet sheet) => CharacterEvaluator.Evaluate(sheet, Catalog).Stats!;

    private static CharacterSheet Owning(CharacterSheet sheet, params string[] items) =>
        sheet with { Inventory = [.. sheet.Inventory, .. items.Select(i => new InventoryEntry(i))] };

    [Fact]
    public void PlusWeaponsArmorAndShields_AreGenerated_WithTheirRarityAndValue()
    {
        var sword = Catalog.Item<WeaponDefinition>("longsword-plus-1");
        Assert.Equal(("Épée longue +1", 1, Rarity.Uncommon, "longsword"), (sword.Name.French, sword.MagicBonus, sword.Rarity!.Value, sword.Kind));
        Assert.Equal(Money.Gp(400 + 15), sword.Price);
        var plate = Catalog.Item<ArmorDefinition>(MagicItems.PlusId("plate-armor", 1));
        Assert.Equal((19, Rarity.Rare), (plate.ArmorClass, plate.Rarity!.Value));
        Assert.Equal(Money.Gp(5_500), plate.Price); // the SRD's own example
    }

    [Fact]
    public void AMagicWeapon_AddsItsBonus_ToAttackAndDamage()
    {
        var thorin = FightTests.Thorin();
        thorin = thorin with { Inventory = [.. thorin.Inventory.Select(e => e.ItemId == "greatsword" ? e with { ItemId = "greatsword-plus-2" } : e)] };
        var fight = Fight.Start(Catalog, thorin, [new EnemyGroup("zombie", 1, CombatRange.Melee)], new ScriptedRandomSource([20, 1, 10, 1, 1, 1, 1]));
        fight.Attack("greatsword-plus-2", "zombie");
        var text = string.Join("\n", fight.Log.Select(e => e.Text.French));
        Assert.Contains("+2 Épée à deux mains +2", text);
        Assert.Equal(15 - (2 + 3 + 2), fight.Enemies[0].HitPoints);
    }

    [Fact]
    public void AWornItem_WorksOnceEquipped_AndAttunementIsCappedAtThree()
    {
        var sheet = Owning(FightTests.Thorin(), "cloak-of-protection", "gauntlets-of-ogre-power", "ring-of-protection", "stone-of-good-luck");
        var before = Stats(sheet);
        Assert.Empty(before.Attuned);

        sheet = Equipment.Equip(sheet, Catalog, "Cape de protection").Sheet;
        sheet = Equipment.Equip(sheet, Catalog, "gauntlets-of-ogre-power").Sheet;
        sheet = Equipment.Equip(sheet, Catalog, "ring-of-protection").Sheet;
        var stats = Stats(sheet);
        Assert.Equal(3, stats.Attuned.Count);
        Assert.Equal(before.ArmorClass.Total + 2, stats.ArmorClass.Total);
        Assert.Equal(19, stats.Abilities.Strength);
        Assert.Equal(before.SavingThrowModifier(Ability.Wisdom) + 2, stats.SavingThrowModifier(Ability.Wisdom));

        var ex = Assert.Throws<Rpg.Localization.LocalizedException>(() => Equipment.Equip(sheet, Catalog, "stone-of-good-luck"));
        Assert.Contains("harmonisé avec 3 objets", ex.Text.French);
    }

    [Fact]
    public void BootsOfElvenkind_GiveAdvantageOnStealth()
    {
        var sheet = Equipment.Equip(Owning(FightTests.Thorin(), "boots-of-elvenkind"), Catalog, "boots-of-elvenkind").Sheet;
        Assert.Contains(Stats(sheet).BuildTest(D20TestSpec.Check(Skill.Stealth)).AdvantageSources, a => a.Source.English == "Boots of Elvenkind");
    }

    [Fact]
    public void AWand_CastsItsSpell_WithACharge_AndRegainsChargesAtDawn()
    {
        var thorin = Owning(FightTests.Thorin(), "wand-of-magic-missiles");
        // Three darts of 1d4 + 1 [1, 1, 1].
        var fight = Fight.Start(Catalog, thorin, [new EnemyGroup("zombie", 1, CombatRange.Near)], new ScriptedRandomSource([20, 1, 1, 1, 1]));
        // Read like a scroll: the wand gives the spell to anyone, one charge per cast.
        fight.CastSpell("magic-missile", fight.Enemies[0].Id, scroll: true);
        Assert.Equal(15 - 6, fight.Enemies[0].HitPoints);
        var sheet = fight.ResultingSheet;
        Assert.Equal(6, MagicItems.ChargesLeft(sheet, Catalog.Items["wand-of-magic-missiles"]));

        var (rested, notes) = MagicItems.Dawn(sheet, Catalog, new ScriptedRandomSource([4]));
        Assert.Equal(7, MagicItems.ChargesLeft(rested, Catalog.Items["wand-of-magic-missiles"]));
        Assert.Single(notes);
        Assert.Equal(1, GameTime.DawnsBetween(23 * 60, 24 * 60 + 7 * 60));
        Assert.Equal(0, GameTime.DawnsBetween(7 * 60, 20 * 60));
    }

    [Fact]
    public void APotionOfResistance_IsOnePerDamageType()
    {
        var potion = (GearDefinition)Catalog.Items["potion-of-resistance-fire"];
        Assert.Equal(DamageType.Fire, ((ResistanceItemUse)potion.Use!).DamageType);
        var pc = (Rpg.Systems.Srd521.Game.Srd521PlayerCharacter)Rpg.Systems.Srd521.Game.Srd521GameRules.Instance.CreateCharacter(Owning(FightTests.Thorin(), "potion-of-resistance-fire"));
        var result = pc.Apply(Rpg.Game.Rules.GmAction.Create(Rpg.Systems.Srd521.Game.Srd521GameRules.UseItem, new { item = "Potion de résistance (feu)", target = "soi-même" }));
        Assert.True(result is Rpg.Game.Rules.GmActionApplied, (result as Rpg.Game.Rules.GmActionRejected)?.Reason.French);
        Assert.Contains(DamageType.Fire, Stats(pc.Sheet).Resistances);
        Assert.DoesNotContain(pc.Sheet.Inventory, e => e.ItemId == "potion-of-resistance-fire");
    }

    private static CharacterSheet Wearing(CharacterSheet sheet, params string[] items)
    {
        sheet = Owning(sheet, items);
        foreach (var item in items)
            sheet = Equipment.Equip(sheet, Catalog, item).Sheet;
        return sheet;
    }

    private static Srd521PlayerCharacter Character(CharacterSheet sheet) => (Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(sheet);

    private static GmActionResult Use(Srd521PlayerCharacter pc, string item) =>
        pc.Apply(GmAction.Create(Srd521GameRules.UseItem, new { item, target = "soi-même" }));

    private static string Log(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    [Fact]
    public void MovementItems_GiveSwimAndClimbSpeeds_AndAMinimumSpeed()
    {
        Assert.Equal(40, Stats(Wearing(FightTests.Thorin(), "ring-of-swimming")).SwimSpeed);
        var manta = Stats(Wearing(FightTests.Thorin(), "cloak-of-the-manta-ray"));
        Assert.Equal(60, manta.SwimSpeed);
        Assert.NotNull(manta.WaterBreathingSource);
        Assert.Null(manta.BreathAnywhereSource);
        var gloves = Stats(Wearing(FightTests.Thorin(), "gloves-of-swimming-and-climbing"));
        Assert.Equal((gloves.Speed, gloves.Speed), (gloves.SwimSpeed, gloves.ClimbSpeed));
        Assert.Equal(0, Stats(FightTests.Thorin()).SwimSpeed);
        Assert.NotNull(Stats(Wearing(FightTests.Thorin(), "necklace-of-adaptation")).BreathAnywhereSource);

        // Boots of Striding and Springing: Plate Armor without the Strength it asks no longer slows the wearer.
        var thorin = FightTests.Thorin();
        var weak = thorin with
        {
            BaseAbilityScores = thorin.BaseAbilityScores with { Strength = 8 },
            Inventory = [.. thorin.Inventory.Where(e => Catalog.Items[e.ItemId] is not ArmorDefinition { Category: not ArmorCategory.Shield }), new InventoryEntry("plate-armor") { Equipped = true }],
        };
        int slowed = Stats(weak).Speed;
        Assert.Equal(slowed + 10, Stats(Wearing(weak, "boots-of-striding-and-springing")).Speed);
    }

    [Fact]
    public void ACharacterWithASwimSpeed_SwimsAtIt_InAnUnderwaterFight()
    {
        var fight = Fight.Start(Catalog, Wearing(FightTests.Thorin(), "ring-of-swimming"), [new EnemyGroup("zombie", 1, CombatRange.Far)], new ScriptedRandomSource([20, 1]), underwater: true);
        Assert.Equal(40, fight.SwimSpeed(fight.Player));
    }

    [Fact]
    public void LastingPotions_LastTheirTime_ThroughARest()
    {
        var pc = Character(Owning(FightTests.Thorin(), "potion-of-water-breathing", "potion-of-climbing"));
        var result = Use(pc, "Potion de respiration aquatique");
        Assert.True(result is GmActionApplied, (result as GmActionRejected)?.Reason.French);
        Assert.Contains("respire sous l’eau pendant 1 jour", ((GmActionApplied)result).Note.French);
        Assert.IsType<GmActionApplied>(Use(pc, "potion-of-climbing"));
        var stats = Stats(pc.Sheet);
        Assert.NotNull(stats.WaterBreathingSource);
        Assert.Equal(stats.Speed, stats.ClimbSpeed);
        Assert.Contains(pc.Sheet.Effects, e => e.Id == TimedEffect.OfItem("potion-of-water-breathing") && e.Minutes == 24 * 60);

        var rested = Rests.ShortRest(stats, new ScriptedRandomSource([1, 1, 1, 1, 1])).Sheet;
        Assert.NotNull(Stats(rested).WaterBreathingSource);
    }

    [Fact]
    public void APotionOfGrowth_Enlarges_ForTenMinutes()
    {
        var pc = Character(Owning(FightTests.Thorin(), "potion-of-growth"));
        var result = Use(pc, "Potion d’agrandissement");
        Assert.True(result is GmActionApplied, (result as GmActionRejected)?.Reason.French);
        Assert.Contains("agrandissement", ((GmActionApplied)result).Note.French);
        Assert.Contains(pc.Sheet.Effects, e => e.Id == TimedEffect.OfItem("potion-of-growth") && e.Minutes == 10);
        var stats = Stats(pc.Sheet);
        Assert.Equal(Size.Large, stats.Size);
        Assert.Contains(stats.BuildTest(D20TestSpec.Save(Ability.Strength, 10)).AdvantageSources, a => a.Source.English == "Potion of Growth");
        Assert.Contains(stats.BuildTest(D20TestSpec.Check(Skill.Athletics)).AdvantageSources, a => a.Source.English == "Potion of Growth");

        // Greatsword: 2d6 + 1d4 (each die rolled twice by Savage Attacker) + 3.
        var fight = Fight.Start(Catalog, pc.Sheet, [new EnemyGroup("zombie", 1, CombatRange.Melee)], new ScriptedRandomSource([20, 1, 10, 1, 1, 1, 1, 1, 1]));
        fight.Attack("greatsword", "zombie");
        Assert.Contains("2d6 [1, 1] + 1d4 [1]", Log(fight));
        Assert.Equal(15 - (3 + 3), fight.Enemies[0].HitPoints);
    }

    [Fact]
    public void ThePearlOfPower_RegainsASpellSlot_OncePerDawn()
    {
        var elora = Pregenerated.OfClass("wizard")!;
        var pc = Character(Wearing(elora with { ExpendedUses = new Dictionary<string, int> { [CharacterStats.SpellSlotId(1)] = 2 } }, "pearl-of-power"));
        var result = Use(pc, "Perle de thaumaturgie");
        Assert.True(result is GmActionApplied, (result as GmActionRejected)?.Reason.French);
        Assert.Equal(1, pc.Sheet.ExpendedUses[CharacterStats.SpellSlotId(1)]);
        Assert.Contains(pc.Sheet.Inventory, e => e.ItemId == "pearl-of-power");
        var again = Use(pc, "pearl-of-power");
        Assert.Contains("plus de charge", ((GmActionRejected)again).Reason.French);
        var (dawn, _) = MagicItems.Dawn(pc.Sheet, Catalog, new ScriptedRandomSource([1]));
        Assert.Equal(1, MagicItems.ChargesLeft(dawn, Catalog.Items["pearl-of-power"]));
    }

    [Fact]
    public void ThePeriaptOfWoundClosure_TurnsLowDeathSavesIntoSuccesses_AndDoublesHitDice()
    {
        var hurt = Wearing(FightTests.Pip(), "periapt-of-wound-closure") with { CurrentHitPoints = 1 };
        // The goblin's shortbow drops Pip; three death saves of 5 become 10s.
        var fight = Fight.Start(Catalog, hurt, [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)], new ScriptedRandomSource([2, 20, 15, 3, 5, 5, 5]));
        Assert.False(fight.Player.Dead);
        Assert.True(fight.Player.Stable);
        Assert.Contains("→ 10 (Amulette de cicatrisation)", Log(fight));

        var wounded = Wearing(FightTests.Thorin(), "periapt-of-wound-closure") with { CurrentHitPoints = 1 };
        var stats = Stats(wounded);
        int con = stats.AbilityModifier(Ability.Constitution);
        var rested = Rests.ShortRest(stats, new ScriptedRandomSource([3]), maxHitDice: 1).Sheet;
        Assert.Equal(1 + (3 + con) * 2, rested.CurrentHitPoints);
    }

    [Fact]
    public void TheBroochOfShielding_IgnoresMagicMissile_AndGlovesSnareMissiles()
    {
        var brooch = Stats(Wearing(FightTests.Thorin(), "brooch-of-shielding"));
        Assert.Contains("magic-missile", brooch.SpellDamageImmunities);
        Assert.Contains(DamageType.Force, brooch.Resistances);

        // Pip, hit by the goblin's shortbow for 5: the gloves take 1d10 [3] + Dex off it.
        var pip = Wearing(FightTests.Pip(), "gloves-of-missile-snaring");
        Assert.NotNull(Stats(pip).MissileSnaringSource);
        // A hand free: the weapons put away.
        pip = pip with { Inventory = [.. pip.Inventory.Select(e => Catalog.Items[e.ItemId] is WeaponDefinition ? e with { Equipped = false } : e)] };
        Assert.True(Equipment.FreeHands(pip, Catalog) > 0);
        var fight = Fight.Start(Catalog, pip, [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)], new ScriptedRandomSource([2, 20, 15, 3, 3]));
        Assert.Contains("Gants piégeurs de projectiles 1d10 [3]", Log(fight));
        Assert.Equal(Stats(pip).MaxHitPoints, fight.Player.HitPoints);
    }

    [Fact]
    public void ItemsCastingSpells_AtWill_OrWithTheirOwnAttackBonus()
    {
        var hat = Stats(Wearing(FightTests.Thorin(), "hat-of-disguise"));
        var plan = Spellcasting.PlanScroll(hat, Catalog.Spells["disguise-self"]);
        Assert.Equal(CastCost.AtWill, plan.Cost);
        // Not worn, the hat casts nothing.
        Assert.Throws<Rpg.Localization.LocalizedException>(() => Spellcasting.PlanScroll(Stats(Owning(FightTests.Thorin(), "hat-of-disguise")), Catalog.Spells["disguise-self"]));

        var circlet = Wearing(FightTests.Thorin(), "circlet-of-blasting");
        var blast = Spellcasting.PlanScroll(Stats(circlet), Catalog.Spells["scorching-ray"]);
        Assert.Equal((CastCost.Charge, 5), (blast.Cost, blast.Spell.FixedAttackBonus!.Value));
        var fight = Fight.Start(Catalog, circlet, [new EnemyGroup("zombie", 1, CombatRange.Near)], new ScriptedRandomSource([20, 1, 10, 1, 1, 10, 1, 1, 10, 1, 1, 1, 1]));
        fight.CastSpell("scorching-ray", fight.Enemies[0].Id, scroll: true);
        Assert.Contains("+5 Diadème de destruction", Log(fight));
        Assert.Equal(0, MagicItems.ChargesLeft(fight.ResultingSheet, Catalog.Items["circlet-of-blasting"]));

        // The Ring of Jumping casts Jump on its wearer only.
        var ring = Character(Wearing(FightTests.Thorin(), "ring-of-jumping"));
        var other = ring.Apply(GmAction.Create(Srd521GameRules.CastSpell, new { spell = "jump", mode = "parchemin", target = "Mira" }));
        Assert.Contains("que sur son porteur", ((GmActionRejected)other).Reason.French);
    }

    [Fact]
    public void TheBagOfHolding_CarriesWeightForFree()
    {
        var sheet = Owning(FightTests.Thorin(), "crowbar", "crowbar", "crowbar");
        decimal before = Stats(sheet).CarriedWeight;
        Assert.True(Stats(Owning(sheet, "bag-of-holding")).CarriedWeight <= before - 15 + 5);
    }
    [Fact]
    public void ThePipesOfHaunting_FrightenTheEnemiesWithin30Feet_AndASuccessGivesImmunity()
    {
        var thorin = Owning(FightTests.Thorin(), "pipes-of-haunting");
        // Initiative 20, 1, 1; the first goblin fails its Wisdom save (1), the second succeeds (20).
        var fight = Fight.Start(Catalog, thorin, [new EnemyGroup("goblin-warrior", 2, CombatRange.Near)], new ScriptedRandomSource([20, 1, 1, 1, 20]));
        Assert.True(FightCommands.Execute(fight, "utiliser flûte"));
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Frightened));
        Assert.False(fight.Enemies[1].Conditions.Has(Condition.Frightened));
        Assert.Contains("Flûte terrifiante (action Magie) : JS de Sagesse DD 15 ou Effrayé — 2 charge(s) restante(s).", Log(fight));
        Assert.True(fight.Player.ActionUsed);
        Assert.Equal(2, MagicItems.ChargesLeft(fight.ResultingSheet, Catalog.Items["pipes-of-haunting"]));
        // Out of fights, the GM narrates it.
        Assert.IsType<GmActionRejected>(Use(Character(thorin), "pipes-of-haunting"));
    }

    [Fact]
    public void TheGemOfBrightness_BlindsOneCreature_OrEveryEnemyInItsCone()
    {
        var thorin = Owning(FightTests.Thorin(), "gem-of-brightness");
        var gem = Catalog.Items["gem-of-brightness"];
        var beam = Fight.Start(Catalog, thorin, [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], new ScriptedRandomSource([20, 1, 1]));
        Assert.True(FightCommands.Execute(beam, "utiliser gemme 1"));
        Assert.True(beam.Enemies[0].Conditions.Has(Condition.Blinded));
        Assert.Equal(49, MagicItems.ChargesLeft(beam.ResultingSheet, gem));

        // The Cone (5 charges) reaches the melee and near bands, not the far one.
        var cone = Fight.Start(Catalog, thorin, [new EnemyGroup("goblin-warrior", 1, CombatRange.Melee), new EnemyGroup("goblin-warrior", 1, CombatRange.Near),
            new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], new ScriptedRandomSource([20, 1, 1, 1, 1, 1]));
        Assert.Null(cone.CanUseItem("gem-of-brightness", cone: true));
        Assert.True(FightCommands.Execute(cone, "utiliser gemme cône"));
        Assert.Equal([true, true, false], cone.Enemies.Select(e => e.Conditions.Has(Condition.Blinded)));
        Assert.Equal(45, MagicItems.ChargesLeft(cone.ResultingSheet, gem));
    }

    [Fact]
    public void TheDustOfSneezingAndChoking_TakesEveryoneWithin30Feet_AndChokingExhaustionEndsWithIt()
    {
        var thorin = Owning(FightTests.Thorin(), "dust-of-sneezing-and-choking");
        // Initiative 20, 1, 1; Thorin fails (1), the zombie (Undead) succeeds automatically, the goblin succeeds (20).
        var fight = Fight.Start(Catalog, thorin, [new EnemyGroup("zombie", 1, CombatRange.Melee), new EnemyGroup("goblin-warrior", 1, CombatRange.Near)],
            new ScriptedRandomSource([20, 1, 1, 1, 20, 20, 1, 1, 1, 1, 1, 1]));
        Assert.True(FightCommands.Execute(fight, "utiliser poudre à éternuer"));
        Assert.DoesNotContain(fight.ResultingSheet.Inventory, e => e.ItemId == "dust-of-sneezing-and-choking");
        Assert.Contains("Zombi (Mort-vivant) réussit automatiquement.", Log(fight));
        Assert.True(fight.Player.Conditions.Has(Condition.Incapacitated));
        Assert.False(fight.Enemies[1].Conditions.Has(Condition.Incapacitated));
        // The fight would not leave the condition on the sheet.
        Assert.DoesNotContain(Condition.Incapacitated, fight.ResultingSheet.ActiveConditions);

        // End of Thorin's turn: 1 Exhaustion level for choking, then the save (20) ends both.
        fight.EndTurn();
        Assert.Contains("s’asphyxie : Épuisement 1", Log(fight));
        Assert.False(fight.Player.Conditions.Has(Condition.Incapacitated));
        Assert.Equal(0, fight.Player.Conditions.ExhaustionLevel);
    }

    [Fact]
    public void AnElementalGem_IsBrokenToSummonItsElemental_ForTheFight()
    {
        var thorin = Owning(FightTests.Thorin(), "elemental-gem-blue-sapphire");
        var fight = Fight.Start(Catalog, thorin, [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)], new ScriptedRandomSource([20, 1]));
        Assert.True(FightCommands.Execute(fight, "utiliser gemme élémentaire"));
        var elemental = Assert.Single(fight.Allies);
        Assert.Equal("air-elemental", elemental.Monster!.Id);
        Assert.Equal(fight.Order.ToList().IndexOf(fight.Player) + 1, fight.Order.ToList().IndexOf(elemental));
        Assert.True(fight.Player.ActionUsed);
        Assert.Contains("Gemme élémentaire (saphir bleu) (action Utilisation).", Log(fight));
        Assert.DoesNotContain(fight.ResultingSheet.Inventory, e => e.ItemId == "elemental-gem-blue-sapphire");
        // It leaves with the fight: never a follower; saved with the fight.
        Assert.Empty(fight.Summoned);
        Assert.Equal("elemental-gem-blue-sapphire", Fight.Restore(Catalog, fight.Save(), new SeededRandomSource(1)).Allies.Single().SummonItem);
        // Out of fights, the GM narrates it.
        Assert.IsType<GmActionRejected>(Use(Character(thorin), "elemental-gem-blue-sapphire"));
    }

    [Fact]
    public void DustOfDisappearance_MakesEveryoneInMeleeInvisible_UntilTheyAttack()
    {
        var thorin = Owning(FightTests.Thorin(), "dust-of-disappearance");
        // Initiative 20, 1, 1; the dust's 2d4: 3 + 2 minutes.
        var fight = Fight.Start(Catalog, thorin, [new EnemyGroup("goblin-warrior", 1, CombatRange.Melee), new EnemyGroup("goblin-warrior", 1, CombatRange.Far)],
            new ScriptedRandomSource([20, 1, 1, 3, 2]));
        Assert.True(FightCommands.Execute(fight, "utiliser poussière de disparition"), Log(fight));
        Assert.True(fight.Player.ActionUsed);
        Assert.Contains("Invisibles pendant 2d4 [3, 2] = 5 minutes", Log(fight));
        Assert.True(fight.Player.Conditions.Has(Condition.Invisible));
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Invisible));
        Assert.False(fight.Enemies[1].Conditions.Has(Condition.Invisible));
        Assert.Contains(fight.ResultingSheet.Effects, e => e.Id == TimedEffect.OfItem("dust-of-disappearance") && e.Minutes == 5);
        Assert.DoesNotContain(fight.ResultingSheet.Inventory, e => e.ItemId == "dust-of-disappearance");
        Assert.True(Fight.Restore(Catalog, fight.Save(), new SeededRandomSource(1)).Enemies[0].Conditions.Has(Condition.Invisible));

        // Still Invisible in the next fight, until the character attacks (with Advantage).
        var next = Fight.Start(Catalog, fight.ResultingSheet, [new EnemyGroup("goblin-warrior", 1, CombatRange.Melee)],
            new ScriptedRandomSource([20, 1, 15, 3, 1, 1, 1, 1, 1, 1, 1, 1]));
        Assert.True(next.Player.Conditions.Has(Condition.Invisible));
        next.Attack("greatsword", next.Enemies[0].Id);
        Assert.Contains("Avantage", Log(next));
        Assert.Contains("Poussière de disparition : Thorin n’est plus Invisible.", Log(next));
        Assert.False(next.Player.Conditions.Has(Condition.Invisible));
        Assert.Empty(next.ResultingSheet.ItemEffects);
    }

    [Fact]
    public void DustOfDisappearance_OutsideFights_HidesTheParty_ForTheRolledMinutes()
    {
        var pc = Character(Owning(FightTests.Thorin(), "dust-of-disappearance"));
        var action = GmAction.Create(Srd521GameRules.UseItem, new { item = "Poussière de disparition", target = "soi-même" });
        Assert.IsType<GmRollRequired>(pc.Apply(action));
        var resolution = pc.Roll(action, new ScriptedRandomSource([2, 2]));
        Assert.Contains("2d4 [2, 2] = 4 minutes", resolution.Detail.French);
        Assert.Contains(pc.Sheet.Effects, e => e.Id == TimedEffect.OfItem("dust-of-disappearance") && e.Minutes == 4);
        Assert.DoesNotContain(pc.Sheet.Inventory, e => e.ItemId == "dust-of-disappearance");
    }

    [Fact]
    public void TheBagOfTricks_RollsItsCreature_ThreeTimesADawn()
    {
        var thorin = Owning(FightTests.Thorin(), "bag-of-tricks");
        // Initiative 20, 1; the gray bag's 1d8 gives 7: a Dire Wolf.
        var fight = Fight.Start(Catalog, thorin, [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)], new ScriptedRandomSource([20, 1, 7]));
        Assert.True(FightCommands.Execute(fight, "utiliser sac à malices"));
        Assert.Equal("dire-wolf", Assert.Single(fight.Allies).Monster!.Id);
        Assert.Equal(2, MagicItems.ChargesLeft(fight.ResultingSheet, Catalog.Items["bag-of-tricks"]));
        Assert.Contains(fight.ResultingSheet.Inventory, e => e.ItemId == "bag-of-tricks");
        Assert.NotNull(fight.CanUseItem("bag-of-tricks"));
    }

    [Fact]
    public void TheStaffOfThePython_BecomesASnake_AndComesBackUnlessItDies()
    {
        var thorin = Wearing(FightTests.Thorin(), "staff-of-the-python");
        var fight = Fight.Start(Catalog, thorin, [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)], new SeededRandomSource(5));
        while (fight.Current != fight.Player)
            fight.EndTurn();
        Assert.True(FightCommands.Execute(fight, "utiliser bâton du python"));
        var snake = Assert.Single(fight.Allies);
        Assert.Equal("giant-constrictor-snake", snake.Monster!.Id);
        // A snake while the fight goes on.
        Assert.DoesNotContain(fight.ResultingSheet.Inventory, e => e.ItemId == "staff-of-the-python");
        CombatTactics.AutoResolve(fight);
        Assert.True(fight.IsOver);
        // The snake lived: the staff is picked up again (unequipped).
        Assert.False(snake.Killed);
        Assert.Contains(fight.ResultingSheet.Inventory, e => e.ItemId == "staff-of-the-python" && !e.Equipped);
    }

    [Fact]
    public void WingedBootsAndTheBroom_GiveAFlySpeed_ThatFightsUse()
    {
        // Winged Boots: Magic action, one charge, a Fly Speed of 30 feet for an hour.
        var boots = Wearing(FightTests.Thorin(), "winged-boots");
        var fight = Fight.Start(Catalog, boots, [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], new ScriptedRandomSource([20, 1]));
        Assert.True(FightCommands.Execute(fight, "utiliser bottes ailées"), Log(fight));
        Assert.True(fight.Player.ActionUsed);
        Assert.Contains("Thorin utilise Bottes ailées (action Magie) : Vitesse de vol de 9 m pendant 1 h — 3 charge(s) restante(s).", Log(fight));
        Assert.Equal(30, Stats(fight.ResultingSheet).FlySpeed);
        Assert.Equal(3, MagicItems.ChargesLeft(fight.ResultingSheet, Catalog.Items["winged-boots"]));
        Assert.Contains(fight.ResultingSheet.Effects, e => e.Id == TimedEffect.OfItem("winged-boots") && e.Minutes == 60);

        // Broom of Flying: at will, 50 feet; fights move at the better of Speed and Fly Speed.
        var pc = Character(Wearing(FightTests.Thorin(), "broom-of-flying"));
        var result = Use(pc, "Balai volant");
        Assert.True(result is GmActionApplied, (result as GmActionRejected)?.Reason.French);
        Assert.Contains(pc.Sheet.Inventory, e => e.ItemId == "broom-of-flying");
        Assert.Equal(50, Stats(pc.Sheet).FlySpeed);
        var flying = Fight.Start(Catalog, pc.Sheet, [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], new ScriptedRandomSource([20, 1]));
        Assert.Equal(50, flying.Speed(flying.Player));
        // Not attuned (in the pack): no flight.
        Assert.IsType<GmActionRejected>(Use(Character(Owning(FightTests.Thorin(), "winged-boots")), "winged-boots"));
        // The Fly spell: 60 feet.
        Assert.Equal(Spellcasting.FlySpeed, Stats(FightTests.Thorin() with { ActiveSpells = [Spellcasting.FlyEffect] }).FlySpeed);
    }

    [Fact]
    public void TheLanternOfRevealing_AndSeeInvisibility_ShowInvisibleCreatures()
    {
        var thorin = Owning(FightTests.Thorin(), "dust-of-disappearance");
        // The dust makes Thorin and the goblin in melee Invisible.
        Fight Dusted(CharacterSheet sheet)
        {
            var fight = Fight.Start(Catalog, sheet, [new EnemyGroup("goblin-warrior", 1, CombatRange.Melee)], new ScriptedRandomSource([20, 1, 3, 2]));
            Assert.True(FightCommands.Execute(fight, "utiliser poussière de disparition"), Log(fight));
            return fight;
        }
        bool TargetUnseen(Fight fight) => fight.BuildAttack(fight.Player, fight.AttacksOf(fight.Player)[0], fight.Enemies[0], CombatRange.Melee)
            .AdvantageSources.Any(a => a.Source.French == "cible Invisible");
        bool AttackerUnseen(Fight fight) => fight.BuildAttack(fight.Enemies[0], fight.AttacksOf(fight.Enemies[0])[0], fight.Player, CombatRange.Melee)
            .AdvantageSources.Any(a => a.Mode == RollMode.Advantage && a.Source.French == "Invisible");

        var plain = Dusted(thorin);
        Assert.True(TargetUnseen(plain));
        Assert.True(AttackerUnseen(plain));

        // A lit Lantern of Revealing set down: everyone in its Bright Light (30 feet) is seen.
        var lantern = Dusted(thorin with { Ground = [new InventoryEntry("lantern-of-revealing")] });
        Assert.True(lantern.Revealed(lantern.Enemies[0]));
        Assert.False(TargetUnseen(lantern));
        Assert.False(AttackerUnseen(lantern));

        // See Invisibility: the caster sees the goblin; the goblin does not see Thorin.
        var spell = Dusted(thorin with { ActiveSpells = [Spellcasting.SeeInvisibilityEffect] });
        Assert.False(TargetUnseen(spell));
        Assert.Contains(spell.BuildAttack(spell.Player, spell.AttacksOf(spell.Player)[0], spell.Enemies[0], CombatRange.Melee).AdvantageSources,
            a => a.Mode == RollMode.Advantage && a.Source.French == "Invisible");
        // See Invisibility lasts an hour: it survives the fight.
        Assert.Contains(Spellcasting.SeeInvisibilityEffect, Spellcasting.EndShortEffects(thorin with { ActiveSpells = [Spellcasting.SeeInvisibilityEffect] }, afterFight: true).ActiveSpells);
    }

    [Fact]
    public void OilOfSlipperiness_GivesFreedomOfMovement_OrIsPouredAsGrease()
    {
        // Outside fights: 10 minutes to apply, Freedom of Movement for 8 hours.
        var pc = Character(Owning(FightTests.Thorin(), "oil-of-slipperiness"));
        var result = Use(pc, "Huile d’insaisissabilité");
        Assert.True(result is GmActionApplied, (result as GmActionRejected)?.Reason.French);
        Assert.Contains("s’enduit de Huile d’insaisissabilité (10 minutes)", ((GmActionApplied)result).Note.French);
        Assert.NotNull(Stats(pc.Sheet).FreedomOfMovementSource);
        Assert.Contains(pc.Sheet.Effects, e => e.Id == TimedEffect.OfItem("oil-of-slipperiness") && e.Minutes == 8 * 60);

        // In a fight: poured on the ground (Magic action), Grease on the enemies in melee; DC 8 + Dex + proficiency.
        var thorin = Owning(FightTests.Thorin(), "oil-of-slipperiness");
        var fight = Fight.Start(Catalog, thorin, [new EnemyGroup("goblin-warrior", 1, CombatRange.Melee), new EnemyGroup("goblin-warrior", 1, CombatRange.Near)],
            new ScriptedRandomSource([20, 1, 1, 1]));
        Assert.True(FightCommands.Execute(fight, "utiliser huile d’insaisissabilité"), Log(fight));
        Assert.True(fight.Player.ActionUsed);
        Assert.DoesNotContain(fight.ResultingSheet.Inventory, e => e.ItemId == "oil-of-slipperiness");
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Prone));
        Assert.False(fight.Enemies[1].Conditions.Has(Condition.Prone));
        var area = Assert.Single(fight.LingeringAreas);
        Assert.Equal((CombatRange.Melee, Consumables.ThrowDc(Stats(thorin))), (area.Band, area.Dc));
        Assert.Single(Fight.Restore(Catalog, fight.Save(), new SeededRandomSource(1)).LingeringAreas);
        // Difficult Terrain: stepping into it costs the enemies 10 feet more.
        var bare = Fight.Start(Catalog, thorin, [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)], new ScriptedRandomSource([20, 1]));
        Assert.Equal(bare.StepCostFor(bare.Enemies[0], CombatRange.Near, CombatRange.Melee) + 10, fight.StepCostFor(fight.Enemies[1], CombatRange.Near, CombatRange.Melee));
    }

    [Fact]
    public void FreedomOfMovement_SlipsOutOfAGrapple_AtTheStartOfTheTurn()
    {
        var sheet = Consumables.WithLastingEffect(FightTests.Thorin(), (GearDefinition)Catalog.Items["oil-of-slipperiness"]);
        Assert.NotNull(Stats(sheet).FreedomOfMovementSource);
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var fight = Fight.Start(Catalog, sheet, [new EnemyGroup("giant-constrictor-snake", 1, CombatRange.Melee)], new SeededRandomSource(seed));
            for (int turn = 0; turn < 8 && !fight.IsOver; turn++)
            {
                // Each turn of Thorin starts free of any grapple.
                Assert.False(fight.Player.Conditions.Has(Condition.Grappled), Log(fight));
                fight.EndTurn();
            }
            if (Log(fight).Contains("glisse hors de la prise"))
                return;
        }
        Assert.Fail("The snake never grappled Thorin.");
    }

    [Fact]
    public void TheHelmOfTelepathy_CastsEachOfItsSpells_OncePerDawn()
    {
        var stats = Stats(Wearing(FightTests.Thorin(), "helm-of-telepathy"));
        var plan = Spellcasting.PlanScroll(stats, Catalog.Spells["suggestion"]);
        Assert.Equal((CastCost.Daily, 13), (plan.Cost, plan.FixedDc!.Value));
        var sheet = Spellcasting.Cast(stats.Sheet, plan);
        Assert.Null(MagicItems.WandOf(Stats(sheet), "suggestion"));
        Assert.NotNull(MagicItems.WandOf(Stats(sheet), "detect-thoughts"));
        var (dawn, notes) = MagicItems.Dawn(sheet, Catalog, new ScriptedRandomSource([1]));
        Assert.NotNull(MagicItems.WandOf(Stats(dawn), "suggestion"));
        Assert.Single(notes);
    }

    [Fact]
    public void ThePipesOfTheSewers_CallSwarmsOfRats_ThatFollowWhileThePiperPlays()
    {
        var thorin = Wearing(FightTests.Thorin(), "pipes-of-the-sewers");
        // Initiative 20, 1; the first swarm fails its Wisdom save (1), the second succeeds (20).
        var fight = Fight.Start(Catalog, thorin, [new EnemyGroup("ogre", 1, CombatRange.Far)], new ScriptedRandomSource([20, 1, 1, 20, .. Enumerable.Repeat(1, 40)]));
        Assert.True(FightCommands.Execute(fight, "utiliser flûte des égouts 2"), Log(fight));
        Assert.True(fight.Player.ActionUsed && fight.Player.BonusActionUsed);
        var swarm = Assert.Single(fight.Allies);
        Assert.Equal("swarm-of-rats", swarm.Monster!.Id);
        Assert.Contains("résiste à la mélodie et s’en va", Log(fight));
        Assert.Equal(1, MagicItems.ChargesLeft(fight.ResultingSheet, Catalog.Items["pipes-of-the-sewers"]));
        Assert.NotNull(fight.CanUseItem("pipes-of-the-sewers", count: 2));

        // Thorin played this turn: the swarm stays; on his next turn, ending it without playing lets it go.
        fight.EndTurn();
        Assert.False(swarm.Dead, Log(fight));
        while (fight.Current != fight.Player && !fight.IsOver)
            fight.EndTurn();
        Assert.Null(fight.CanUseItem("pipes-of-the-sewers"));
        fight.EndTurn();
        Assert.True(swarm.Vanished, Log(fight));
        Assert.Contains("ne joue plus de la flûte", Log(fight));
    }

    [Fact]
    public void ThePipesOfTheSewers_KeepRatsIndifferent_UntilThePiperHarmsThem()
    {
        var thorin = Wearing(FightTests.Thorin(), "pipes-of-the-sewers");
        var fight = Fight.Start(Catalog, thorin, [new EnemyGroup("giant-rat", 2, CombatRange.Melee)], new SeededRandomSource(2));
        Assert.True(fight.IndifferentTo(fight.Enemies[0], fight.Player));
        int hp = fight.Player.HitPoints;
        while (fight.Current != fight.Player)
            fight.EndTurn();
        Assert.Equal(hp, fight.Player.HitPoints);
        var unpiped = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("giant-rat", 1, CombatRange.Melee)], new SeededRandomSource(2));
        Assert.False(unpiped.IndifferentTo(unpiped.Enemies[0], unpiped.Player));
        fight.Attack("greatsword", fight.Enemies[0].Id);
        Assert.False(fight.IndifferentTo(fight.Enemies[0], fight.Player));
        Assert.True(fight.IndifferentTo(fight.Enemies[1], fight.Player));
    }

    [Fact]
    public void TheGreaseSpell_TopplesTheEnemiesThere_AndThoseEndingTheirTurnInIt()
    {
        var elora = Owning(Pregenerated.OfClass("wizard")!, Crafting.ScrollId("grease"));
        var fight = Fight.Start(Catalog, elora, [new EnemyGroup("zombie", 2, CombatRange.Melee)], new SeededRandomSource(4));
        while (fight.Current != fight.Player)
            fight.EndTurn();
        fight.CastSpell("grease", fight.Enemies[0].Id, scroll: true);
        var area = Assert.Single(fight.LingeringAreas);
        Assert.Equal((CombatRange.Melee, Stats(elora).SpellSaveDc(Ability.Intelligence)), (area.Band, area.Dc));
        Assert.Contains("Graisse couvre le sol", Log(fight));
        // A zombie ending its turn in the grease saves again (unless already Prone).
        for (int turn = 0; turn < 3 && !fight.IsOver; turn++)
            fight.EndTurn();
        Assert.Contains("  Graisse : Zombi", Log(fight));
    }

    /// <summary>Magic ammunition: the best piece carried is nocked first, carries its bonus and is the one spent.</summary>
    [Fact]
    public void MagicAmmunition_IsNockedFirst_AddsItsBonus_AndIsTheOneSpent()
    {
        var arrows = Catalog.Item<GearDefinition>("arrows-plus-2");
        Assert.Equal((2, Rarity.Rare, "arrows", 20), (arrows.MagicBonus, arrows.Rarity!.Value, arrows.AmmunitionFor, arrows.Pieces));
        Assert.Equal(Money.Gp(4_000 + 1), arrows.Price);

        var pip = FightTests.Pip();
        var bow = pip.Inventory.Select(e => Catalog.Items[e.ItemId]).OfType<WeaponDefinition>().First(w => w.AmmunitionId == "arrows");
        var sheet = Equipment.Equip(Owning(pip, "arrows-plus-2"), Catalog, "shortbow").Sheet;
        Assert.Equal("arrows-plus-2", Ammunition.Loaded(sheet, Catalog, bow)!.Id);
        Assert.Equal("arrows", Ammunition.Loaded(pip, Catalog, bow)!.Id);

        var fight = Fight.Start(Catalog, sheet, [new EnemyGroup("zombie", 1, CombatRange.Near)], new ScriptedRandomSource([20, 1, 15, 2, 2, 2, 2]));
        var shot = fight.AttacksOf(fight.Player).First(o => o.Id == bow.Id);
        Assert.Equal("arrows-plus-2", shot.AmmunitionId);
        Assert.Equal(2, fight.BuildAttack(fight.Player, shot, fight.Enemies[0], CombatRange.Near).Modifiers.Single(m => m.Source.English.StartsWith("Arrows", StringComparison.Ordinal)).Value);
        fight.Attack(shot.Id, fight.Enemies[0].Id);
        // The magic piece is the one spent, and the ordinary arrows are untouched.
        var after = fight.ResultingSheet;
        Assert.Equal(19, Ammunition.Left(after, arrows));
        Assert.Equal(20, Ammunition.Left(after, Catalog.Item<GearDefinition>("arrows")));
    }

    /// <summary>A weapon can have its own use (<c>ItemDefinition.Use</c>): the Staff of Power strikes and casts its spells.</summary>
    [Fact]
    public void AStaffThatIsAlsoAWeapon_StrikesWithItsBonus_AndCastsItsSpellsWithACharge()
    {
        var elora = Pregenerated.OfClass("wizard")!;
        var staff = Catalog.Item<WeaponDefinition>("staff-of-power");
        var wielding = Wearing(elora, "staff-of-power");
        var stats = Stats(wielding);
        Assert.Equal(2, staff.MagicBonus);
        Assert.Equal(Stats(elora).ArmorClass.Total + 2, stats.ArmorClass.Total);
        // Its spells are read from the staff like a wand's, whatever the wizard's own list.
        Assert.Equal(staff, MagicItems.WandOf(stats, "cone-of-cold"));
        Assert.Equal(staff, MagicItems.WandOf(stats, "magic-missile"));

        var fight = Fight.Start(Catalog, wielding, [new EnemyGroup("zombie", 2, CombatRange.Near)], new ScriptedRandomSource([20, 1, 1, 1, 1, 1, 1]));
        fight.CastSpell("magic-missile", fight.Enemies[0].Id, scroll: true);
        Assert.Equal(19, MagicItems.ChargesLeft(fight.ResultingSheet, staff));
        Assert.Contains("Projectile magique", Log(fight));
    }

    /// <summary>A magic weapon's extra damage: its own type or the weapon's, only against the creature types it names.</summary>
    [Fact]
    public void AMagicWeapon_DealsItsExtraDamage_OfItsOwnTypeAndAgainstItsCreatureTypes()
    {
        // Initiative 20 and 1, attack roll 18 (a hit, not a Critical Hit), then every damage die rolls 2.
        int[] dice = [20, 1, 18, .. Enumerable.Repeat(2, 12)];
        var thorin = FightTests.Thorin();
        CharacterSheet Wielding(string item) => thorin with { Inventory = [.. thorin.Inventory.Select(e => e.ItemId == "greatsword" ? e with { ItemId = item } : e)] };

        // Flame Tongue (a Longsword): 2d6 Fire on every hit, rolled and resisted apart from the weapon's Slashing damage.
        var fight = Fight.Start(Catalog, Wielding("flame-tongue"), [new EnemyGroup("zombie", 1, CombatRange.Melee)], new ScriptedRandomSource(dice));
        fight.Attack("flame-tongue", "zombie");
        Assert.Contains("Arme ardente 2d6", Log(fight));
        Assert.Equal(15 - (2 + 3) - (2 + 2), fight.Enemies[0].HitPoints); // 1d8 + Strength, then 2d6 Fire

        // Dragon Slayer: 3d6 of the weapon's own type, against a Dragon only.
        var zombies = Fight.Start(Catalog, Wielding("dragon-slayer"), [new EnemyGroup("zombie", 1, CombatRange.Melee)], new ScriptedRandomSource(dice));
        zombies.Attack("dragon-slayer", "zombie");
        Assert.DoesNotContain("Tueuse de dragons 3d6", Log(zombies));
        Assert.Equal(15 - (2 + 3 + 1), zombies.Enemies[0].HitPoints);
        var dragon = Fight.Start(Catalog, Wielding("dragon-slayer"), [new EnemyGroup("black-dragon-wyrmling", 1, CombatRange.Melee)], new ScriptedRandomSource(dice));
        dragon.Attack("dragon-slayer", dragon.Enemies[0].Id);
        Assert.Contains("Tueuse de dragons 3d6", Log(dragon));
        Assert.Equal(2 + 3 + 1 + (2 + 2 + 2), dragon.Enemies[0].MaxHitPoints - dragon.Enemies[0].HitPoints);
    }

    [Fact]
    public void ItemsWithAConditionalBonus_ApplyItOnlyWhenItHolds()
    {
        var thorin = FightTests.Thorin();
        // Bracers of Defense: +2 only without armor and without a Shield.
        var armored = Stats(Wearing(thorin, "bracers-of-defense"));
        Assert.DoesNotContain(armored.ArmorClass.Parts, p => p.Source.English == "Bracers of Defense");
        var bare = thorin with { Inventory = [.. thorin.Inventory.Where(e => Catalog.Items[e.ItemId] is not ArmorDefinition)] };
        Assert.Equal(Stats(bare).ArmorClass.Total + 2, Stats(Wearing(bare, "bracers-of-defense")).ArmorClass.Total);

        // Robe of the Archmagi: base Armor Class 15 + Dexterity without armor, +2 to the spell save DC and to spell attacks.
        var elora = Pregenerated.OfClass("wizard")!;
        var robed = Stats(Wearing(elora, "robe-of-the-archmagi"));
        Assert.Equal(15 + robed.AbilityModifier(Ability.Dexterity), robed.ArmorClass.Total);
        Assert.Equal(Stats(elora).SpellSaveDc(Ability.Intelligence) + 2, robed.SpellSaveDc(Ability.Intelligence));
        Assert.Equal(Stats(elora).SpellAttackBonus(Ability.Intelligence) + 2, robed.SpellAttackBonus(Ability.Intelligence));
        // The Wand of the War Mage raises spell attack rolls only.
        var wanded = Stats(Wearing(elora, "wand-of-the-war-mage-2"));
        Assert.Equal(Stats(elora).SpellAttackBonus(Ability.Intelligence) + 2, wanded.SpellAttackBonus(Ability.Intelligence));
        Assert.Equal(Stats(elora).SpellSaveDc(Ability.Intelligence), wanded.SpellSaveDc(Ability.Intelligence));
    }

    [Fact]
    public void TheArrowCatchingShieldAndCloakOfDisplacement_ActOnTheAttacksAgainstTheirBearer()
    {
        // Arrow-Catching Shield: its +2 Armor Class against ranged attacks is a penalty on the archer's roll.
        var shielded = Wearing(FightTests.Thorin(), "arrow-catching-shield");
        var fight = Fight.Start(Catalog, shielded, [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], new SeededRandomSource(1));
        var goblin = fight.Enemies[0];
        var bow = fight.AttacksOf(goblin).First(o => !o.Melee);
        var melee = fight.AttacksOf(goblin).First(o => o.Melee);
        Assert.Equal(-2, fight.BuildAttack(goblin, bow, fight.Player, CombatRange.Far).Modifiers.Single(m => m.Source.English == "Arrow-Catching Shield").Value);
        Assert.DoesNotContain(fight.BuildAttack(goblin, melee, fight.Player, CombatRange.Melee).Modifiers, m => m.Source.English == "Arrow-Catching Shield");

        // Cloak of Displacement: Disadvantage on attacks against the wearer until it takes damage.
        var cloaked = Wearing(FightTests.Thorin(), "cloak-of-displacement");
        var second = Fight.Start(Catalog, cloaked, [new EnemyGroup("goblin-warrior", 1, CombatRange.Melee)], new SeededRandomSource(1));
        var attacker = second.Enemies[0];
        var scimitar = second.AttacksOf(attacker).First(o => o.Melee);
        Assert.Equal(RollMode.Disadvantage, second.BuildAttack(attacker, scimitar, second.Player, CombatRange.Melee).EffectiveMode);
        // The goblin's own attack is rolled against it, and the wearer's next turn clears whatever damage suppressed.
        second.EndTurn();
        while (second.Current != second.Player && !second.IsOver)
            second.EndTurn();
        Assert.Contains("Cape de déplacement", Log(second));
        Assert.False(second.Player.DisplacementSuppressed, Log(second));
        // Damage suppresses it: the attacks that follow are rolled normally.
        second.Player.DisplacementSuppressed = true;
        Assert.Equal(RollMode.Normal, second.BuildAttack(attacker, scimitar, second.Player, CombatRange.Melee).EffectiveMode);
    }

    /// <summary>The rare, very rare and legendary items whose rules are grants: one item at a time (3 attuned items at most).</summary>
    [Fact]
    public void TheHigherRarities_GiveTheirScores_ResistancesAndImmunities()
    {
        Assert.Equal(21, Stats(Wearing(FightTests.Thorin(), "belt-of-giant-strength-hill")).Abilities.Strength);
        Assert.Equal(29, Stats(Wearing(FightTests.Thorin(), "belt-of-giant-strength-storm")).Abilities.Strength);
        Assert.Equal(Stats(FightTests.Thorin()).Abilities.Dexterity + 2, Stats(Wearing(FightTests.Thorin(), "ioun-stone-agility")).Abilities.Dexterity);
        Assert.Contains(DamageType.Fire, Stats(Wearing(FightTests.Thorin(), "ring-of-resistance-fire")).Resistances);
        Assert.Contains(Condition.Poisoned, Stats(Wearing(FightTests.Thorin(), "periapt-of-proof-against-poison")).ConditionImmunities);
        Assert.Equal(120, Stats(Wearing(FightTests.Thorin(), "robe-of-eyes")).Darkvision);

        // Dragon Scale Mail (Red): Scale Mail that gives +1 to Armor Class and Resistance to the dragon's damage type.
        var scales = Stats(Wearing(FightTests.Thorin(), "dragon-scale-mail-red"));
        Assert.Contains(DamageType.Fire, scales.Resistances);
        Assert.Equal(Stats(Wearing(FightTests.Thorin(), "scale-mail")).ArmorClass.Total + 1, scales.ArmorClass.Total);
    }

    [Fact]
    public void AWandOfFireballs_CastsFireballWithItsOwnSaveDc_AndAFigurineSummonsItsCreature()
    {
        var thorin = Wearing(FightTests.Thorin(), "wand-of-fireballs");
        var wand = Catalog.Items["wand-of-fireballs"];
        Assert.Equal(wand, MagicItems.WandOf(Stats(thorin), "fireball"));

        var fight = Fight.Start(Catalog, thorin, [new EnemyGroup("goblin-warrior", 3, CombatRange.Far)], new SeededRandomSource(3));
        while (fight.Current != fight.Player)
            fight.EndTurn();
        fight.CastSpell("fireball", fight.Enemies[0].Id, scroll: true);
        // The wand's own save DC, not the wielder's, and one charge spent.
        Assert.Contains("DD 15", Log(fight));
        Assert.Equal(6, MagicItems.ChargesLeft(fight.ResultingSheet, wand));

        // A Figurine of Wondrous Power spends its only charge, which comes back at the next dawn (the game's rule for the SRD's several days).
        var figurine = Catalog.Items["figurine-of-wondrous-power-onyx-dog"];
        var dogFight = Fight.Start(Catalog, Owning(FightTests.Thorin(), figurine.Id), [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)], new ScriptedRandomSource([20, 1]));
        Assert.True(FightCommands.Execute(dogFight, "utiliser figurine merveilleuse (chien d’onyx)"));
        Assert.Equal("mastiff", Assert.Single(dogFight.Allies).Monster!.Id);
        var sheet = dogFight.ResultingSheet;
        Assert.Contains(sheet.Inventory, e => e.ItemId == figurine.Id);
        Assert.Equal(0, MagicItems.ChargesLeft(sheet, figurine));
        Assert.Equal(1, MagicItems.ChargesLeft(MagicItems.Dawn(sheet, Catalog, new ScriptedRandomSource([1])).Sheet, figurine));
    }
}
