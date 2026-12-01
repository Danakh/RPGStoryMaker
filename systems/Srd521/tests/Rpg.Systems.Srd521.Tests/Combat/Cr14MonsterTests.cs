using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// The stat blocks of Challenge Rating 14 (milestone 2b): the adult black and copper dragons, and the ice devil.
/// </summary>
public class Cr14MonsterTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    private static Fight Start(string monster, CombatRange range, params int[] dice) =>
        Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup(monster, 1, range)], new ScriptedRandomSource(dice));

    /// <summary>A level 10 Fighter with two companions: sturdy enough to survive a few rounds against these monsters.</summary>
    private static Fight StartParty(string monster, CombatRange range, ulong seed) =>
        Fight.Start(Catalog, Builds.AtLevel(FightTests.Thorin(), 10, Catalog), [new EnemyGroup(monster, 1, range)], new SeededRandomSource(seed),
            companions: [new("mira", Game.SpellActionTests.Mira(), CompanionTactics.Parse("fighter")), new("pip", FightTests.Pip(), CompanionTactics.Parse("fighter"))]);

    [Fact]
    public void TheCatalog_HoldsTheThreeStatBlocksOfChallengeRating14()
    {
        var cr14 = Catalog.Monsters.Values.Where(m => m.ChallengeRating == "14").Select(m => m.Id).Order().ToList();
        Assert.Equal(["adult-black-dragon", "adult-copper-dragon", "ice-devil"], cr14);

        var m = Catalog.Monsters;
        // XP matches CR (11,500) and Hit Points are the average of the hit dice.
        Assert.All(cr14, id => Assert.Equal(11500, m[id].Experience));
        Assert.Equal(228, m["ice-devil"].HitPoints);

        // The lair variant (uses, Legendary Resistance uses a day, victory XP) only on the two dragons.
        Assert.Equal(13000, m["adult-black-dragon"].ExperienceInLair);
        Assert.Equal(13000, m["adult-copper-dragon"].ExperienceInLair);
        Assert.Null(m["ice-devil"].ExperienceInLair);
        Assert.Equal(4, m["adult-copper-dragon"].Traits.OfType<LegendaryResistanceTrait>().Single().PerDayInLair);

        // Legendary Actions: the two dragons have them; the ice devil does not.
        Assert.NotNull(m["adult-black-dragon"].LegendaryActions);
        Assert.NotNull(m["adult-copper-dragon"].LegendaryActions);
        Assert.Null(m["ice-devil"].LegendaryActions);

        // Multiattack: a mix of two distinct weapon attacks capped by Limits (the ice devil), and a replaced save action (the copper dragon).
        Assert.Equal(1, m["ice-devil"].Traits.OfType<MultiattackTrait>().Single().Limits["tail"]);
        Assert.Equal(["slowing-breath"], m["adult-copper-dragon"].Traits.OfType<MultiattackTrait>().Single().Replace);

        // Proficiency Bonus by Challenge Rating: +5 for CR 13–16.
        Assert.All(cr14, id => Assert.Equal(5, m[id].ProficiencyBonus));
    }

    [Fact]
    public void TraitTexts_PairTheFrenchAndEnglishOfTheSameTrait()
    {
        string Fr(string monster, string english) => Catalog.Monsters[monster].Traits.Single(t => t.Name.English == english).Name.French;
        Assert.Equal("Résistance légendaire (3/jour, ou 4/jour dans son antre)", Fr("adult-black-dragon", "Legendary Resistance (3/Day, or 4/Day in Lair)"));
        Assert.Equal("Amphibie", Fr("adult-black-dragon", "Amphibious"));
        Assert.Equal("Résistance à la magie", Fr("ice-devil", "Magic Resistance"));
        Assert.Equal("Restauration diabolique", Fr("ice-devil", "Diabolical Restoration"));
        Assert.Equal("Saignée", Catalog.Monsters["adult-copper-dragon"].Attacks.Single(a => a.Id == "rend").Name.French);
        Assert.Equal("Lance de glace", Catalog.Monsters["ice-devil"].Attacks.Single(a => a.Id == "ice-spear").Name.French);
        // Legendary options, paired by content (the EN and FR option lists are each alphabetical in their own language).
        string FrOption(string monster, string id) => Catalog.Monsters[monster].LegendaryActions!.Options.Single(o => o.Id == id).Name.French;
        Assert.Equal("Nuage d’insectes", FrOption("adult-black-dragon", "cloud-of-insects"));
        Assert.Equal("Gloussement magique", FrOption("adult-copper-dragon", "giggling-magic"));
    }

    // ───────────── Legendary Actions: each dragon's Pounce, and one save-based option each ─────────────

    [Fact]
    public void TheAdultBlackDragon_TakesALegendaryAction_EitherPounceOrCloudOfInsects()
    {
        // A level 10 Fighter: the dragon's opening Vitriolic Sphere does not end the fight.
        var fight = Fight.Start(Catalog, Builds.AtLevel(FightTests.Thorin(), 10, Catalog), [new EnemyGroup("adult-black-dragon", 1, CombatRange.Near)],
            new ScriptedRandomSource(Enumerable.Repeat(1, 200).ToArray()));
        var dragon = fight.Enemies[0];
        fight.TakeLegendaryAction(dragon);
        var log = Text(fight);
        Assert.True(log.Contains("Assaut incisif") || log.Contains("Nuage d’insectes"), log);
    }

    [Fact]
    public void TheAdultCopperDragon_TakesALegendaryAction_EitherPounceOrGigglingMagic()
    {
        var fight = Start("adult-copper-dragon", CombatRange.Near, Enumerable.Repeat(1, 200).ToArray());
        var dragon = fight.Enemies[0];
        fight.TakeLegendaryAction(dragon);
        var log = Text(fight);
        Assert.True(log.Contains("Assaut incisif") || log.Contains("Gloussement magique"), log);
    }

    [Fact]
    public void AnAdultCopperDragonsSlowingBreath_ReplacesOneRend_AndSlowsOnAFailedSave()
    {
        var dragon = Catalog.Monsters["adult-copper-dragon"];
        var slowing = dragon.SaveAttacks.Single(a => a.Id == "slowing-breath");
        Assert.Equal(MonsterHindrance.Slowed, slowing.Hindrance);
        Assert.Null(slowing.Recharge); // only limited by being a Multiattack substitute, never on its own.
    }

    [Theory]
    [InlineData("adult-black-dragon")]
    [InlineData("adult-copper-dragon")]
    [InlineData("ice-devil")]
    public void EveryMonsterOfCr14_FightsToTheEnd_WithoutErrors(string monster)
    {
        for (ulong seed = 1; seed <= 3; seed++)
        {
            var fight = StartParty(monster, CombatRange.Near, seed);
            CombatTactics.AutoResolve(fight);
            Assert.NotNull(fight.Outcome);
        }
    }
}
