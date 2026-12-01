using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// The stat blocks of Challenge Rating 11 and 12 (milestone 2b): data-driven Legendary Actions (the sphinx of lore), the
/// first monster experience table entries past CR 10, and the mechanisms these seven CR 11 and two CR 12 monsters brought
/// (a save-forced grapple without an attack roll, a damage aura, a repeated-save Restrained).
/// </summary>
public class Cr11And12MonsterTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    /// <summary>Every roll a 1 (always misses, always fails): deterministic, side-effect-free rounds.</summary>
    private static ScriptedRandomSource Misses() => new(Enumerable.Repeat(1, 2000).ToArray());

    private static CharacterSheet Thorin8() => FightTests.Thorin() with { Level = 8, Experience = 34000 };

    /// <summary>A level 8 Fighter with two companions: sturdy enough to live through a few rounds against a CR 11 monster.</summary>
    private static Fight StartParty(string monster, CombatRange range, ulong seed) =>
        Fight.Start(Catalog, Builds.AtLevel(FightTests.Thorin(), 8, Catalog), [new EnemyGroup(monster, 1, range)], new SeededRandomSource(seed),
            companions: [new("mira", Game.SpellActionTests.Mira(), CompanionTactics.Parse("fighter")), new("pip", FightTests.Pip(), CompanionTactics.Parse("fighter"))]);

    [Fact]
    public void TheCatalog_HoldsTheSevenStatBlocksOfChallengeRating11AndTheTwoOfChallengeRating12()
    {
        var cr11 = Catalog.Monsters.Values.Where(m => m.ChallengeRating == "11").Select(m => m.Id).Order().ToList();
        var cr12 = Catalog.Monsters.Values.Where(m => m.ChallengeRating == "12").Select(m => m.Id).Order().ToList();
        Assert.Equal(["behir", "djinni", "efreeti", "horned-devil", "remorhaz", "roc", "sphinx-of-lore"], cr11);
        Assert.Equal(["archmage", "erinyes"], cr12);
        Assert.All(cr11, id => Assert.Equal(7200, Catalog.Monsters[id].Experience));
        // The erinyes matches the CR 12 table (8,400 XP); the archmage is the SRD's own named exception (8,000 XP), in both documents.
        Assert.Equal(8400, Catalog.Monsters["erinyes"].Experience);
        Assert.Equal(8000, Catalog.Monsters["archmage"].Experience);
        Assert.Equal(168, Catalog.Monsters["behir"].HitPoints);
        Assert.Equal(218, Catalog.Monsters["djinni"].HitPoints);
        Assert.Equal(212, Catalog.Monsters["efreeti"].HitPoints);
        Assert.Equal(199, Catalog.Monsters["horned-devil"].HitPoints);
        Assert.Equal(195, Catalog.Monsters["remorhaz"].HitPoints);
        Assert.Equal(248, Catalog.Monsters["roc"].HitPoints);
        Assert.Equal(170, Catalog.Monsters["sphinx-of-lore"].HitPoints);
        Assert.Equal(178, Catalog.Monsters["erinyes"].HitPoints);
        Assert.Equal(170, Catalog.Monsters["archmage"].HitPoints);
    }

    [Fact]
    public void ABehirsConstrict_GrapplesAndRestrains_WithoutAnAttackRoll()
    {
        var constrict = Catalog.Monsters["behir"].SaveAttacks.Single(a => a.Id == "constrict");
        Assert.Equal([Condition.Restrained], constrict.Grapple!.While);
        Assert.Equal(["constrict"], Catalog.Monsters["behir"].Traits.OfType<MultiattackTrait>().Single().With);

        // A party (Lightning Breath would otherwise one-shot a lone Thorin): several rounds let its recharge force the
        // behir back to Multiattack + Constrict between breaths.
        int grappled = 0;
        for (ulong seed = 1; seed <= 40 && grappled < 2; seed++)
        {
            var fight = StartParty("behir", CombatRange.Melee, seed);
            for (int i = 0; i < 8 && !fight.IsOver && grappled < 2; i++)
            {
                fight.EndTurn();
                var held = fight.Party.FirstOrDefault(p => p.Conditions.Has(Condition.Grappled));
                if (held is null)
                    continue;
                grappled++;
                Assert.True(held.Conditions.Has(Condition.Restrained), Text(fight));
                Assert.Contains("Constriction", Text(fight));
            }
        }
        Assert.True(grappled > 0);
    }

    [Fact]
    public void ARemorhazsHeatAura_BurnsThePartyInMelee_AtTheEndOfItsTurn()
    {
        var fight = Fight.Start(Catalog, Thorin8(), [new EnemyGroup("remorhaz", 1, CombatRange.Melee)], Misses());
        int hp = fight.Player.HitPoints;
        fight.EndTurn();
        // Bite always misses [1]; the Heat Aura still burns for 3d10 [1, 1, 1] = 3 Fire damage regardless of any attack roll.
        Assert.Equal(hp - 3, fight.Player.HitPoints);
        Assert.Contains("Aura de chaleur", Text(fight));
    }

    [Fact]
    public void ARocsTalons_CanGrappleTwoCreaturesAtOnce_AndItsBeakNeedsNoGrapple()
    {
        var talons = Catalog.Monsters["roc"].Attacks.Single(a => a.Id == "talons");
        Assert.Equal((19, Size.Huge), (talons.Grapple!.EscapeDc, talons.Grapple.MaxSize));
        Assert.Null(Catalog.Monsters["roc"].Attacks.Single(a => a.Id == "beak").Grapple);
        Assert.Equal(2, Catalog.Monsters["roc"].Traits.OfType<MultiattackTrait>().Single().Count);
    }

    [Fact]
    public void AnErinyesEntanglingRope_RestrainsUntilARepeatedSaveSucceeds()
    {
        var rope = Catalog.Monsters["erinyes"].SaveAttacks.Single(a => a.Id == "entangling-rope");
        Assert.Equal((Condition.Restrained, true), (rope.Condition!.Value, rope.RepeatSave));
        Assert.Equal(["entangling-rope"], Catalog.Monsters["erinyes"].Traits.OfType<MultiattackTrait>().Single().With);

        bool restrained = false, freed = false;
        for (ulong seed = 1; seed <= 40 && !(restrained && freed); seed++)
        {
            var fight = StartParty("erinyes", CombatRange.Melee, seed);
            for (int i = 0; i < 8 && !fight.IsOver; i++)
            {
                fight.EndTurn();
                bool anyRestrained = fight.Party.Any(p => !p.IsDown && p.Conditions.Has(Condition.Restrained));
                if (anyRestrained)
                    restrained = true;
                else if (restrained)
                    freed = true;
            }
        }
        Assert.True(restrained, "Restrained was never observed.");
        Assert.True(freed, "Restrained never ended with a repeated save.");
    }

    [Fact]
    public void AnErinyesParry_AddsFourArmorClass_AgainstAMeleeHit()
    {
        Assert.Equal(4, Catalog.Monsters["erinyes"].Traits.OfType<ParryTrait>().Single().Bonus);
    }

    [Fact]
    public void TheSphinxOfLore_HasArcaneProwlAsADataDrivenLegendaryOption_AndWeightOfYearsAsUnmodeledText()
    {
        var sphinx = Catalog.Monsters["sphinx-of-lore"];
        Assert.Equal(8400, sphinx.ExperienceInLair);
        Assert.Equal(4, sphinx.Traits.OfType<LegendaryResistanceTrait>().Single().PerDayInLair);
        var legendary = sphinx.LegendaryActions!;
        Assert.Equal((3, 4), (legendary.Uses, legendary.UsesInLair));
        var prowl = Assert.IsType<MoveLegendaryAction>(legendary.Options.Single(o => o.Id == "arcane-prowl"));
        Assert.Equal(("claw", 30), (prowl.AttackId, prowl.Feet));
        // Weight of Years inflicts Exhaustion, which no monster save action can play yet: kept as a plain, unmodeled text trait.
        Assert.Contains(sphinx.Traits, t => t.Name.English == "Weight of Years");

        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("sphinx-of-lore", 1, CombatRange.Melee)], new SeededRandomSource(2));
        fight.TakeLegendaryAction(fight.Enemies[0]);
        Assert.Contains("Traque arcanique", Text(fight));
    }

    [Fact]
    public void AnArchmagesSpells_IncludeLightningBoltAndConeOfCold_CastAboveTheirBaseLevel()
    {
        var archmage = Catalog.Monsters["archmage"];
        Assert.Equal(["lightning-bolt", "cone-of-cold", "invisibility", "misty-step"], archmage.Spells.Select(s => s.Spell));
        Assert.Equal((7, 17, 9, 2), (archmage.Spells[0].Level, archmage.Spells[0].Dc, archmage.Spells[0].AttackBonus, archmage.Spells[0].PerDay));
        Assert.Equal((9, 17, 9, 1), (archmage.Spells[1].Level, archmage.Spells[1].Dc, archmage.Spells[1].AttackBonus, archmage.Spells[1].PerDay));
        Assert.Equal(4, archmage.Traits.OfType<MultiattackTrait>().Single().Count);
    }

    [Fact]
    public void TraitTexts_PairTheFrenchAndEnglishOfTheSameTrait()
    {
        string Fr(string monster, string english) => Catalog.Monsters[monster].Traits.Single(t => t.Name.English == english).Name.French;
        Assert.Equal("Restauration élémentaire", Fr("djinni", "Elemental Restoration"));
        Assert.Equal("Souhaits", Fr("efreeti", "Wishes"));
        Assert.Equal("Aura de chaleur", Fr("remorhaz", "Heat Aura"));
        Assert.Equal("Parade", Fr("erinyes", "Parry"));
        Assert.Equal("Insondable", Fr("sphinx-of-lore", "Inscrutable"));
        Assert.Equal("Résistance légendaire (3/jour, ou 4/jour dans son antre)", Fr("sphinx-of-lore", "Legendary Resistance (3/Day, or 4/Day in Lair)"));
        Assert.Equal("Queue infernale", Catalog.Monsters["horned-devil"].SaveAttacks.Single().Name.French);
        Assert.Equal("Rets implacables", Catalog.Monsters["erinyes"].SaveAttacks.Single().Name.French);
        Assert.Equal("Traque arcanique", Catalog.Monsters["sphinx-of-lore"].LegendaryActions!.Options.Single(o => o.Id == "arcane-prowl").Name.French);
    }

    [Fact]
    public void EveryMonsterOfCr11And12_FightsToTheEnd_WithoutErrors()
    {
        foreach (var monster in Catalog.Monsters.Values.Where(m => m.ChallengeRating is "11" or "12"))
            foreach (ulong seed in new[] { 1UL, 2UL, 3UL })
            {
                var fight = Fight.Start(Catalog, Thorin8(), [new EnemyGroup(monster.Id, 1, CombatRange.Melee)], new SeededRandomSource(seed));
                CombatTactics.AutoResolve(fight);
                Assert.NotNull(fight.Outcome);
            }
    }
}
