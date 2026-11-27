using System.Reflection;
using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Classes;

/// <summary>
/// Paladin and Ranger levels 11 to 15: tables, Radiant Strikes, Smite of Protection, Restoring Touch (Paladin); Superior
/// Hunter's Prey, Relentless Hunter, Nature's Veil, Superior Hunter's Defense (Ranger).
/// </summary>
public class PaladinRanger11To15Tests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static CharacterSheet Sigrun(int level) => Builds.AtLevel(Pregenerated.OfClass("paladin")!, level, Catalog);

    private static CharacterStats Stats(CharacterSheet sheet)
    {
        var evaluation = CharacterEvaluator.Evaluate(sheet, Catalog);
        Assert.True(evaluation.IsComplete, string.Join(" ", evaluation.Errors.Select(e => e.English).Concat(evaluation.PendingChoices.Select(c => c.ChoiceId))));
        return evaluation.Stats!;
    }

    private static Fight Start(CharacterSheet sheet, string monster, int count, CombatRange range, params int[] dice) =>
        Fight.Start(Catalog, sheet, [new EnemyGroup(monster, count, range)], new ThenTen(dice));

    private static Fight Start(CharacterSheet sheet, string monster, CombatRange range, params int[] dice) =>
        Start(sheet, monster, 1, range, dice);

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    private static object? Private(Fight fight, string name, params object?[] args) =>
        typeof(Fight).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(fight, args);

    // ───────────── Level-up and tables ─────────────

    [Theory]
    [InlineData("paladin")]
    public void LevelUp_From10To15_KeepsTheCharacterComplete_AndStopsAtTheCap(string classId)
    {
        var sheet = Builds.AtLevel(Pregenerated.OfClass(classId)!, 10, Catalog);
        for (int level = 11; level <= 15; level++)
        {
            var (raised, note) = Advancement.Apply(sheet with { Experience = Advancement.ExperienceThresholds[level - 1] }, Catalog);
            Assert.Equal(level, raised.Level);
            Assert.NotNull(note);
            sheet = Builds.AtLevel(raised, level, Catalog);
            Stats(sheet);
        }
        Assert.Equal(15, Advancement.LevelCap(Catalog.Classes[classId]));
        Assert.Equal(15, Advancement.Apply(sheet with { Experience = 300000 }, Catalog).Sheet.Level);
    }

    [Theory]
    [InlineData(11, new[] { 4, 3, 3 })]
    [InlineData(12, new[] { 4, 3, 3 })]
    [InlineData(13, new[] { 4, 3, 3, 1 })]
    [InlineData(14, new[] { 4, 3, 3, 1 })]
    [InlineData(15, new[] { 4, 3, 3, 2 })]
    public void HalfCasters_SpellSlots_FollowTheClassTable(int level, int[] slots)
    {
        var stats = Stats(Sigrun(level));
        Assert.Equal(slots, stats.SpellSlots.Select(s => s.Maximum).Where(m => m > 0).ToArray());
    }

    [Theory]
    [InlineData(11, 10)]
    [InlineData(12, 10)]
    [InlineData(13, 11)]
    [InlineData(14, 11)]
    [InlineData(15, 12)]
    public void PreparedSpells_FollowTheClassTable(int level, int prepared)
    {
        // The always-prepared spells (Smite, Steed, oath spells) come on top of the chosen ones.
        var paladin = Sigrun(level);
        int chosen = paladin.Choices.Where(c => c.Key.StartsWith("class.paladin.prepared", StringComparison.Ordinal)).Sum(c => c.Value.Count);
        Assert.Equal(prepared, chosen);
    }

    [Fact]
    public void ChannelDivinity_GainsAThirdUse_AtLevel11()
    {
        Assert.Equal(2, Stats(Sigrun(10)).ChannelDivinity!.Maximum);
        Assert.Equal(3, Stats(Sigrun(11)).ChannelDivinity!.Maximum);
    }

    [Fact]
    public void OathOfDevotion_AlwaysPreparesFreedomOfMovementAndGuardianOfFaith_FromLevel13()
    {
        Assert.DoesNotContain("freedom-of-movement", Stats(Sigrun(12)).Spells.Select(s => s.Spell.Id));
        var thirteen = Stats(Sigrun(13)).Spells.Select(s => s.Spell.Id).ToList();
        Assert.Contains("freedom-of-movement", thirteen);
        Assert.Contains("guardian-of-faith", thirteen);
    }

    // ───────────── Radiant Strikes ─────────────

    [Fact]
    public void RadiantStrikes_AddsRadiantDamage_OnAMeleeWeaponHit()
    {
        var sheet = Sigrun(11);
        Assert.NotNull(Stats(sheet).RadiantStrikesSource);
        // The ogre (59 HP) survives the first hit: Radiant Strikes applies on top of it.
        var fight = Start(sheet, "ogre", CombatRange.Melee, 20, 1, /* attack */ 15);
        var enemy = fight.Enemies[0];
        fight.Attack("longsword", enemy.Id);
        Assert.Contains("Frappes radiantes", Text(fight));
    }

    [Fact]
    public void RadiantStrikes_DoesNotApply_ToAThrownWeapon()
    {
        // The shield unequipped, a javelin equipped in the free hand to throw it.
        var sheet = Sigrun(11);
        sheet = sheet with { Inventory = [.. sheet.Inventory.Select(e => e.ItemId switch
        {
            "shield" => e with { Equipped = false },
            "javelin" => e with { Equipped = true },
            _ => e,
        })] };
        var fight = Start(sheet, "ogre", CombatRange.Near, 20, 1, /* attack */ 15);
        var enemy = fight.Enemies[0];
        var javelin = fight.AttacksOf(fight.Player).First(o => o.Id == "javelin-thrown");
        fight.Attack(javelin.Id, enemy.Id);
        Assert.DoesNotContain("Frappes radiantes", Text(fight));
    }

    // ───────────── Smite of Protection ─────────────

    [Fact]
    public void SmiteOfProtection_GivesHalfCover_UntilTheStartOfTheNextTurn()
    {
        var sheet = Sigrun(15);
        Assert.NotNull(Stats(sheet).SmiteOfProtectionSource);
        // The ogre (melee) survives the smitten hit; the goblin (far) carries a shortbow.
        var fight = Fight.Start(Catalog, sheet, [new EnemyGroup("ogre", 1, CombatRange.Melee), new EnemyGroup("goblin-warrior", 1, CombatRange.Far)],
            new ThenTen([20, 1, 1, /* attack */ 15]));
        var ogre = fight.Enemies.First(e => e.Monster!.Id == "ogre");
        var goblin = fight.Enemies.First(e => e.Monster!.Id == "goblin-warrior");

        fight.CastSpell("châtiment divin");
        fight.Attack("longsword", ogre.Id);
        Assert.Contains("Châtiment de protection", Text(fight));
        Assert.True(fight.Player.SmiteOfProtectionActive);

        var shortbow = fight.AttacksOf(goblin).First(o => !o.Melee);
        var covered = fight.BuildAttack(goblin, shortbow, fight.Player, CombatRange.Far);
        Assert.Contains(covered.Modifiers, m => m.Source.French.Contains("Abri partiel", StringComparison.Ordinal) && m.Value == -2);

        // Ends at the start of the Paladin's next turn.
        Private(fight, "PaladinTurnStart", fight.Player);
        Assert.False(fight.Player.SmiteOfProtectionActive);
        var uncovered = fight.BuildAttack(goblin, shortbow, fight.Player, CombatRange.Far);
        Assert.DoesNotContain(uncovered.Modifiers, m => m.Source.French.Contains("Abri partiel", StringComparison.Ordinal));
    }

    // ───────────── Restoring Touch ─────────────

    [Fact]
    public void RestoringTouch_AlsoRemovesAConditionFromThePool_AtLevel14()
    {
        var sheet = Sigrun(14);
        sheet = sheet with { CurrentHitPoints = sheet.CurrentHitPoints - 5 };
        Assert.NotNull(Stats(sheet).RestoringTouchSource);
        var fight = Start(sheet, "goblin-warrior", CombatRange.Far, 20, 1);
        // Not Charmed or Frightened: Sigrun's own auras would refuse those on herself.
        Private(fight, "Inflict", fight.Player, Condition.Blinded, LocalizedText.Invariant("test"));
        int before = fight.LayOnHandsPool;

        fight.UseAbility("lay-on-hands");

        Assert.False(fight.Player.Conditions.Has(Condition.Blinded));
        Assert.Equal(before - 5 - 5, fight.LayOnHandsPool);
        Assert.Contains("Toucher réparateur", Text(fight));
    }

    // ───────────── Fight simulation ─────────────

    [Fact]
    public void FightSimulation_RunsAtLevel15()
    {
        var sheet = Builds.AtLevel(Pregenerated.OfClass("paladin")!, 15, Catalog);
        var fight = Start(sheet, "ogre", 2, CombatRange.Near);
        CombatTactics.AutoResolve(fight);
        Assert.True(fight.IsOver);
    }
}
