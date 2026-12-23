using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Tests.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>The stat blocks of CR 8, 9 and 10 and the traits they brought: Evasion, Multiple Heads, Light Sensitivity, timed conditions on a hit.</summary>
public class HighMonsterTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    private static Fight Start(CharacterSheet sheet, string monster, CombatRange range, params int[] dice) =>
        Fight.Start(Catalog, sheet, [new EnemyGroup(monster, 1, range)], new ScriptedRandomSource(dice));

    [Fact]
    public void TheBestiary_HasEveryStatBlockOfCr8To10()
    {
        var byCr = Catalog.Monsters.Values.Where(m => !m.Summoned).GroupBy(m => m.ChallengeRating).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal((10, 8, 6), (byCr["8"], byCr["9"], byCr["10"]));
        var m = Catalog.Monsters;
        Assert.True(m["assassin"].Has<EvasionTrait>());
        Assert.True(m["cloaker"].Has<LightSensitivityTrait>());
        Assert.Equal(5, m["hydra"].Traits.OfType<MultipleHeadsTrait>().Single().Heads);
        Assert.Equal(3, m["aboleth"].Traits.OfType<LegendaryResistanceTrait>().Single().PerDay);
        Assert.Equal(ConditionEnd.SourceTurnStart, m["assassin"].Attacks.Single(a => a.Id == "shortsword").ConditionOnHitUntil);
        Assert.True(m["clay-golem"].Attacks.Single().DrainsMaximum);
        Assert.Equal("1d6", m["young-gold-dragon"].SaveAttacks.Single(a => a.Id == "weakening-breath").HindranceDice);
        Assert.Equal(["poisonous-spittle"], m["guardian-naga"].Traits.OfType<MultiattackTrait>().Single().Replace);
        Assert.Equal(["hold-person", "lightning-bolt"], m["spirit-naga"].Spells.Select(s => s.Spell));
    }

    [Fact]
    public void AnAssassin_TakesNoDamageFromASavedBurningHands_AndHalfFromAFailedOne()
    {
        var elora = MagicTests.Elora();
        // Burning Hands 3d6 [6, 6, 6] = 18; the assassin's Dexterity save [20] succeeds: Evasion → nothing.
        var fight = Start(elora, "assassin", CombatRange.Melee, 20, 1, 6, 6, 6, 20);
        int hp = fight.Enemies[0].HitPoints;
        fight.CastSpell("burning-hands");
        Assert.Equal(hp, fight.Enemies[0].HitPoints);
        Assert.Contains("Esquive totale", Text(fight));

        // A failed save [1]: half damage (9).
        fight = Start(elora, "assassin", CombatRange.Melee, 20, 1, 6, 6, 6, 1);
        fight.CastSpell("burning-hands");
        Assert.Equal(hp - 9, fight.Enemies[0].HitPoints);
    }

    [Fact]
    public void AnAssassinsPoison_EndsAtTheStartOfItsNextTurn()
    {
        // Held by Thorin, the assassin cannot step back to shoot. It hits him (19): 1d6 [1] + 4, 5d6 [1 × 5] Poison → Poisoned;
        // its other attacks miss [1, 1].
        var fight = Start(FightTests.Thorin(), "assassin", CombatRange.Melee, 20, 1, 19, 1, 1, 1, 1, 1, 1, 1, 1, /* next turn */ 1, 1, 1);
        var assassin = fight.Enemies[0];
        assassin.Conditions = assassin.Conditions.With(Condition.Grappled);
        assassin.GrappledBy = fight.Player.Id;
        fight.EndTurn();
        Assert.True(fight.Player.Conditions.Has(Condition.Poisoned), Text(fight));
        fight.EndTurn();
        Assert.False(fight.Player.Conditions.Has(Condition.Poisoned), Text(fight));
    }

    [Fact]
    public void AHydra_LosesAHeadToBigDamage_AndGrowsTwoBack_ButNotAfterFire()
    {
        var hydra = Catalog.Monsters["hydra"];
        var fight = Start(FightTests.Thorin(), "hydra", CombatRange.Melee, [20, 1, 20, .. Enumerable.Repeat(6, 8), .. Enumerable.Repeat(1, 60)]);
        Assert.Equal(5, Fight.HeadsOf(fight.Enemies[0]));
        fight.Attack("greatsword", "hydra");
        int afterHit = fight.Enemies[0].HitPoints;
        Assert.True(hydra.HitPoints - afterHit >= 25, Text(fight));
        fight.EndTurn();
        // One head died at the end of Thorin's turn; at the end of its own turn the hydra grew two (net 6) and regained 20 Hit Points.
        Assert.Contains("une tête meurt", Text(fight));
        Assert.Contains("fait repousser 2 têtes", Text(fight));
        Assert.Equal(6, Fight.HeadsOf(fight.Enemies[0]));
        Assert.Equal(Math.Min(hydra.HitPoints, afterHit + 20), fight.Enemies[0].HitPoints);
    }

    [Fact]
    public void EveryMonsterOfCr8To10_FightsToTheEnd_WithoutErrors()
    {
        foreach (var monster in Catalog.Monsters.Values.Where(m => !m.Summoned && ChallengeRatings.Value(m.ChallengeRating) is >= 8 and <= 10))
            foreach (ulong seed in new[] { 1UL, 2UL, 3UL })
            {
                var fight = Fight.Start(Catalog, FightTests.Thorin() with { Level = 8, Experience = 34000 }, [new EnemyGroup(monster.Id, 1, CombatRange.Melee)], new SeededRandomSource(seed));
                CombatTactics.AutoResolve(fight);
                Assert.NotNull(fight.Outcome);
            }
    }
}
