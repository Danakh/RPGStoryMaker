using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Combat;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Tests;

/// <summary>Monster cards, their powers, Card Fusion, Forge, the sacrifice charm and the ruin orb (RULES.md, 8.2 to 8.5).</summary>
public class CardTests
{
    private static readonly Catalog Content = Catalog.Instance;
    private const string Charm = "thread-bracelet+green-caterpillar";

    private static HitloawCharacter As(string job, int level, params string[] items)
    {
        var character = new HitloawCharacter(CharacterBuilder.Recruit(job, Content.FindSpecies(Content.Job(job).Unlock.Species ?? "human"), Content.Job(job), level) with { Money = 100_000 });
        foreach (var item in items)
        {
            character.Receive(item, 1);
            if (Content.Item(item).BodySlot is not null)
                character.Command($"equip {item}");
        }
        return character;
    }

    private static Fight Start(HitloawCharacter hero, string foe, ulong seed, Surprised? surprise = Surprised.Foes) =>
        Fight.Start([new FightMember("hero", hero, Tactics.Thrifty)], [new FoeGroup(Content.FindCreature(foe)!, 1)], new SeededRandomSource(seed), surprise);

    private static string LogOf(Fight fight) => string.Join("\n", fight.Log.Select(x => x.Text[Language.English]));

    /// <summary>The first fight, over many seeds, where something happened.</summary>
    private static Fight Until(Func<HitloawCharacter> hero, string foe, string command, Func<Fight, bool> happened)
    {
        for (ulong seed = 1; seed <= 400; seed++)
        {
            var fight = Start(hero(), foe, seed);
            fight.Act(command);
            if (happened(fight))
                return fight;
        }
        throw new InvalidOperationException("Never happened.");
    }

    private static GmAction Fusion(string item, string card, bool kobold = false, bool hired = true) => GmAction.Create("fuse_card",
        new { item, card, kobold = kobold ? "yes" : "no", smith = hired ? "a Blacksmith of the place, paid" : "un membre du groupe" });

    // ───── Items built from their id ─────

    [Fact]
    public void AnItemWithAPower_IsKnownByIdAndByName_InBothLanguages()
    {
        var sword = Content.Item("copper-short-sword+horned-rabbit");
        Assert.Equal("Copper short sword of the rabbit", sword.Name.English);
        Assert.Equal(15_000, sword.Price);
        Assert.Equal(sword.Id, Content.FindItem("épée courte en cuivre du lapin")?.Id);
        Assert.Equal(10_000, Content.Item(Charm).Price);
        Assert.Equal("copper-short-sword+horned-rabbit!", Content.FindItem("Copper short sword of the great rabbit")?.Id);
        Assert.Equal("card-cave-bat", Content.FindItem("Monster card (Cave Bat)")?.Id);

        // No slot for it, no power for it, the same power twice, an unknown species.
        Assert.Null(Content.FindItem("club+horned-rabbit"));
        Assert.Null(Content.FindItem("copper-short-sword+cave-bat"));
        Assert.Null(Content.FindItem("iron-short-sword+needle-bee+needle-bee"));
        Assert.Null(Content.FindItem("copper-short-sword+nobody"));
        Assert.NotNull(Content.FindItem("iron-short-sword+needle-bee+horned-rabbit"));
    }

    [Fact]
    public void SlotsFollowTheTier()
    {
        Assert.Equal([0, 0, 0, 0, 0, 0, 1, 1, 1, 1], Enumerable.Range(1, 10).Select(Content.Item("copper-short-sword").SlotsOn));
        Assert.Equal([0, 0, 0, 0, 0, 0, 1, 1, 2, 2], Enumerable.Range(1, 10).Select(Content.Item("iron-short-sword").SlotsOn));
        Assert.Equal(0, Content.Item("club").SlotsOn(10));
    }

    // ───── Cards ─────

    [Fact]
    public void ABlankCard_SaysNothing_UntilAnAltarNamesIt()
    {
        var hero = As("villager", 5, "blank-card-horned-rabbit", "blank-card-cave-bat");
        Assert.DoesNotContain("Rabbit", hero.Describe()[Language.English]);
        Assert.DoesNotContain(hero.View().Sections.SelectMany(s => s.Entries), e => e.Hint?[Language.English].Contains("circle", StringComparison.Ordinal) == true);
        Assert.Equal(2, hero.Sheet.Count("Blank monster card"));

        Assert.IsType<GmRollRequired>(hero.Apply(GmAction.Create("identify_card", new { })));
        hero.Roll(GmAction.Create("identify_card", new { }), new ScriptedRandomSource());
        hero.Roll(GmAction.Create("identify_card", new { }), new ScriptedRandomSource());
        Assert.Equal(1, hero.Sheet.Count("Monster card (Horned Rabbit)"));
        Assert.Equal(1, hero.Sheet.Count("card-cave-bat"));
        Assert.Equal(100_000 - 20, hero.Sheet.Money);
        Assert.IsType<GmActionRejected>(hero.Apply(GmAction.Create("identify_card", new { })));
    }

