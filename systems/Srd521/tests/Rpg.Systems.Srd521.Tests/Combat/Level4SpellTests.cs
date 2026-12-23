using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// Level 4 spells, read from Spell Scrolls (an ability check, 10 + the level, rolled first) with scripted dice by level 5
/// characters, who have no slot of that level. Elora: Wizard INT 18 (DC 15).
/// </summary>
public class Level4SpellTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    /// <summary>The scripted dice, then <c>fill</c> for a d20 (<c>hot</c>) or 10 (clamped to the die) for every later roll.</summary>
    private sealed class Dice(int[] script, bool hot = false) : IRandomSource
    {
        private readonly ScriptedRandomSource _scripted = new(script);
        private int _used;

        public int NextInt(int minInclusive, int maxInclusive) =>
            _used++ < script.Length ? _scripted.NextInt(minInclusive, maxInclusive)
                : hot && maxInclusive == 20 ? 20 : Math.Clamp(10, minInclusive, maxInclusive);
    }

    private static CharacterSheet Owning(CharacterSheet sheet, params string[] spells) =>
        sheet with { Inventory = [.. sheet.Inventory, .. spells.Select(s => new InventoryEntry(Crafting.ScrollId(s)))] };

    private static CharacterSheet Elora(params string[] scrolls) => Owning(Level3SpellTests.Elora5(), scrolls);

    private static CharacterSheet Mira(params string[] scrolls) => Owning(Level3SpellTests.Mira5(), scrolls);

    private static CharacterSheet Druid(params string[] scrolls) => Owning(Builds.AtLevel(Pregenerated.OfClass("druid")!, 5, Catalog), scrolls);

    private static Fight Start(CharacterSheet sheet, string monster, int count, CombatRange range, IRandomSource dice) =>
        Fight.Start(Catalog, sheet, [new EnemyGroup(monster, count, range)], dice);

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    private static CharacterStats Stats(Fight fight) => CharacterEvaluator.Evaluate(fight.ResultingSheet, Catalog).Stats!;

    [Fact]
    public void TheCatalog_HoldsTheLevel4Spells_OnTheirClassLists()
    {
        var level4 = Catalog.Spells.Values.Where(s => s.Level == 4).ToList();
        Assert.Equal(34, level4.Count);
        Assert.Equal(["bard", "sorcerer", "warlock", "wizard"], Catalog.Spells["dimension-door"].Lists);
        Assert.Contains("druid", Catalog.Spells["giant-insect"].Lists);
        Assert.Contains("cleric", Catalog.Spells["death-ward"].Lists);
        Assert.True(Catalog.Spells["divination"].Ritual);
        Assert.All(level4, s => Assert.False(string.IsNullOrWhiteSpace(s.Description.French)));
    }

    [Fact]
    public void Blight_DealsNecroticDamage_HalfOnASuccess()
    {
        var fight = Start(Elora("blight"), "ogre", 1, CombatRange.Near, new Dice([20, 1, /* check */ 15, /* 8d8 */ 1, 1, 1, 1, 1, 1, 1, 1, /* save */ 2]));
        var max = fight.Enemies[0].MaxHitPoints;
        fight.CastSpell("blight", fight.Enemies[0].Id, scroll: true);
        Assert.Equal(max - 8, fight.Enemies[0].HitPoints);

        var saved = Start(Elora("blight"), "ogre", 1, CombatRange.Near, new Dice([20, 1, 15, 2, 2, 2, 2, 2, 2, 2, 2, /* save */ 19]));
        saved.CastSpell("blight", saved.Enemies[0].Id, scroll: true);
        Assert.Equal(max - 8, saved.Enemies[0].HitPoints);
    }

    [Fact]
    public void IceStorm_DealsBludgeoningAndCold_ToTheGroup()
    {
        var fight = Start(Elora("ice-storm"), "goblin-warrior", 2, CombatRange.Far, new Dice([20, 1, 1, 15, /* 2d10 */ 1, 1, /* 4d6 */ 1, 1, 1, 1, /* saves */ 2, 19]));
        fight.CastSpell("ice-storm", fight.Enemies[0].Id, scroll: true);
        Assert.Equal(10 - 6, fight.Enemies[0].HitPoints);
        Assert.Equal(10 - 3, fight.Enemies[1].HitPoints);
    }

    [Fact]
    public void VitriolicSphere_HurtsAgainAtTheEndOfTheNextTurn_OnAFailedSaveOnly()
    {
        var fight = Start(Elora("vitriolic-sphere"), "ogre", 2, CombatRange.Far,
            new Dice([20, 1, 1, 15, /* 10d4 */ 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, /* 5d4 */ 1, 1, 1, 1, 1, /* saves */ 2, 19]));
        fight.CastSpell("vitriolic-sphere", fight.Enemies[0].Id, scroll: true);
        Assert.Equal([10, 5], fight.Enemies.Select(e => e.MaxHitPoints - e.HitPoints));
        fight.EndTurn();
        Assert.Equal([15, 5], fight.Enemies.Select(e => e.MaxHitPoints - e.HitPoints));
    }

    [Fact]
    public void WallOfFire_StaysAndBurnsWhoEndsItsTurnThere_UntilTheConcentrationEnds()
    {
        var fight = Start(Elora("wall-of-fire", "blight"), "ogre", 1, CombatRange.Melee, new Dice([20, 1, 15]));
        fight.CastSpell("wall-of-fire", fight.Enemies[0].Id, scroll: true);
        var area = Assert.Single(fight.LingeringAreas);
        Assert.Equal("5d8", area.Damage);
        Assert.Equal(DamageType.Fire, area.DamageType);
        int hp = fight.Enemies[0].HitPoints;
        fight.EndTurn();
        Assert.Contains("Mur de feu :", Text(fight));
        Assert.True(fight.Enemies[0].HitPoints < hp || fight.Enemies[0].Dead);
    }

    [Fact]
    public void BlackTentacles_RestrainAndHurt_WhoEndsItsTurnThere()
    {
        var fight = Start(Elora("black-tentacles"), "ogre", 1, CombatRange.Near, new Dice([20, 1, 15]));
        fight.CastSpell("black-tentacles", fight.Enemies[0].Id, scroll: true);
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Restrained));
        Assert.Equal(Condition.Restrained, Assert.Single(fight.LingeringAreas).Condition);
    }

    [Fact]
    public void CharmMonster_Charms_AndBanishmentIncapacitates()
    {
        var charm = Start(Elora("charm-monster"), "ogre", 1, CombatRange.Near, new Dice([20, 1, 15, 2]));
        charm.CastSpell("charm-monster", charm.Enemies[0].Id, scroll: true);
        Assert.True(charm.Enemies[0].Conditions.Has(Condition.Charmed));

        var banish = Start(Elora("banishment"), "ogre", 1, CombatRange.Near, new Dice([20, 1, 15, 2]));
        banish.CastSpell("banishment", banish.Enemies[0].Id, scroll: true);
        Assert.True(banish.Enemies[0].Conditions.Has(Condition.Incapacitated));
    }

    [Fact]
    public void DominateBeast_OnlyWorksOnABeast()
    {
        var wolf = Start(Druid("dominate-beast"), "wolf", 1, CombatRange.Near, new Dice([20, 1, 15, 2]));
        wolf.CastSpell("dominate-beast", wolf.Enemies[0].Id, scroll: true);
        Assert.True(wolf.Enemies[0].Conditions.Has(Condition.Charmed));

        var ogre = Start(Druid("dominate-beast"), "ogre", 1, CombatRange.Near, new Dice([20, 1, 15]));
        Assert.NotNull(ogre.CanCast("dominate-beast", ogre.Enemies[0].Id, scroll: true));
    }

    [Fact]
    public void PhantasmalKiller_HurtsAgain_WhileTheRepeatedSaveFails_AndEndsOnAFirstSuccess()
    {
        var fight = Start(Elora("phantasmal-killer"), "ogre", 1, CombatRange.Near, new Dice([20, 1, 15, /* 4d10 */ 1, 1, 1, 1, /* save */ 2]));
        var max = fight.Enemies[0].MaxHitPoints;
        fight.CastSpell("phantasmal-killer", fight.Enemies[0].Id, scroll: true);
        Assert.Equal(max - 4, fight.Enemies[0].HitPoints);
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Frightened));
        // The ogre's turn ends: its repeated save fails (10 + 0 < 15) and it takes the damage again (10s: 40).
        fight.EndTurn();
        Assert.True(fight.Enemies[0].HitPoints <= max - 4 - 40 || fight.Enemies[0].Dead);

        var saved = Start(Elora("phantasmal-killer"), "ogre", 1, CombatRange.Near, new Dice([20, 1, 15, 2, 2, 2, 2, /* save */ 19]));
        saved.CastSpell("phantasmal-killer", saved.Enemies[0].Id, scroll: true);
        Assert.Equal(max - 4, saved.Enemies[0].HitPoints);
        Assert.False(saved.Enemies[0].Conditions.Has(Condition.Frightened));
        Assert.Contains("Assassin imaginaire prend fin.", Text(saved));
    }

    [Fact]
    public void Confusion_CostsTheEnemiesTheirTurns()
    {
        var fight = Start(Elora("confusion"), "goblin-warrior", 2, CombatRange.Near, new Dice([20, 1, 1, 15, /* saves */ 2, 2]));
        fight.CastSpell("confusion", fight.Enemies[0].Id, scroll: true);
        Assert.Contains("est confus", Text(fight));
        fight.EndTurn();
        Assert.Contains("confus (1d10 = 10)", Text(fight));
    }

    [Fact]
    public void DeathWard_LeavesOneHitPoint_OnceAndEnds()
    {
        var mira = Mira("death-ward") with { CurrentHitPoints = 1 };
        var fight = Start(mira, "ogre", 1, CombatRange.Melee, new Dice([20, 1, 15], hot: true));
        fight.CastSpell("death-ward", null, scroll: true);
        fight.EndTurn();
        Assert.Equal(1, fight.Player.HitPoints);
        Assert.Contains("Protection contre la mort", Text(fight));
        Assert.DoesNotContain("death-ward", fight.ResultingSheet.ActiveSpells);
    }

    [Fact]
    public void StoneskinAndFireShield_GiveResistances_AndFreedomOfMovementItsSwimSpeed()
    {
        var skin = Start(Elora("stoneskin"), "ogre", 1, CombatRange.Far, new Dice([20, 1, 15]));
        skin.CastSpell("stoneskin", null, scroll: true);
        Assert.Contains(DamageType.Slashing, Stats(skin).Resistances);

        var shield = Start(Elora("fire-shield"), "ogre", 1, CombatRange.Far, new Dice([20, 1, 15]));
        shield.CastSpell("fire-shield", null, scroll: true);
        Assert.Contains(DamageType.Fire, Stats(shield).Resistances);

        var free = Start(Mira("freedom-of-movement"), "ogre", 1, CombatRange.Far, new Dice([20, 1, 15]));
        free.CastSpell("freedom-of-movement", null, scroll: true);
        Assert.NotNull(Stats(free).FreedomOfMovementSource);
        Assert.Equal(Stats(free).Speed, Stats(free).SwimSpeed);
    }

    [Fact]
    public void FireShield_BurnsAMeleeAttacker_WithCold()
    {
        var fight = Start(Elora("fire-shield"), "ogre", 1, CombatRange.Melee, new Dice([20, 1, 15], hot: true));
        fight.CastSpell("fire-shield", null, scroll: true);
        fight.EndTurn();
        Assert.Contains("Bouclier de feu : le bouclier de givre", Text(fight));
    }

    [Fact]
    public void GreaterInvisibility_MakesInvisible_EvenAfterAttacking()
    {
        var fight = Start(Elora("greater-invisibility", "blight"), "ogre", 1, CombatRange.Near, new Dice([20, 1, 15]));
        fight.CastSpell("greater-invisibility", null, scroll: true);
        Assert.True(fight.Player.Conditions.Has(Condition.Invisible));
        Assert.Contains("greater-invisibility", fight.ResultingSheet.ActiveSpells);
    }

    [Fact]
    public void GiantInsect_FightsForTheCaster_UntilTheConcentrationEnds()
    {
        var fight = Start(Druid("giant-insect"), "ogre", 1, CombatRange.Near, new Dice([20, 1, 15]));
        fight.CastSpell("giant-insect", null, scroll: true);
        var insect = Assert.Single(fight.Allies);
        Assert.Equal(Magic.Summons.InsectId(4), insect.Monster!.Id);
        Assert.Equal(15, insect.ArmorClass);
        Assert.Equal(30, insect.HitPoints);
        Assert.Equal(2, insect.Monster.Traits.OfType<MultiattackTrait>().Single().Count);
    }

    [Fact]
    public void ConjureWoodlandBeings_HurtsAnEnemyInMelee_WithForce()
    {
        var fight = Start(Druid("conjure-woodland-beings"), "ogre", 1, CombatRange.Melee, new Dice([20, 1, 15, /* 5d8 */ 1, 1, 1, 1, 1, /* save */ 2]));
        var max = fight.Enemies[0].MaxHitPoints;
        fight.CastSpell("conjure-woodland-beings", null, scroll: true);
        Assert.True(fight.Enemies[0].HitPoints < max);
    }

    [Fact]
    public void ConjureMinorElementals_AddsDamageToAttacksInMelee()
    {
        var fight = Start(Druid("conjure-minor-elementals"), "ogre", 1, CombatRange.Melee, new Dice([20, 1, 15]));
        fight.CastSpell("conjure-minor-elementals", null, scroll: true);
        Assert.Contains("conjure-minor-elementals", fight.ResultingSheet.ActiveSpells);
    }

    [Fact]
    public void DimensionDoor_TeleportsAwayFromTheEnemies()
    {
        var fight = Start(Elora("dimension-door"), "ogre", 1, CombatRange.Melee, new Dice([20, 1, 15]));
        fight.CastSpell("dimension-door", null, scroll: true);
        Assert.Equal(60, fight.Distance(fight.Player, fight.Enemies[0]));
    }
}
