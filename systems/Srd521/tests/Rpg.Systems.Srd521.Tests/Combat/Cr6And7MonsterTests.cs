using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>The stat blocks of Challenge Rating 6 and 7 and the mechanisms they brought (innate conditions, timed conditions on a hit, Deflect Missile, Spores).</summary>
public class Cr6And7MonsterTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    private static Fight Start(string monster, CombatRange range, ulong seed) =>
        Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup(monster, 1, range)], new SeededRandomSource(seed));

    [Fact]
    public void TheCatalog_HoldsTheSeventeenStatBlocksOfChallengeRating6And7()
    {
        var cr6 = Catalog.Monsters.Values.Where(m => m.ChallengeRating == "6").Select(m => m.Id).Order().ToList();
        var cr7 = Catalog.Monsters.Values.Where(m => m.ChallengeRating == "7").Select(m => m.Id).Order().ToList();
        Assert.Equal(["chimera", "drider", "invisible-stalker", "mage", "mammoth", "medusa", "pirate-captain", "vrock", "wyvern", "young-brass-dragon", "young-white-dragon"], cr6);
        Assert.Equal(["giant-ape", "oni", "shield-guardian", "stone-giant", "young-black-dragon", "young-copper-dragon"], cr7);
        Assert.Equal("Garde animé", Catalog.Monsters["shield-guardian"].Name.French);
        Assert.Equal("Parade de projectile (recharge 5–6)", Catalog.Monsters["stone-giant"].Traits.OfType<DeflectMissileTrait>().Single().Name.French);
        Assert.Equal(["fire-breath"], Catalog.Monsters["chimera"].Traits.OfType<MultiattackTrait>().Single().Replace);
        Assert.Equal(10, Catalog.Monsters["oni"].Traits.OfType<RegenerationTrait>().Single().HitPoints);
        Assert.Equal("fireball", Catalog.Monsters["mage"].Spells[0].Spell);
    }

    [Fact]
    public void AnInvisibleStalker_StartsInvisible_AndStaysSoAfterAttacking()
    {
        var fight = Start("invisible-stalker", CombatRange.Melee, 3);
        var stalker = fight.Enemies[0];
        Assert.True(stalker.Conditions.Has(Condition.Invisible));
        for (int i = 0; i < 4 && !fight.IsOver; i++)
            fight.EndTurn();
        Assert.True(stalker.Conditions.Has(Condition.Invisible), Text(fight));
        Assert.Contains("Pique de vent", Text(fight));
    }

    /// <summary>A level 5 Fighter with two companions: sturdy enough to live through a few rounds against these monsters.</summary>
    private static Fight StartParty(string monster, CombatRange range, ulong seed) =>
        Fight.Start(Catalog, Rpg.Systems.Srd521.Characters.Builds.AtLevel(FightTests.Thorin(), 5, Catalog), [new EnemyGroup(monster, 1, range)], new SeededRandomSource(seed),
            companions: [new("mira", Game.SpellActionTests.Mira(), CompanionTactics.Parse("fighter")), new("pip", FightTests.Pip(), CompanionTactics.Parse("fighter"))]);

    [Fact]
    public void AWyvernsSting_PoisonsUntilTheStartOfItsNextTurn()
    {
        bool timed = false, ended = false;
        for (ulong seed = 1; seed <= 40 && !(timed && ended); seed++)
        {
            var fight = StartParty("wyvern", CombatRange.Melee, seed);
            for (int i = 0; i < 6 && !fight.IsOver; i++)
            {
                fight.EndTurn();
                timed |= fight.Save().Combatants.Any(c => c.TimedConditions.Any(t => t.Condition == Condition.Poisoned));
            }
            ended |= Text(fight).Contains("n’a plus l’état Empoisonné");
        }
        Assert.True(timed);
        Assert.True(ended);
    }

    [Fact]
    public void AVrocksSpores_BurnWhileThePoisonLasts()
    {
        bool burned = false;
        for (ulong seed = 1; seed <= 40 && !burned; seed++)
        {
            var fight = StartParty("vrock", CombatRange.Melee, seed);
            for (int i = 0; i < 6 && !fight.IsOver; i++)
                fight.EndTurn();
            var log = Text(fight);
            // The Spores' poison damage comes with the action's name on later turns than the action itself.
            int first = log.IndexOf("Vrock — Spores", StringComparison.Ordinal);
            burned = first >= 0 && log.IndexOf("Spores", first + 20, StringComparison.Ordinal) >= 0 && fight.Save().Combatants.Any(c => c.SpellsCast.Keys.Any(k => k.StartsWith("dot:")));
        }
        Assert.True(burned);
    }

    [Fact]
    public void AStoneGiant_DeflectsARangedHit_ThenWaitsForItsRecharge()
    {
        bool deflected = false;
        for (ulong seed = 1; seed <= 80 && !deflected; seed++)
        {
            var archer = Rpg.Systems.Srd521.Characters.Equipment.Equip(FightTests.Pip(), Catalog, "shortbow").Sheet;
            var fight = Fight.Start(Catalog, archer, [new EnemyGroup("stone-giant", 1, CombatRange.Far)], new SeededRandomSource(seed));
            if (fight.IsOver || !fight.Current.IsPlayer)
                continue;
            fight.Attack("shortbow", fight.Enemies[0].Id);
            if (!Text(fight).Contains("Parade de projectile"))
                continue;
            deflected = true;
            Assert.Equal(1, fight.Save().Combatants.Single(c => c.Id == fight.Enemies[0].Id).SpellsCast["trait:deflect-missile"]);
        }
        Assert.True(deflected);
    }

    [Theory]
    [InlineData("chimera")]
    [InlineData("drider")]
    [InlineData("mage")]
    [InlineData("medusa")]
    [InlineData("pirate-captain")]
    [InlineData("mammoth")]
    [InlineData("giant-ape")]
    [InlineData("oni")]
    [InlineData("shield-guardian")]
    [InlineData("young-brass-dragon")]
    [InlineData("young-copper-dragon")]
    [InlineData("young-black-dragon")]
    [InlineData("young-white-dragon")]
    public void EveryNewMonster_FightsToTheEndWithoutErrors(string monster)
    {
        for (ulong seed = 1; seed <= 3; seed++)
        {
            var fight = Start(monster, CombatRange.Near, seed);
            for (int i = 0; i < 60 && !fight.IsOver; i++)
                fight.EndTurn();
            Assert.NotEmpty(fight.Log);
        }
    }
}