    [Fact]
    public void BlankCards_OfSeveralMonsters_AreSoldTogether()
    {
        var hero = As("villager", 5, "blank-card-horned-rabbit", "blank-card-cave-bat", "monster-card");
        Assert.Null(hero.CanRelease("monster-card", 3));
        hero.Release("monster-card", 2);
        Assert.Equal(1, hero.Sheet.Count("monster-card"));
        hero.Release("Carte de monstre vierge", 1);
        Assert.Equal(0, hero.Sheet.Count("monster-card"));
    }

    [Fact]
    public void Fusion_SucceedsWithAFreeSlot_AndTheItemStaysInHand()
    {
        var hero = As("warrior", 5, "copper-short-sword", "card-horned-rabbit");
        var roll = hero.Roll(Fusion("Copper short sword", "Horned Rabbit"), new ScriptedRandomSource(7));
        Assert.True(roll.Success);
        Assert.Equal("copper-short-sword+horned-rabbit", hero.Sheet.Weapon?.Id);
        Assert.Equal(0, hero.Sheet.Count("card-horned-rabbit"));
        Assert.Equal(100_000 - HitloawCharacter.FusionFee, hero.Sheet.Money);
    }

    [Theory]
    [InlineData("card-horned-rabbit", 6)]
    [InlineData("card-cave-bat", 10)]
    [InlineData("card-iron-troll", 10)]
    public void Fusion_WithoutASlotOrAPower_LosesBoth(string card, int die)
    {
        var hero = As("villager", 5, "copper-hammer", card);
        var roll = hero.Roll(Fusion("copper-hammer", card), new ScriptedRandomSource(die));
        Assert.False(roll.Success);
        Assert.Equal(0, hero.Sheet.Count("copper-hammer"));
        Assert.Equal(0, hero.Sheet.Count(card));
        Assert.Equal(1, hero.Sheet.Count("copper-ingot"));
        Assert.Equal(1, hero.Sheet.Count("planks"));
        // The player is not told which of the two was missing.
        Assert.DoesNotContain("slot", roll.Detail[Language.English] + roll.GmReport[Language.English]);
    }

    [Fact]
    public void ASecondFusion_KnowsTheFirstSlot_AndAKoboldCardStrengthensIt()
    {
        var hero = As("blacksmith", 30, "iron-short-sword+needle-bee", "card-horned-rabbit", "card-kobold-digger");
        int magic = hero.Stats.MagicPoints;
        // Faces 7 to 10 of the d10 are left: one slot twice, two slots twice.
        var roll = hero.Roll(Fusion("iron-short-sword+needle-bee", "card-horned-rabbit", kobold: true, hired: false), new ScriptedRandomSource(3));
        Assert.True(roll.Success);
        Assert.Equal("iron-short-sword+needle-bee+horned-rabbit!", hero.Sheet.Weapon?.Id);
        Assert.Equal(0, hero.Sheet.Count("card-kobold-digger"));
        Assert.Equal(magic - 6, hero.Stats.MagicPoints);
        // Handed over by its name, it stays the same item.
        var friend = As("warrior", 5);
        friend.Receive(hero.Release(hero.Sheet.Weapon!.Id, 1)[Language.French], 1);
        Assert.Equal(1, friend.Sheet.Count("iron-short-sword+needle-bee+horned-rabbit!"));
    }

    [Fact]
    public void Fusion_IsRefused_WithoutASmithOrACard()
    {
        var hero = As("warrior", 5, "copper-short-sword", "card-horned-rabbit");
        Assert.IsType<GmActionRejected>(hero.Apply(Fusion("copper-short-sword", "card-horned-rabbit", hired: false)));
        Assert.IsType<GmActionRejected>(hero.Apply(Fusion("copper-short-sword", "card-horned-rabbit", kobold: true)));
        Assert.IsType<GmActionRejected>(hero.Apply(Fusion("copper-short-sword", "card-cave-bat")));
        Assert.IsType<GmActionRejected>(hero.Apply(Fusion("copper-dagger", "card-horned-rabbit")));
        hero.Sheet = hero.Sheet with { Money = 100 };
        Assert.IsType<GmActionRejected>(hero.Apply(Fusion("copper-short-sword", "card-horned-rabbit")));
    }

