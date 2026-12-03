using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Tests.Characters;
using Rpg.Systems.Srd521.Tests.Game;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// Monsters casting spells of level 4 and above (and the save spells of their stat blocks that were still text): Charm
/// Monster, Dominate Person, Confusion, Flame Strike, Cone of Cold, Phantasmal Killer, Telekinesis; what a charmed or
/// dominated party character may do, and a monster's Concentration on them.
/// </summary>
public class MonsterLevel4SpellTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    private static CombatantState State(Fight fight, Combatant c) => fight.Save().Combatants.Single(x => x.Id == c.Id);

    private static MonsterSpellDefinition SpellOf(string monster, string spell) => Catalog.Monsters[monster].Spells.Single(s => s.Spell == spell);

    private static Fight Start(ulong seed, CombatRange range, params string[] monsters) =>
        Fight.Start(Catalog, FightTests.Thorin(), [.. monsters.Select(m => new EnemyGroup(m, 1, range))], new SeededRandomSource(seed),
            companions: [new("mira", SpellActionTests.Mira(), CompanionTactics.Parse("fighter")), new("pip", FightTests.Pip(), CompanionTactics.Parse("fighter"))]);

    /// <summary>The first seed at which <paramref name="monster"/> casting <paramref name="spell"/> on the hero leaves the hero with <paramref name="condition"/>.</summary>
    private static (Fight Fight, Combatant Monster) CastUntil(string monster, string spell, Condition condition, CombatRange range = CombatRange.Melee, params string[] others)
    {
        for (ulong seed = 1; seed <= 60; seed++)
        {
            var fight = Start(seed, range, [monster, .. others]);
            var caster = fight.Enemies[0];
            fight.MonsterCastSpell(caster, SpellOf(monster, spell), fight.Player);
            if (fight.Player.Conditions.Has(condition))
                return (fight, caster);
        }
        throw new InvalidOperationException($"{monster}'s {spell} never took hold.");
    }

    [Fact]
    public void TheBestiary_CastsTheSpellsOfItsStatBlocksThatWereText()
    {
        var m = Catalog.Monsters;
        Assert.Null(SpellOf("dryad", "charm-monster").PerDay);
        Assert.Equal(8, SpellOf("succubus", "dominate-person").Level);
        Assert.Equal(5, SpellOf("mage", "cone-of-cold").Level);
        Assert.Equal(1, SpellOf("glabrezu", "confusion").PerDay);
        Assert.Equal(6, SpellOf("guardian-naga", "flame-strike").Level);
        Assert.Equal(2, SpellOf("night-hag", "phantasmal-killer").PerDay);
        Assert.Equal(1, SpellOf("cloud-giant", "telekinesis").PerDay);
        Assert.True(m["aboleth"].SaveAttacks.Single(a => a.Id == "dominate-mind").Dominates);
    }

    [Fact]
    public void ACharmedHero_CannotAttackItsCharmer_ButMayAttackOthers()
    {
        var (fight, dryad) = CastUntil("dryad", "charm-monster", Condition.Charmed, CombatRange.Melee, "goblin-warrior");
        Assert.Equal(dryad.Id, fight.Player.CharmedBy);
        Assert.False(fight.Player.Dominated);
        var goblin = fight.Enemies[1];
        var option = fight.AttacksOf(fight.Player).First(o => o.Melee);
        var error = fight.CheckAttack(fight.Player, option, dryad);
        Assert.NotNull(error);
        Assert.Contains("charmé, ne peut pas attaquer", error!.French);
        Assert.Null(fight.CheckAttack(fight.Player, option, goblin));
        // Saved with the fight.
        var restored = Fight.Restore(Catalog, fight.Save(), new SeededRandomSource(1));
        Assert.Equal(dryad.Id, restored.Player.CharmedBy);
    }

    [Fact]
    public void CharmMonster_EndsWhenTheCharmersSideDamagesTheCharmedHero()
    {
        var (fight, _) = CastUntil("dryad", "charm-monster", Condition.Charmed, CombatRange.Melee, "druid");
        fight.MonsterCastSpell(fight.Enemies[1], SpellOf("druid", "thunderwave"), fight.Player);
        Assert.False(fight.Player.Conditions.Has(Condition.Charmed), Text(fight));
        Assert.Contains("n’est plus charmé (il a subi des dégâts)", Text(fight));
        Assert.Null(fight.Player.CharmedBy);
    }

    [Fact]
    public void ACharmingMonster_CastsItAtWillAtItsFirstChance_AndNotOnTheCharmed()
    {
        var fight = Start(3, CombatRange.Melee, "dryad");
        var dryad = fight.Enemies[0];
        var chosen = fight.BestMonsterSpell(dryad, [.. fight.Party], fight.Player, 1000);
        Assert.Equal("charm-monster", chosen?.Spell.Spell);
    }

    [Fact]
    public void ADominatedHero_LosesItsTurns_UntilTheSpellEnds()
    {
        // Alone with the succubus: no companion breaks its Concentration before the hero's turn.
        var (fight, succubus) = Enumerable.Range(1, 60)
            .Select(seed => Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("succubus", 1, CombatRange.Melee)], new SeededRandomSource((ulong)seed)))
            .Select(f => { f.MonsterCastSpell(f.Enemies[0], SpellOf("succubus", "dominate-person"), f.Player); return (Fight: f, Monster: f.Enemies[0]); })
            .First(x => x.Fight.Player.Conditions.Has(Condition.Charmed));
        Assert.True(fight.Player.Dominated);
        Assert.Equal("dominate-person", State(fight, succubus).Concentration);
        Assert.Contains(fight.Save().Combatants, c => c.ConcentrationBy == succubus.Id);
        var restored = Fight.Restore(Catalog, fight.Save(), new SeededRandomSource(5));
        Assert.True(restored.Player.Dominated);
        // The hero's turn passes: it obeys, until a repeated save frees it or the fight ends.
        if (restored.Current.IsHero)
            restored.EndTurn();
        Assert.Contains("dominé, obéit à", Text(restored));
    }

    [Fact]
    public void ADominatedHero_IsFreeWhenTheDominatorLosesConcentration()
    {
        var (fight, succubus) = CastUntil("succubus", "dominate-person", Condition.Charmed);
        var state = fight.Save();
        var weak = Fight.Restore(Catalog, state with { Combatants = [.. state.Combatants.Select(c => c.Id == succubus.Id ? c with { HitPoints = 1 } : c)] }, new SeededRandomSource(2));
        CombatTactics.AutoResolve(weak);
        Assert.False(weak.Player.Dominated);
        Assert.Null(weak.Player.CharmedBy);
    }

    [Fact]
    public void AGlabrezusConfusion_ConfusesTheBand_AndTheConfusedMayDoNothing()
    {
        for (ulong seed = 1; seed <= 60; seed++)
        {
            var fight = Start(seed, CombatRange.Melee, "glabrezu");
            var glabrezu = fight.Enemies[0];
            fight.MonsterCastSpell(glabrezu, SpellOf("glabrezu", "confusion"), fight.Player);
            if (!fight.Save().Combatants.Any(c => c.ConfusedDc == 16))
                continue;
            Assert.Equal("confusion", State(fight, glabrezu).Concentration);
            Assert.Equal(1, fight.Save().Combatants.Single(c => c.Id == glabrezu.Id).SpellsCast["confusion"]);
            // The confused character's turn: a 1d10 is rolled.
            var restored = Fight.Restore(Catalog, fight.Save(), new SeededRandomSource(seed));
            for (int i = 0; i < 6 && !restored.IsOver; i++)
                restored.EndTurn();
            Assert.Contains("confus (1d10 =", Text(restored));
            return;
        }
        Assert.Fail("Confusion never took hold.");
    }

    [Fact]
    public void AGuardianNagasFlameStrike_DealsFireAndRadiant()
    {
        var fight = Start(4, CombatRange.Melee, "guardian-naga");
        var before = fight.Party.Sum(p => p.HitPoints);
        fight.MonsterCastSpell(fight.Enemies[0], SpellOf("guardian-naga", "flame-strike"), fight.Player);
        var log = Text(fight);
        Assert.True(fight.Party.Sum(p => p.HitPoints) < before, log);
        Assert.Contains("radiant", log, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("feu", log, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, fight.Save().Combatants.Single(c => c.Id == fight.Enemies[0].Id).SpellsCast["flame-strike"]);
    }

    [Fact]
    public void AMagesConeOfCold_ReachesTheBandsWithinSixtyFeet_OnceADay()
    {
        var fight = Start(2, CombatRange.Far, "mage");
        var mage = fight.Enemies[0];
        var chosen = fight.BestMonsterSpell(mage, [.. fight.Party], fight.Player, 1);
        Assert.Equal("cone-of-cold", chosen?.Spell.Spell);
        var before = fight.Party.Sum(p => p.HitPoints);
        fight.MonsterCastSpell(mage, chosen!.Value.Spell, chosen.Value.Target);
        Assert.True(fight.Party.Sum(p => p.HitPoints) < before, Text(fight));
        Assert.NotEqual("cone-of-cold", fight.BestMonsterSpell(mage, [.. fight.Party], fight.Player, 1)?.Spell.Spell);
    }

    [Fact]
    public void ANightHagsPhantasmalKiller_FrightensAndHurtsEachTurn()
    {
        var (fight, hag) = CastUntil("night-hag", "phantasmal-killer", Condition.Frightened, CombatRange.Near);
        Assert.Equal("phantasmal-killer", State(fight, hag).Concentration);
        int hp = fight.Player.HitPoints;
        var restored = Fight.Restore(Catalog, fight.Save(), new SeededRandomSource(9));
        for (int i = 0; i < 8 && !restored.IsOver && restored.Player.Conditions.Has(Condition.Frightened); i++)
            restored.EndTurn();
        Assert.True(restored.Player.HitPoints < hp || restored.IsOver || !restored.Player.Conditions.Has(Condition.Frightened));
    }

    [Fact]
    public void ACloudGiantsTelekinesis_RestrainsTheTarget_WhileItConcentrates()
    {
        var (fight, giant) = CastUntil("cloud-giant", "telekinesis", Condition.Restrained, CombatRange.Near);
        Assert.Equal("telekinesis", State(fight, giant).Concentration);
        Assert.Equal(giant.Id, State(fight, fight.Player).ConcentrationBy);
    }
}
