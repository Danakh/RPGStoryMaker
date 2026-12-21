using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Combat;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Tests;

/// <summary>Equipment of every Tier, heavy armor, and the medicines of the deep floors.</summary>
public class EquipmentTests
{
    private static readonly Catalog Content = Catalog.Instance;

    private static HitloawCharacter As(string job, int level = 10) =>
        new(CharacterBuilder.Recruit(job, Content.FindSpecies(Content.Job(job).Unlock.Species ?? "human"), Content.Job(job), level));

    [Fact]
    public void EveryTier_HasEveryWeaponAndArmor_AtThePricesOfTheRules()
    {
        (int Tier, long Price)[] prices = [(1, 500), (2, 2_500), (3, 8_000), (4, 50_000), (5, 400_000), (6, 0)];
        foreach (var (tier, price) in prices)
        {
            var items = Content.Items.Where(i => i.Tier == tier).ToList();
            Assert.All(items.Where(i => i.Kind == ItemKind.Weapon), i => Assert.Equal(price, i.Price));
            Assert.Superset(new HashSet<string?> { "dagger", "staff", "sword", "spear", "hammer", "axe", "bow" }, items.Where(i => i.Kind == ItemKind.Weapon).Select(i => i.Weapon).ToHashSet());
            Assert.Equal(3, items.Where(i => i.Kind == ItemKind.Armor).Select(i => i.Weight).Distinct().Count());
            Assert.Equal(3, items.Where(i => i.Kind == ItemKind.Extremity).Select(i => i.Slot).Distinct().Count());
            Assert.Contains(items, i => i.Tower);
            // What no price is known for is not for sale.
            Assert.Equal(price > 0, HitloawGameRules.Instance.Trade!.FindItem(items[0].Id) is not null);
        }
    }

    [Fact]
    public void HeavyArmor_IsForAFewJobs_AndCostsEvasionAndSilence()
    {
        var warrior = As("warrior", 40);
        int evasion = warrior.Stats.Evasion;
        warrior.Receive("steel-plate", 1);
        Assert.Equal("steel-plate", warrior.Sheet.Worn(Slots.Body)?.Id);
        Assert.Equal(9, warrior.Stats.Defense);
        Assert.Equal(evasion - 3, warrior.Stats.Evasion);
        // Unfavorable: three dice, the two worst kept.
        var (roll, _) = warrior.RollCheck(Stat.Agi, "stealth", 13, RollBias.Normal, new ScriptedRandomSource(9, 2, 3));
        Assert.Equal(5, roll.Natural);

        // The armor does not follow into a job that cannot carry it.
        warrior.Sheet = warrior.Sheet.ChangeJob(Content.Job("villager"));
        Assert.Null(warrior.Sheet.Worn(Slots.Body));
        Assert.Throws<LocalizedException>(() => warrior.Command("equip steel-plate"));
    }

    [Fact]
    public void TheGrowthDrug_GivesALevelWithoutItsStrength_AndStopsAfterFiftyDoses()
    {
        var hero = As("warrior", 9);
        var (hp, mp, str) = (hero.Stats.MaxHitPoints, hero.Stats.MaxMagicPoints, hero.Stats[Stat.Str]);
        hero.Receive("growth-drug", 52);
        hero.Command("use growth-drug");
        Assert.Equal(10, hero.Sheet.Level);
        Assert.Equal(2, hero.Stats.CombatRank);
        Assert.Equal((hp, mp, str), (hero.Stats.MaxHitPoints, hero.Stats.MaxMagicPoints, hero.Stats[Stat.Str]));
        for (int dose = 0; dose < 51; dose++)
            hero.Command("use growth-drug");
        Assert.Equal(9 + CharacterSheet.MaximumDoses, hero.Sheet.Level);
        // A level earned afterwards counts in full.
        hero.Sheet = hero.Sheet.Earn(Ranks.ExperienceToNext(hero.Sheet.Level));
        Assert.Equal(10, hero.Sheet.EarnedLevel);
    }

    [Fact]
    public void AnElixir_GivesEverythingBack_AndTheAllPurposePillEndsAConditionOnSix()
    {
        var hero = As("warrior", 20);
        hero.Sheet = hero.Sheet with { MissingHitPoints = 50, MissingMagicPoints = 15, Poison = 2 };
        hero.Receive("all-purpose-pill", 2);
        hero.Receive("elixir", 1);
        hero.Command("use all-purpose-pill", new ScriptedRandomSource(5, 1, 1, 1, 1, 1, 1));
        Assert.Equal((42, 7, 2), (hero.Sheet.MissingHitPoints, hero.Sheet.MissingMagicPoints, hero.Sheet.Poison));
        hero.Command("use all-purpose-pill", new ScriptedRandomSource(6, 1, 1, 1, 1, 1, 1));
        Assert.Equal(0, hero.Sheet.Poison);
        hero.Sheet = hero.Sheet with { MissingHitPoints = 50, Poison = 3 };
        hero.Command("use elixir");
        Assert.Equal((0, 0, 0), (hero.Sheet.MissingHitPoints, hero.Sheet.MissingMagicPoints, hero.Sheet.Poison));
    }

    [Fact]
    public void ShrubShavings_FreeAParalyzedCompanion_InAFight()
    {
        var hero = As("warrior", 10);
        var friend = As("explorer", 10);
        hero.Receive("shrub-shavings", 1);
        var fight = Fight.Start([new("c0", hero), new("c1", friend)], [new(Content.FindCreature("shaggy-ox-8")!, 1)], new SeededRandomSource(3), Surprised.Foes);
        var frozen = fight.Members.Last();
        frozen.Paralyzed = true;
        fight.UseItem(fight.Hero, Content.Item("shrub-shavings"), frozen);
        Assert.False(frozen.Paralyzed);
        Assert.Equal(0, hero.Sheet.Count("shrub-shavings"));
    }

    [Fact]
    public void PeopleToFight_CarryTheTierOfTheirRank()
    {
        string[] Worn(string id) => [.. CharacterBuilder.Equipment((PersonFoe)Content.FindCreature(id)!)];
        Assert.Contains("copper-axe", Worn("warrior-9"));
        Assert.Contains("iron-axe", Worn("warrior-20"));
        Assert.Contains("steel-axe", Worn("warrior-30"));
        Assert.Contains("damascus-bow", Worn("forest-ranger-55"));
        Assert.Contains("orichalcum-shirt", Worn("warrior-99"));
    }
}
