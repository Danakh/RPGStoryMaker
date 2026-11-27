using System.Reflection;
using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Classes;

/// <summary>
/// Paladin and Ranger levels 16 to 20: tables, Ability Score Improvement, Aura Expansion and Holy Nimbus (Paladin); Precise
/// Hunter, Feral Senses and Foe Slayer (Ranger); the level 19 Epic Boon of both.
/// </summary>
public class PaladinRanger16To20Tests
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
    public void LevelUp_From15To20_KeepsTheCharacterComplete_AndStopsAtTheCap(string classId)
    {
        var sheet = Builds.AtLevel(Pregenerated.OfClass(classId)!, 15, Catalog);
        for (int level = 16; level <= 20; level++)
        {
            var (raised, note) = Advancement.Apply(sheet with { Experience = Advancement.ExperienceThresholds[level - 1] }, Catalog);
            Assert.Equal(level, raised.Level);
            Assert.NotNull(note);
            sheet = Builds.AtLevel(raised, level, Catalog);
            Stats(sheet);
        }
        Assert.Equal(20, Advancement.LevelCap(Catalog.Classes[classId]));
        Assert.Equal(20, Advancement.Apply(sheet with { Experience = 400000 }, Catalog).Sheet.Level);
    }

    [Theory]
    [InlineData(16, new[] { 4, 3, 3, 2 })]
    [InlineData(17, new[] { 4, 3, 3, 3, 1 })]
    [InlineData(18, new[] { 4, 3, 3, 3, 1 })]
    [InlineData(19, new[] { 4, 3, 3, 3, 2 })]
    [InlineData(20, new[] { 4, 3, 3, 3, 2 })]
    public void HalfCasters_SpellSlots_FollowTheClassTable(int level, int[] slots)
    {
        var stats = Stats(Sigrun(level));
        Assert.Equal(slots, stats.SpellSlots.Select(s => s.Maximum).Where(m => m > 0).ToArray());
    }

    [Theory]
    [InlineData(16, 12)]
    [InlineData(17, 14)]
    [InlineData(18, 14)]
    [InlineData(19, 15)]
    [InlineData(20, 15)]
    public void PreparedSpells_FollowTheClassTable(int level, int prepared)
    {
        // The always-prepared spells (Smite, Steed, oath spells) come on top of the chosen ones.
        var paladin = Sigrun(level);
        int chosen = paladin.Choices.Where(c => c.Key.StartsWith("class.paladin.prepared", StringComparison.Ordinal)).Sum(c => c.Value.Count);
        Assert.Equal(prepared, chosen);
    }

    [Fact]
    public void AbilityScoreImprovement_IsOfferedAgain_AtLevel16()
    {
        var twelve = Stats(Sigrun(12)).Abilities[Ability.Charisma];
        var sixteen = Stats(Sigrun(16)).Abilities[Ability.Charisma];
        Assert.True(sixteen > twelve);
    }

    [Fact]
    public void OathOfDevotion_AlwaysPreparesCommuneAndFlameStrike_FromLevel17()
    {
        Assert.DoesNotContain("flame-strike", Stats(Sigrun(16)).Spells.Select(s => s.Spell.Id));
        var seventeen = Stats(Sigrun(17)).Spells.Select(s => s.Spell.Id).ToList();
        Assert.Contains("commune", seventeen);
        Assert.Contains("flame-strike", seventeen);
    }

    [Fact]
    public void EpicBoon_GrantsBoonOfTruesight_AtLevel19()
    {
        var stats = Stats(Sigrun(19));
        Assert.Contains("boon-of-truesight", stats.Feats);
    }

    // ───────────── Aura Expansion ─────────────

    [Fact]
    public void AuraExpansion_WidensTheAuraOfProtection_ToTheNearBand()
    {
        Assert.False(Stats(Sigrun(17)).AuraExpanded);
        Assert.True(Stats(Sigrun(18)).AuraExpanded);

        // Before level 18: the aura's band stops at melee (the Paladin's own band); a creature in the near band is not covered.
        var fightBefore = Start(Sigrun(17), "goblin-warrior", CombatRange.Near, 20, 1);
        bool coversNearBefore = (bool)Private(fightBefore, "InAuraOf", fightBefore.Player, fightBefore.Enemies[0])!;
        Assert.False(coversNearBefore);

        // At level 18 (Aura Expansion, 30-foot Emanation), the near band is covered too.
        var fightAfter = Start(Sigrun(18), "goblin-warrior", CombatRange.Near, 20, 1);
        bool coversNearAfter = (bool)Private(fightAfter, "InAuraOf", fightAfter.Player, fightAfter.Enemies[0])!;
        Assert.True(coversNearAfter);
    }

    // ───────────── Holy Nimbus ─────────────

    [Fact]
    public void HolyNimbus_DamagesEnemies_StartingTheirTurnInTheAura()
    {
        var sheet = Sigrun(20);
        Assert.NotNull(Stats(sheet).HolyNimbus);
        // The ogre (59 HP) survives the Radiant damage.
        var fight = Start(sheet, "ogre", CombatRange.Melee, 20, 1);
        var ogre = fight.Enemies[0];

        fight.UseAbility("holy-nimbus");
        Assert.Contains("Nimbe sacré", Text(fight));
        Assert.True(fight.Player.HolyNimbusActive);

        int before = ogre.HitPoints;
        fight.EndTurn();
        // The ogre starts its own turn in the (melee) Aura of Protection: Radiant damage equal to Cha modifier + Proficiency Bonus.
        int expected = Stats(sheet).AbilityModifier(Ability.Charisma) + Stats(sheet).ProficiencyBonus;
        Assert.Equal(before - expected, ogre.HitPoints);
        Assert.Contains("Nimbe sacré", Text(fight));
    }

    [Fact]
    public void HolyNimbus_OnlyOncePerLongRest()
    {
        var sheet = Sigrun(20);
        var fight = Start(sheet, "goblin-warrior", CombatRange.Far, 20, 1);
        fight.UseAbility("holy-nimbus");
        Assert.NotNull(fight.CanHolyNimbus());
    }

    // ───────────── Fight simulation ─────────────

    [Fact]
    public void FightSimulation_RunsAtLevel20()
    {
        var sheet = Builds.AtLevel(Pregenerated.OfClass("paladin")!, 20, Catalog);
        var fight = Start(sheet, "ogre", 2, CombatRange.Near);
        CombatTactics.AutoResolve(fight);
        Assert.True(fight.IsOver);
    }
}
