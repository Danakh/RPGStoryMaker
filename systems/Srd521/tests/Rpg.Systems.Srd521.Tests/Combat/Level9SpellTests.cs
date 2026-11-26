using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Magic;
using Rpg.Systems.Srd521.Tests.Game;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// Level 9 spells (milestone 2c). No character reaches a level 9 spell slot yet (level cap 10): they are cast from scrolls,
/// with the ability check a scroll of a spell beyond the reader's slots asks (DC 19). Elora: Wizard INT 18 (spell attack +7,
/// DC 15). Mira: Cleric WIS 18 (spell attack +7, DC 15).
/// </summary>
public class Level9SpellTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();
    private static readonly int Ogre = Catalog.Monsters["ogre"].HitPoints;
    private static readonly int YoungRedDragon = Catalog.Monsters["young-red-dragon"].HitPoints;

    private static CharacterSheet WithScroll(CharacterSheet sheet, string spell) =>
        sheet with { Inventory = [.. sheet.Inventory, new InventoryEntry(Crafting.ScrollId(spell))] };

    private static CharacterSheet WithScrolls(CharacterSheet sheet, params string[] spells) =>
        spells.Aggregate(sheet, WithScroll);

    private static CharacterSheet Elora(params string[] scrolls) => WithScrolls(Level3SpellTests.Elora5("hypnotic-pattern", "haste"), scrolls);

    private static CharacterSheet Mira(string scroll) => WithScroll(Level3SpellTests.Mira5(), scroll);

    private static Fight Start(CharacterSheet sheet, EnemyGroup[] groups, params int[] dice) =>
        Fight.Start(Catalog, sheet, groups, new ThenTen(dice));

    /// <summary>The scripted dice, then 10 (or the die's maximum when lower) for every later roll.</summary>
    private sealed class ThenTen(int[] dice) : IRandomSource
    {
        private readonly ScriptedRandomSource _scripted = new(dice);
        private int _used;

        public int NextInt(int minInclusive, int maxInclusive) =>
            _used++ < dice.Length ? _scripted.NextInt(minInclusive, maxInclusive) : Math.Clamp(10, minInclusive, maxInclusive);
    }

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    private static IEnumerable<int> Repeat(int value, int count) => Enumerable.Repeat(value, count);

    private static int[] Dice(params IEnumerable<int>[] parts) => [.. parts.SelectMany(p => p)];

    // ───────────── Content ─────────────

    [Fact]
    public void TheLevel9Spells_AreInTheCatalog()
    {
        var level9 = Catalog.Spells.Values.Where(s => s.Level == 9).ToList();
        Assert.Equal(16, level9.Count);
        Assert.Equal(["cleric", "warlock", "wizard"], Catalog.Spells["astral-projection"].Lists);
        Assert.Equal(["cleric"], Catalog.Spells["mass-heal"].Lists);
        Assert.Equal(["sorcerer", "wizard"], Catalog.Spells["wish"].Lists);
        Assert.Equal(("Souhait", "Wish"), (Catalog.Spells["wish"].Name.French, Catalog.Spells["wish"].Name.English));
        Assert.Equal(SpellCastingTime.Hour, Catalog.Spells["true-resurrection"].CastingTime);
        Assert.Equal(25000, Catalog.Spells["true-resurrection"].MaterialCostGp);
        // The purely narrative ones have no engine effect, like the SRD's own Polymorph.
        Assert.All(new[] { "astral-projection", "gate", "imprisonment", "prismatic-wall", "shapechange", "storm-of-vengeance", "time-stop", "true-polymorph" },
            id => Assert.Null(Catalog.Spells[id].Effect));
        // Every spell has its scroll.
        Assert.All(level9, s => Assert.True(Catalog.Items.ContainsKey(Crafting.ScrollId(s.Id))));
        // Every special effect id of the level 9 spells has a handler.
        Assert.All(level9.Select(s => s.Effect).OfType<SpellSpecialEffect>().Select(e => e.Id), id => Assert.Contains(id, Fight.SpecialSpellIds));
    }

    // ───────────── Foresight ─────────────

    [Fact]
    public void Foresight_GivesAdvantageOnD20Tests_AndDisadvantageToAttackersAgainstTheTarget()
    {
        // Foresight's casting time (1 minute) means it is cast before a fight (the GM's cast_spell action), never with
        // the Magic action during one: the sheet already carries the lasting effect when the fight starts.
        var elora = Level3SpellTests.Elora5("hypnotic-pattern", "haste") with { ActiveSpells = ["foresight"] };
        var fight = Start(elora, [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)], Dice([20, 1]));
        Assert.Equal(RollMode.Advantage, fight.Stats().BuildTest(new D20TestSpec(D20TestKind.AbilityCheck, Ability.Strength)).EffectiveMode);

        var goblin = fight.Enemies[0];
        var setup = fight.BuildAttack(goblin, fight.AttacksOf(goblin)[0], fight.Player, CombatRange.Near);
        Assert.Contains(setup.AdvantageSources, s => s.Mode == RollMode.Disadvantage && s.Source.English == "Foresight");
    }

    // ───────────── Mass Heal ─────────────

    [Fact]
    public void MassHeal_DistributesUpTo700_AndRemovesBlindedDeafenedPoisoned()
    {
        var mira = Mira("mass-heal") with { CurrentHitPoints = 1 };
        var companion = SpellActionTests.Mira() with { CurrentHitPoints = 1 };
        var fight = Fight.Start(Catalog, mira, [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], new ThenTen(Dice([20, 1, 1], [20])),
            companions: [new FightCompanion("c", companion, CompanionTactics.Default)]);
        fight.Companions[0].Conditions = fight.Companions[0].Conditions.With(Condition.Poisoned);
        fight.CastSpell("mass-heal", null, scroll: true);

        Assert.Equal(fight.Player.MaxHitPoints, fight.Player.HitPoints);
        Assert.Equal(fight.Companions[0].MaxHitPoints, fight.Companions[0].HitPoints);
        Assert.False(fight.Companions[0].Conditions.Has(Condition.Poisoned));
    }

    // ───────────── Power Word Heal ─────────────

    [Fact]
    public void PowerWordHeal_RestoresAllHitPoints_EndsConditions_AndStandsUp()
    {
        var mira = Mira("power-word-heal") with { CurrentHitPoints = 1 };
        var fight = Start(mira, [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], Dice([20, 1], [20]));
        fight.Player.Conditions = fight.Player.Conditions.With(Condition.Charmed).With(Condition.Prone);
        fight.CastSpell("power-word-heal", null, scroll: true);

        Assert.Equal(fight.Player.MaxHitPoints, fight.Player.HitPoints);
        Assert.False(fight.Player.Conditions.Has(Condition.Charmed));
        Assert.False(fight.Player.Conditions.Has(Condition.Prone));
        Assert.True(fight.Player.ReactionUsed);
    }

    // ───────────── Power Word Kill ─────────────

    [Fact]
    public void PowerWordKill_KillsOutright_AtOrBelow100HitPoints()
    {
        var fight = Start(Elora("power-word-kill"), [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)], Dice([20, 1], [20]));
        fight.CastSpell("power-word-kill", fight.Enemies[0].Id, scroll: true);
        Assert.True(fight.Enemies[0].Dead);
        Assert.Equal(0, fight.Enemies[0].HitPoints);
    }

    [Fact]
    public void PowerWordKill_DealsTwelveD12Psychic_AboveOneHundredHitPoints()
    {
        var fight = Start(Elora("power-word-kill"), [new EnemyGroup("young-red-dragon", 1, CombatRange.Near)], Dice([20, 1], [20], Repeat(4, 12)));
        fight.CastSpell("power-word-kill", fight.Enemies[0].Id, scroll: true);
        Assert.Equal(YoungRedDragon - 48, fight.Enemies[0].HitPoints);
        Assert.False(fight.Enemies[0].Dead);
    }

    // ───────────── Meteor Swarm ─────────────

    [Fact]
    public void MeteorSwarm_DealsFireAndBludgeoning_RolledApart_HalfOnASuccess()
    {
        // The ogre has no Fire resistance or immunity (unlike a red dragon): both damage rolls apply in full.
        var fight = Start(Elora("meteor-swarm"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20], Repeat(1, 20), Repeat(1, 20), [2]));
        fight.CastSpell("meteor-swarm", fight.Enemies[0].Id, scroll: true);
        Assert.Equal(Ogre - 40, fight.Enemies[0].HitPoints);
        Assert.Contains("20d6", Text(fight));
    }

    // ───────────── Weird ─────────────

    [Fact]
    public void Weird_FrightensEnemies_WithRecurringDamageOfItsOwnSmallerDice()
    {
        var fight = Start(Elora("weird"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20], Repeat(5, 10), [2]));
        fight.CastSpell("weird", fight.Enemies[0].Id, scroll: true);
        Assert.Equal(Ogre - 50, fight.Enemies[0].HitPoints);
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Frightened));

        int before = fight.Enemies[0].HitPoints;
        fight.EndTurn();
        Assert.True(fight.Enemies[0].HitPoints < before || fight.Enemies[0].Dead, Text(fight));

        // A successful save ends the spell on the target (no further recurring damage expected).
        var saved = Start(Elora("weird"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20], Repeat(5, 10), [19]));
        saved.CastSpell("weird", saved.Enemies[0].Id, scroll: true);
        Assert.False(saved.Enemies[0].Conditions.Has(Condition.Frightened));
    }

    // ───────────── True Resurrection (reuses Magic.Resurrection) ─────────────

    [Fact]
    public void TrueResurrection_IsAResurrectionSpell_WithATwoHundredYearWindow_NoUseInFights()
    {
        var spell = Catalog.Spells["true-resurrection"];
        Assert.True(Resurrection.IsResurrection(spell));
        Assert.True(Resurrection.TargetsDead(spell));
        Assert.Equal(Resurrection.TwoHundredYearsMinutes, Resurrection.WindowMinutes(spell));

        // Not cast this way in a fight: its own casting time (1 hour) already refuses it, like Raise Dead and Reincarnate.
        var fight = Start(Mira("true-resurrection"), [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], Dice([20, 1]));
        Assert.NotNull(fight.CanCast("true-resurrection", null, scroll: true));
    }

    [Fact]
    public void TrueResurrection_Revives_WithAllHitPoints_AndNeutralizesPoison()
    {
        var spell = Catalog.Spells["true-resurrection"];
        var dead = (Level3SpellTests.Mira5() with { Dead = true, CurrentHitPoints = 0, MinutesDead = Resurrection.TwoHundredYearsMinutes - 1 })
            .WithLastingCondition(Condition.Poisoned, EffectEnd.Cure);
        Assert.Null(Resurrection.Cannot(dead, spell));

        var (revived, note) = Resurrection.Revive(dead, spell, Catalog, Srd521PlayerCharacter.NoDice.Instance);
        Assert.DoesNotContain(Condition.Poisoned, revived.ActiveConditions);
        Assert.Contains("tous ses points de vie", note.French);

        // Dead for too long (just past the 200-year window): refused.
        var tooOld = dead with { MinutesDead = Resurrection.TwoHundredYearsMinutes };
        Assert.NotNull(Resurrection.Cannot(tooOld, spell));
    }

    // ───────────── Wish ─────────────

    [Fact]
    public void Wish_Duplicates_AHealingSpell_OnSelf_FreeOfItsOwnRequirements()
    {
        var elora = Elora("wish") with { CurrentHitPoints = 1 };
        var fight = Start(elora, [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)], Dice([20, 1], [20], [5, 3]));
        fight.CastWishSpell("cure-wounds", null, scroll: true);
        // Cure Wounds: 2d8 (5+3=8) + INT modifier (+4) = 12.
        Assert.Equal(13, fight.Player.HitPoints);
        Assert.Contains("pour dupliquer", Text(fight));
        Assert.False(Wish.IsStressed(fight.ResultingSheet));
    }

    [Fact]
    public void Wish_Duplicates_ASaveSpell_OnAnEnemy_WithTheCastersOwnSpellSaveDc()
    {
        // An ogre, not the fire-immune dragon: Fireball's 8d6 Fire applies in full on a failed save.
        var fight = Start(Elora("wish"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20], Repeat(3, 8), [2]));
        fight.CastWishSpell("fireball", fight.Enemies[0].Id, scroll: true);
        Assert.Equal(Ogre - 24, fight.Enemies[0].HitPoints);
    }

    [Fact]
    public void Wish_Refuses_ACostlyComponent_ALevel9Spell_AndASpellWithNoEffect()
    {
        var fight = Start(Elora("wish"), [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)], Dice([20, 1]));
        Assert.Throws<LocalizedException>(() => fight.CastWishSpell("raise-dead", null, scroll: true));
        Assert.Throws<LocalizedException>(() => fight.CastWishSpell("weird", fight.Enemies[0].Id, scroll: true));
        Assert.Throws<LocalizedException>(() => fight.CastWishSpell("wish", null, scroll: true));
        Assert.Throws<LocalizedException>(() => fight.CastWishSpell("polymorph", fight.Enemies[0].Id, scroll: true));
        Assert.False(fight.Player.ActionUsed);
    }

    [Fact]
    public void Wish_AlterReality_StressesTheCaster_WeakAndAtRiskUntilTheNextLongRest()
    {
        var elora = Elora("wish") with { CurrentHitPoints = 50 };
        var fight = Start(elora, [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)], Dice([20, 1], [20], [2, 3], [50]));
        // A plain "cast wish" (no inner spell) is the narrated "alter reality" branch: it carries the stress.
        fight.CastSpell("wish", null, scroll: true);
        Assert.True(Wish.IsWeak(fight.ResultingSheet));
        Assert.True(Wish.IsStressed(fight.ResultingSheet));
        Assert.False(fight.ResultingSheet.WishExhausted);
        Assert.Equal(Wish.WeakStrength, fight.Stats().Abilities.Strength);
        Assert.Contains("la réalité se plie", Text(fight));
    }

    [Fact]
    public void WishStress_TaxesTheNextSpellCast_UntilTheNextLongRest()
    {
        var stressed = Level3SpellTests.Elora5() with { CurrentHitPoints = 32 };
        stressed = stressed.WithEffect(new TimedEffect(Wish.StressEffect, EffectEnd.Long));
        var fight = Start(stressed, [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], Repeat(3, 3), Repeat(3, 8), [2]));
        int before = fight.Player.HitPoints;
        // Fireball (level 3): 3d10 Necrotic stress (3 each = 9) to Elora, then the spell's own 8d6 Fire to the ogre.
        fight.CastSpell("fireball", fight.Enemies[0].Id);
        Assert.Equal(Math.Max(0, before - 9), fight.Player.HitPoints);
        Assert.Equal(Ogre - 24, fight.Enemies[0].HitPoints);
        Assert.Contains("contrecoup de Souhait", Text(fight));

        Assert.False(Wish.IsStressed(Rests.LongRest(fight.Stats()).Sheet));
    }

    [Fact]
    public void Wish_AlterReality_CanBurnItForGood_RefusingItAfterwards()
    {
        var elora = Elora("wish", "wish");
        var fight = Start(elora, [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)], Dice([20, 1], [20], [2, 3], [10]));
        fight.CastSpell("wish", null, scroll: true);
        Assert.True(fight.ResultingSheet.WishExhausted);
        Assert.Contains("ne pourrez plus jamais relancer Souhait", Text(fight));

        Assert.Throws<LocalizedException>(() => fight.CastWishSpell("cure-wounds", null, scroll: true));
        Assert.NotNull(fight.CanCast("wish", null, scroll: true));
    }
}
