using Rpg.Core.Dice;
using Rpg.Game.World;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Tests.Combat;

namespace Rpg.Systems.Srd521.Tests.Characters;

/// <summary>
/// Magic items (milestone 4): +1/+2/+3 weapons, armor and shields generated from the equipment, worn items whose grants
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
}
