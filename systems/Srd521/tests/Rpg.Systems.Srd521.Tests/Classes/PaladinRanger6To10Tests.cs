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

/// <summary>Paladin and Ranger levels 6 to 10: tables, auras, Abjure Foes, Roving, Defensive Tactics, Tireless, Extra Attack.</summary>
public class PaladinRanger6To10Tests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static CharacterSheet Sigrun(int level) => Builds.AtLevel(Pregenerated.OfClass("paladin")!, level, Catalog);

    private static CharacterSheet Lyra(int level, string tactics = "multiattack-defense") =>
        Builds.AtLevel(Pregenerated.OfClass("ranger")!, level, Catalog);

    private static CharacterStats Stats(CharacterSheet sheet)
    {
        var evaluation = CharacterEvaluator.Evaluate(sheet, Catalog);
        Assert.True(evaluation.IsComplete, string.Join(" ", evaluation.Errors.Select(e => e.English).Concat(evaluation.PendingChoices.Select(c => c.ChoiceId))));
        return evaluation.Stats!;
    }

    private static Fight Start(CharacterSheet sheet, string monster, int count, CombatRange range, params int[] dice) =>
        Fight.Start(Catalog, sheet, [new EnemyGroup(monster, count, range)], new ThenTen(dice));

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    private static object? Private(Fight fight, string name, params object?[] args) =>
        typeof(Fight).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(fight, args);

    // ───────────── Tables ─────────────

    [Theory]
    [InlineData(6, new[] { 4, 2 })]
    [InlineData(7, new[] { 4, 3 })]
    [InlineData(9, new[] { 4, 3, 2 })]
    [InlineData(10, new[] { 4, 3, 2 })]
    public void HalfCasters_SpellSlots_FollowTheClassTable(int level, int[] slots)
    {
        foreach (var sheet in new[] { Sigrun(level), Lyra(level) })
        {
            var stats = Stats(sheet);
            Assert.Equal(slots, stats.SpellSlots.Select(s => s.Maximum).Where(m => m > 0).ToArray());
        }
    }

    [Theory]
    [InlineData(6, 6)]
    [InlineData(7, 7)]
    [InlineData(8, 7)]
    [InlineData(9, 9)]
    [InlineData(10, 9)]
    public void PreparedSpells_FollowTheClassTable(int level, int prepared)
    {
        // The always-prepared spells (Smite, Steed, Hunter's Mark, oath spells) come on top of the chosen ones.
        var paladin = Sigrun(level);
        int chosen = paladin.Choices.Where(c => c.Key.StartsWith("class.paladin.prepared", StringComparison.Ordinal) || c.Key == "class.paladin.prepared")
            .Sum(c => c.Value.Count);
        Assert.Equal(prepared, chosen);
        var ranger = Lyra(level);
        Assert.Equal(prepared, ranger.Choices.Where(c => c.Key.StartsWith("class.ranger.prepared", StringComparison.Ordinal)).Sum(c => c.Value.Count));
    }

    [Fact]
    public void OathOfDevotion_AlwaysPreparesBeaconOfHopeAndDispelMagic_FromLevel9()
    {
        Assert.DoesNotContain("beacon-of-hope", Stats(Sigrun(8)).Spells.Select(s => s.Spell.Id));
        var nine = Stats(Sigrun(9)).Spells.Select(s => s.Spell.Id).ToList();
        Assert.Contains("beacon-of-hope", nine);
        Assert.Contains("dispel-magic", nine);
    }

    [Fact]
    public void FavoredEnemy_GivesFourFreeHuntersMarks_AtLevel9()
    {
        Assert.Equal(3, Stats(Lyra(8)).FreeCasts.First(f => f.Id.Contains("hunters-mark", StringComparison.Ordinal)).Maximum);
        Assert.Equal(4, Stats(Lyra(9)).FreeCasts.First(f => f.Id.Contains("hunters-mark", StringComparison.Ordinal)).Maximum);
    }

    // ───────────── Paladin ─────────────

    [Fact]
    public void AuraOfProtection_AddsTheCharismaModifier_ToSavingThrows()
    {
        var stats = Stats(Sigrun(6));
        Assert.Equal(Math.Max(1, stats.AbilityModifier(Ability.Charisma)), stats.AuraOfProtectionBonus);
        Assert.Equal(0, Stats(Sigrun(5)).AuraOfProtectionBonus);
        var fight = Start(Sigrun(6), "goblin-warrior", 1, CombatRange.Melee, 20, 1);
        var result = (D20TestResult)Private(fight, "RollSave", fight.Player, Ability.Wisdom, 15, null, RollMode.Normal, false, null)!;
        Assert.Contains(result.Setup.Modifiers, m => m.Source.French == "Aura de protection" && m.Value == stats.AuraOfProtectionBonus);
        var without = Start(Sigrun(5), "goblin-warrior", 1, CombatRange.Melee, 20, 1);
        var plain = (D20TestResult)Private(without, "RollSave", without.Player, Ability.Wisdom, 15, null, RollMode.Normal, false, null)!;
        Assert.DoesNotContain(plain.Setup.Modifiers, m => m.Source.French == "Aura de protection");
    }

    [Fact]
    public void AuraOfProtection_IsInactive_WhileIncapacitated()
    {
        var sheet = Sigrun(6) with { ActiveConditions = [Condition.Incapacitated] };
        var fight = Start(sheet, "goblin-warrior", 1, CombatRange.Melee, 20, 1);
        var result = (D20TestResult)Private(fight, "RollSave", fight.Player, Ability.Wisdom, 15, null, RollMode.Normal, false, null)!;
        Assert.DoesNotContain(result.Setup.Modifiers, m => m.Source.French == "Aura de protection");
    }

    [Theory]
    [InlineData(6, false, false)]
    [InlineData(7, true, false)]
    [InlineData(10, true, true)]
    public void AuraOfDevotionAndCourage_GiveImmunityToCharmedAndFrightened(int level, bool charmImmune, bool fearImmune)
    {
        var fight = Start(Sigrun(level), "goblin-warrior", 1, CombatRange.Melee, 20, 1);
        Private(fight, "Inflict", fight.Player, Condition.Charmed, LocalizedText.Invariant("test"));
        Private(fight, "Inflict", fight.Player, Condition.Frightened, LocalizedText.Invariant("test"));
        Assert.Equal(!charmImmune, fight.Player.Conditions.Has(Condition.Charmed));
        Assert.Equal(!fearImmune, fight.Player.Conditions.Has(Condition.Frightened));
    }

    [Fact]
    public void AbjureFoes_FrightensEnemies_UntilTheyTakeDamage()
    {
        var sheet = Sigrun(9);
        var stats = Stats(sheet);
        Assert.Contains("abjureFoes", stats.ChannelDivinityEffects);
        var fight = Start(sheet, "goblin-warrior", 3, CombatRange.Near, 20, 1, 1, 1);
        Assert.Null(fight.CanAbjureFoes());
        fight.UseAbility("abjure-foes");
        int count = Math.Max(1, stats.AbilityModifier(Ability.Charisma));
        Assert.Equal(Math.Min(3, count), fight.Enemies.Count(e => e.Conditions.Has(Condition.Frightened)));
        Assert.Equal(1, fight.RemainingChannelDivinity);
        Assert.NotNull(fight.CanAbjureFoes()); // the Magic action is spent
        var scared = fight.Enemies.First(e => e.Conditions.Has(Condition.Frightened));
        Private(fight, "OnDamaged", fight.Player, scared, 3);
        Assert.False(scared.Conditions.Has(Condition.Frightened));
        Assert.Contains("n’est plus Effrayé", Text(fight));
    }

    // ───────────── Ranger ─────────────

    [Fact]
    public void Roving_AddsTenFeet_AndClimbAndSwimSpeeds()
    {
        var five = Stats(Lyra(5));
        var six = Stats(Lyra(6));
        Assert.Equal(five.Speed + 10, six.Speed);
        Assert.Equal(six.Speed, six.ClimbSpeed);
        Assert.Equal(six.Speed, six.SwimSpeed);
        Assert.Equal(0, five.ClimbSpeed);
    }

    [Fact]
    public void Expertise_AtLevel9_AddsTwoSkills()
    {
        var eight = Stats(Lyra(8));
        var nine = Stats(Lyra(9));
        Assert.Equal(eight.Expertise.Count + 2, nine.Expertise.Count);
    }

    [Fact]
    public void MultiattackDefense_GivesDisadvantage_OnTheOtherAttacksOfACreatureThatHit()
    {
        var sheet = Lyra(7);
        Assert.NotNull(Stats(sheet).MultiattackDefenseSource);
        // The bear acts first: its Bite hits (natural 20), its Claw then has Disadvantage.
        var fight = Start(sheet, "brown-bear", 1, CombatRange.Melee, 1, 1, 20, 20, 1, 1, 10, 10);
        var text = Text(fight);
        Assert.Contains("Défense contre les attaques multiples", text, StringComparison.Ordinal);
        Assert.True(text.Split("Défense contre les attaques multiples").Length >= 3, text);
    }

    [Fact]
    public void EscapeTheHorde_GivesDisadvantage_ToOpportunityAttacks()
    {
        var choices = new Dictionary<string, IReadOnlyList<string>>(Lyra(7).Choices) { ["class.ranger.defensiveTactics"] = ["escape-the-horde"] };
        var sheet = Lyra(7) with { Choices = choices };
        Assert.NotNull(Stats(sheet).EscapeTheHordeSource);
        Assert.Null(Stats(sheet).MultiattackDefenseSource);
        var fight = Start(sheet, "gnoll-warrior", 1, CombatRange.Melee, 20, 1, 1, 1, 1);
        fight.Retreat();
        Assert.Contains("Cauchemar de la horde", Text(fight));
    }

    [Fact]
    public void Tireless_GivesTemporaryHitPoints_AndTheShortRestLowersExhaustion()
    {
        var sheet = Lyra(10);
        var stats = Stats(sheet);
        Assert.Equal(Math.Max(1, stats.AbilityModifier(Ability.Wisdom)), stats.Tireless!.Maximum);
        var fight = Start(sheet, "goblin-warrior", 1, CombatRange.Far, 20, 1, 5);
        fight.UseAbility("tireless");
        Assert.Equal(Math.Max(1, 5 + stats.AbilityModifier(Ability.Wisdom)), fight.Player.TemporaryHitPoints);
        Assert.Equal(stats.Tireless.Maximum - 1, fight.Stats().RemainingUses(fight.Stats().Tireless!));
        Assert.NotNull(fight.CanUseAbility("tireless"));

        var tired = sheet with { ExhaustionLevel = 2 };
        var rested = Rests.ShortRest(Stats(tired), new ThenTen());
        Assert.Equal(1, rested.Sheet.ExhaustionLevel);
        var plain = Rests.ShortRest(Stats(Lyra(9) with { ExhaustionLevel = 2 }), new ThenTen());
        Assert.Equal(2, plain.Sheet.ExhaustionLevel);
    }

    // ───────────── Extra Attack ─────────────

    [Theory]
    [InlineData("paladin")]
    [InlineData("ranger")]
    public void ExtraAttack_TwoAttacksPerAttackAction_AndTheAutomaticTurnUsesBoth(string classId)
    {
        var sheet = Builds.AtLevel(Pregenerated.OfClass(classId)!, 10, Catalog);
        Assert.Equal(2, Stats(sheet).AttacksPerAction);
        var fight = Start(sheet, "ogre", 1, CombatRange.Melee, 20, 1);
        CombatTactics.PlayPlayerTurn(fight);
        var attacks = fight.Log.Count(e => e.Text.French.StartsWith(fight.Player.Name.French + " → ", StringComparison.Ordinal) && e.Text.French.Contains(" contre CA ", StringComparison.Ordinal));
        Assert.True(attacks >= 2, Text(fight));
    }

    [Fact]
    public void FightSimulation_RunsForBothClassesAtLevel10()
    {
        foreach (var classId in new[] { "paladin", "ranger" })
        {
            var sheet = Builds.AtLevel(Pregenerated.OfClass(classId)!, 10, Catalog);
            var fight = Start(sheet, "ogre", 2, CombatRange.Near);
            CombatTactics.AutoResolve(fight);
            Assert.True(fight.IsOver);
        }
    }
}