    // ───── Forge ─────

    [Fact]
    public void ABlacksmith_ForgesUpToTheTierOfTheirRank()
    {
        var smith = As("blacksmith", 5);
        smith.Receive("iron", 4);
        smith.Receive("copper-ingot", 2);
        Assert.IsType<GmActionRejected>(smith.Apply(GmAction.Create("forge_item", new { item = "Chainmail" })));
        Assert.Contains(smith.View().Sections.SelectMany(s => s.Entries).SelectMany(e => e.Commands), c => c.Command == "forge copper-long-sword");
        int magic = smith.Stats.MagicPoints;
        smith.Command("forger copper-long-sword");
        Assert.Equal(1, smith.Sheet.Count("copper-long-sword"));
        Assert.Equal(0, smith.Sheet.Count("copper-ingot"));
        Assert.Equal(magic - 4, smith.Stats.MagicPoints);

        var veteran = As("blacksmith", 20);
        veteran.Receive("iron", 4);
        Assert.IsType<GmActionApplied>(veteran.Apply(GmAction.Create("forge_item", new { item = "Cotte de mailles" })));
        Assert.Throws<LocalizedException>(() => veteran.Command("forge chainmail"));
    }

    /// <summary>Bought materials never sell back, once forged, for less than they cost; nor does forging make anyone rich.</summary>
    [Fact]
    public void Forging_IsWorthALittleMoreThanItsMaterials()
    {
        foreach (var item in Content.Items.Where(i => i.Recipe is not null))
        {
            long cost = item.Recipe!.Sum(m => Content.Item(m.Key).Price * m.Value);
            Assert.True(item.Price / 2 >= cost, $"{item.Id}: {cost} of materials, sold {item.Price / 2}");
            Assert.True(item.Price / 2 <= cost * 3, $"{item.Id}: {cost} of materials, sold {item.Price / 2}");
        }
    }

    // ───── Powers ─────

    [Fact]
    public void Powers_ChangeTheFigures_WithoutAddingUp()
    {
        var bare = As("villager", 5).Stats;
        Assert.Equal(bare[Stat.Int] + 2, As("villager", 5, "thread-bracelet+runaway-goat").Stats[Stat.Int]);
        Assert.Equal(bare[Stat.Int] + 4, As("villager", 5, "thread-bracelet+runaway-goat!", "copper-dagger+runaway-goat").Stats[Stat.Int]);
        Assert.Equal(bare.Evasion + 1, As("villager", 5, "leather-cap+cave-bat", "leather-boots+cave-bat").Stats.Evasion);
        Assert.Equal(bare.Swiftness + 2, As("villager", 5, "leather-boots+shaggy-ox").Stats.Swiftness);
        Assert.Equal(2, As("villager", 5, "leather-gloves+tusked-boar").Stats.Shelter(Element.Earth));
        Assert.Equal(0, As("villager", 5, "leather-gloves+tusked-boar").Stats.Shelter(Element.Wind));
    }

    [Theory]
    [InlineData("copper-short-sword+venom-ant!", "is Poisoned")]
    [InlineData("copper-short-sword+cave-ram!", "is Asleep")]
    [InlineData("copper-short-sword+creeping-shrub!", "is Paralyzed")]
    [InlineData("copper-short-sword+hopping-coral!", "is Petrified")]
    public void AWeapon_GivesItsCondition(string weapon, string said)
    {
        var fight = Until(() => As("warrior", 5, weapon), "boss-shaggy-ox-10", "attack 1", f => LogOf(f).Contains(said, StringComparison.Ordinal));
        // The boss (caught unawares the first round) then does nothing, unless it was only poisoned.
        fight.Act("defend");
        if (!said.Contains("Poisoned", StringComparison.Ordinal))
            Assert.Matches("is stone|is asleep|cannot move", LogOf(fight));
        while (!fight.IsOver)
            fight.Act("auto");
    }

    [Fact]
    public void AnOrdinaryMonster_TurnedToStone_IsDefeated()
    {
        var fight = Until(() => As("warrior", 5, "copper-short-sword+hopping-coral!"), "shaggy-ox-10", "attack 1", f => LogOf(f).Contains("is Petrified", StringComparison.Ordinal));
        Assert.Equal(FightOutcome.Victory, fight.Outcome);
    }

