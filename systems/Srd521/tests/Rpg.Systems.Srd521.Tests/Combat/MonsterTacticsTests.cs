using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Tests.Game;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// Monster traits that change how a fight unfolds (milestone 4): metallic dragons' hindering breaths, Rampage, Redirect
/// Attack, Charge and Leap, Split.
/// </summary>
public class MonsterTacticsTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    private static IReadOnlyList<FightCompanion> Companions() =>
        [new("mira", SpellActionTests.Mira(), CompanionTactics.Parse("fighter")), new("pip", FightTests.Pip(), CompanionTactics.Parse("fighter"))];

    [Fact]
    public void TheBestiary_ModelsTheseTraits()
    {
        var m = Catalog.Monsters;
        Assert.Equal("rend", m["gnoll-warrior"].Traits.OfType<RampageTrait>().Single().Attack);
        Assert.Equal("bite", m["giant-hyena"].Traits.OfType<RampageTrait>().Single().Attack);
        Assert.True(m["goblin-boss"].Has<RedirectAttackTrait>());
        Assert.Equal(15, m["troll"].Traits.OfType<BonusMoveTrait>().Single().Feet);
        Assert.Equal(20, m["bulette"].Traits.OfType<BonusMoveTrait>().Single().Feet);
        Assert.True(m["ochre-jelly"].Has<SplitTrait>() && m["black-pudding"].Has<SplitTrait>());
        Assert.Equal(MonsterHindrance.Slowed, m["copper-dragon-wyrmling"].SaveAttacks.Single(a => a.Id == "slowing-breath").Hindrance);
        var gold = m["gold-dragon-wyrmling"].SaveAttacks;
        Assert.Equal(MonsterHindrance.Weakened, gold.Single(a => a.Id == "weakening-breath").Hindrance);
        Assert.Equal("Souffle de feu", gold.Single(a => a.Id == "fire-breath").Name.French);
        Assert.Equal(Rpg.Systems.Srd521.Conditions.Condition.Prone, m["bulette"].SaveAttacks.Single(a => a.Id == "deadly-leap").Condition);
        // Leftovers of the PDF extraction are gone.
        Assert.DoesNotContain("Centaur", m["bulette"].Traits.OfType<BonusMoveTrait>().Single().Description.English);
        Assert.DoesNotContain("Zombi", m["xorn"].Traits.OfType<BonusMoveTrait>().Single().Description.French);
        Assert.DoesNotContain("Prêtres", m["black-pudding"].Traits.OfType<SplitTrait>().Single().Description.French);
    }

    [Fact]
    public void AnOchreJelly_StruckBySlashingDamage_SplitsInTwo()
    {
        // Thorin (20) hits the jelly (1): 19 vs AC 8, 2d6 [3, 3] (Savage Attacker [3, 3]) + 3 Slashing, to which it is immune;
        // it splits: two Medium jellies of 26 HP, the new one worth no XP.
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("ochre-jelly", 1, CombatRange.Melee)], new ScriptedRandomSource(20, 1, 19, 3, 3, 3, 3));
        fight.Attack("greatsword", "ochre-jelly");
        Assert.Equal(2, fight.Enemies.Count);
        Assert.All(fight.Enemies, e => Assert.Equal((26, 26), (e.HitPoints, e.MaxHitPoints)));
        Assert.True(Text(fight).Contains("Gelée ocre se divise (Division, Réaction) : Gelée ocre et Gelée ocre 2, de taille Moyenne (M), 26 PV chacun."), Text(fight));
        Assert.Equal(450, Fight.ExperienceOf(fight.Enemies[0]));
        Assert.Equal(0, Fight.ExperienceOf(fight.Enemies[1]));
        Assert.Equal(fight.Enemies[0], fight.Order[fight.Order.ToList().IndexOf(fight.Enemies[1]) - 1]);

        // Saved and restored with its smaller size and origin.
        var restored = Fight.Restore(Catalog, fight.Save(), new ScriptedRandomSource());
        Assert.Equal(0, Fight.ExperienceOf(restored.Enemies[1]));
    }

    [Fact]
    public void AGoblinBoss_RedirectsAnAttack_ToAnAllyAtItsSide()
    {
        // Thorin (20) attacks the boss (1); its Reaction swaps it with the goblin (1), which takes the hit: 19, 2d6 [3, 3] + 3.
        var fight = Fight.Start(Catalog, FightTests.Thorin(),
            [new EnemyGroup("goblin-boss", 1, CombatRange.Melee), new EnemyGroup("goblin-warrior", 1, CombatRange.Melee)],
            new ScriptedRandomSource(20, 1, 1, 19, 3, 3, 3, 3));
        var boss = fight.Enemies.Single(e => e.Id == "goblin-boss");
        var goblin = fight.Enemies.Single(e => e.Id == "goblin-warrior");
        fight.Attack("greatsword", boss.Id);
        Assert.Contains("Chef gobelin échange sa place avec", Text(fight));
        Assert.Equal(boss.MaxHitPoints, boss.HitPoints);
        Assert.True(goblin.HitPoints < goblin.MaxHitPoints, Text(fight));
        Assert.True(boss.ReactionUsed);
    }

    [Fact]
    public void ABulette_LeapsAcrossTheField_AndAttacksTheSameTurn()
    {
        int leaps = 0;
        for (ulong seed = 1; seed <= 30; seed++)
        {
            var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("bulette", 1, CombatRange.Far)], new SeededRandomSource(seed));
            if (!Text(fight).Contains("Bulette : Bond (action Bonus), 6 m de déplacement en plus."))
                continue;
            leaps++;
            Assert.Equal(CombatRange.Melee, fight.Enemies[0].Range);
            Assert.Contains("Bulette → Thorin", Text(fight));
        }
        Assert.True(leaps > 0);
    }

    [Fact]
    public void AGiantHyena_GoesOnARampage_AfterBitingABloodiedCharacter()
    {
        int rampages = 0;
        string last = "";
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var hero = FightTests.Thorin() with { CurrentHitPoints = 5 };
            // Everyone is Bloodied: whoever the hyena bites sets off its Rampage.
            IReadOnlyList<FightCompanion> wounded = [.. Companions().Select(c => c with { Sheet = c.Sheet with { CurrentHitPoints = 4 } })];
            var fight = Fight.Start(Catalog, hero, [new EnemyGroup("giant-hyena", 1, CombatRange.Melee)], new SeededRandomSource(seed), companions: wounded);
            CombatTactics.AutoResolve(fight);
            var log = Text(fight);
            last = log;
            if (!log.Contains("Hyène géante se déchaîne (Déchaînement (1/jour), action Bonus)."))
                continue;
            rampages++;
            Assert.Contains("(action Bonus) : [", log);
            Assert.Single(log.Split("se déchaîne").Skip(1));
        }
        Assert.True(rampages > 0, last);
    }

    [Fact]
    public void ACopperWyrmlingsSlowingBreath_HalvesSpeed_AndEndsAfterTheNextTurn()
    {
        int slowed = 0;
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("copper-dragon-wyrmling", 1, CombatRange.Melee)], new SeededRandomSource(seed), companions: Companions());
            CombatTactics.AutoResolve(fight);
            var log = Text(fight);
            if (!log.Contains("est ralenti (Souffle ralentissant)"))
                continue;
            slowed++;
            Assert.True(log.Contains("n’est plus ralenti (Souffle ralentissant)") || fight.Order.Any(c => c.Slowed), log);
        }
        Assert.True(slowed > 0);
    }

    [Fact]
    public void ASlowedCharacter_HasHalfSpeed_NoReaction_AndOneActionOrBonusAction()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("copper-dragon-wyrmling", 1, CombatRange.Far)], new SeededRandomSource(1));
        var thorin = fight.Player;
        int speed = fight.Speed(thorin);
        var state = fight.Save();
        var hindered = state with
        {
            Combatants = [.. state.Combatants.Select(c => c.Id == thorin.Id
                ? c with { Hindrances = [new Hindrance(MonsterHindrance.Slowed, "copper-dragon-wyrmling", "slowing-breath", Rpg.Systems.Srd521.Abilities.Ability.Constitution, 11, int.MaxValue)], BonusActionUsed = true, ActionUsed = false, ReactionUsed = false }
                : c)],
        };
        var restored = Fight.Restore(Catalog, hindered, new SeededRandomSource(2));
        var slowed = restored.Player;
        Assert.Equal(speed / 2, restored.Speed(slowed));
        Assert.True(slowed.ReactionUsed);
        Assert.True(slowed.ActionUsed);
    }

    [Fact]
    public void AGoldWyrmlingsWeakeningBreath_IsSavedAgainstAtTheEndOfEachTurn()
    {
        int weakened = 0, repeated = 0;
        for (ulong seed = 1; seed <= 60; seed++)
        {
            var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("gold-dragon-wyrmling", 1, CombatRange.Melee)], new SeededRandomSource(seed), companions: Companions());
            CombatTactics.AutoResolve(fight);
            var log = Text(fight);
            if (!log.Contains("est affaibli (Souffle affaiblissant)"))
                continue;
            weakened++;
            if (log.Contains("  Souffle affaiblissant : "))
                repeated++;
        }
        Assert.True(weakened > 0 && repeated > 0);
    }
}