    [Fact]
    public void AnElementalWeapon_CostsMagic_AndFindsTheWeakness()
    {
        Assert.Throws<LocalizedException>(() => Start(As("warrior", 5), "cave-bat-14", 1).Act("element 1"));
        var fight = Until(() => As("warrior", 20, "copper-short-sword+dusk-butterfly"), "cave-bat-25", "element 1", f => LogOf(f).Contains("weakness", StringComparison.Ordinal));
        Assert.Equal(Fight.ElementCost, fight.CharacterOf(fight.Hero).Sheet.MissingMagicPoints);
        Assert.Throws<LocalizedException>(() => { fight.CharacterOf(fight.Hero).Sheet = fight.CharacterOf(fight.Hero).Sheet with { MissingMagicPoints = 999 }; fight.Act("élément 1"); });
    }

    [Fact]
    public void ARabbitCard_PutsACircleOff_OrEndsIt()
    {
        foreach (var (weapon, said) in new[] { ("copper-short-sword+horned-rabbit", "circle is delayed"), ("copper-short-sword+horned-rabbit!", "circle is interrupted") })
        {
            bool seen = false;
            for (ulong seed = 1; seed <= 60 && !seen; seed++)
            {
                var fight = Start(As("warrior", 10, weapon), "boss-walking-bramble-11", seed, Surprised.Character);
                for (int i = 0; i < 12 && !fight.IsOver; i++)
                    fight.Act("attack 1");
                // Put off once at most: every circle ends up bursting.
                foreach (var chant in fight.State.Fighters.Select(f => f.Chant).OfType<Chant>())
                    Assert.InRange(chant.Delay, 0, 1);
                seen = LogOf(fight).Contains(said, StringComparison.Ordinal);
            }
            Assert.True(seen, said);
        }
    }

    [Fact]
    public void DrainingWeapons_GiveBack()
    {
        var fight = Until(() =>
        {
            var hero = As("warrior", 20, "iron-short-sword+pitcher-plant!+snaptrap!");
            hero.Sheet = hero.Sheet with { MissingHitPoints = 20, MissingMagicPoints = 5 };
            return hero;
        }, "boss-shaggy-ox-10", "attack 1", f => LogOf(f).Contains("absorbs", StringComparison.Ordinal));
        Assert.Contains("absorbs 6 HP, 3 MP", LogOf(fight));
        Assert.Equal(2, fight.CharacterOf(fight.Hero).Sheet.MissingMagicPoints);
    }

    // ───── Sacrifice charm and ruin orb ─────

    [Fact]
    public void ASacrificeCharm_BreaksInsteadOfItsWearer()
    {
        var hero = As("villager", 5, Charm);
        hero.Sheet = hero.Stats.WithHitPoints(1);
        var fight = Start(hero, "cave-ram-10", 3);
        for (int i = 0; i < 20 && !LogOf(fight).Contains("breaks in place", StringComparison.Ordinal); i++)
            fight.Act("defend");
        Assert.False(fight.Hero.Down);
        Assert.Equal(1, fight.Hero.HitPoints);
        Assert.Equal(0, hero.Sheet.Count(Charm));

        var fallen = As("villager", 5, Charm);
        fallen.Roll(GmAction.Create("hazard", new { damage = "10d12", resist = "none" }), new SeededRandomSource(1));
        Assert.False(fallen.IsDead);
        Assert.Equal(fallen.Stats.MaxHitPoints, fallen.Stats.HitPoints);
        Assert.Equal(0, fallen.Sheet.Count(Charm));
    }

    [Fact]
    public void ARuinOrb_KillsWhoeverBreaksIt_UnlessACharmDoes()
    {
        var doomed = As("villager", 5, "ruin-orb");
        var fight = Start(doomed, "shaggy-ox-1", 1);
        fight.Act("orb 1");
        Assert.True(fight.IsOver);
        Assert.True(doomed.IsDead);

        var mage = As("villager", 5, "ruin-orb", Charm);
        fight = Start(mage, "shaggy-ox-1", 1);
        fight.Act("orbe 1");
        Assert.Equal(FightOutcome.Victory, fight.Outcome);
        Assert.False(mage.IsDead);
        Assert.Equal(0, mage.Sheet.Count("ruin-orb"));
        Assert.Contains(Deeds.AttackMagic, mage.Sheet.Deeds);
        Assert.True(mage.Sheet.HasUnlocked(Content.Job("mage")));

        Assert.Throws<LocalizedException>(() => Start(As("villager", 5), "shaggy-ox-1", 1).Act("orb 1"));
    }

    /// <summary>The combat help and the buttons never tell what an orb and a charm do together.</summary>
    [Fact]
    public void Nobody_TellsHowToSurviveAnOrb()
    {
        var rules = HitloawGameRules.Instance;
        foreach (var language in new[] { Language.French, Language.English })
            Assert.DoesNotContain(rules.Actions(language), a => a.Description[language].Contains("orb", StringComparison.OrdinalIgnoreCase));
    }
}
