using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Classes;

/// <summary>Barbarian levels 1–5: Rage, Unarmored Defense, Danger Sense, Reckless Attack, Frenzy, Extra Attack, Fast Movement.</summary>
public class BarbarianTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    /// <summary>Dwarf Barbarian (Soldier): STR 17, DEX 13, CON 15; no armor (AC 13), greataxe, 4 handaxes.</summary>
    internal static CharacterSheet Korga()
    {
        var sheet = new CharacterSheet
        {
            Id = "korga",
            Name = "Korga",
            SpeciesId = "dwarf",
            BackgroundId = "soldier",
            ClassId = "barbarian",
            BaseAbilityScores = new AbilityScores(Strength: 15, Dexterity: 13, Constitution: 14, Intelligence: 8, Wisdom: 12, Charisma: 10),
            AbilityIncreases = new Dictionary<Ability, int> { [Ability.Strength] = 2, [Ability.Constitution] = 1 },
            Choices = new Dictionary<string, IReadOnlyList<string>>
            {
                ["creation.languages"] = ["dwarvish", "giant"],
                ["background.soldier.gamingSet"] = ["dice-set"],
                ["class.barbarian.skills"] = ["Perception", "Survival"],
                ["class.barbarian.weaponMastery"] = ["greataxe", "handaxe"],
            },
        };
        return CharacterCreation.WithFullHitPoints(CharacterCreation.ApplyStartingEquipment(sheet, Catalog, "A", "A"), Catalog);
    }

    /// <summary>Korga at level <paramref name="level"/> (3+: Berserker; 4+: Ability Score Improvement STR +2, longsword mastery).</summary>
    internal static CharacterSheet Korga(int level)
    {
        var sheet = Korga();
        if (level >= 3)
            sheet = sheet.WithChoice("class.barbarian.subclass", ["path-of-the-berserker"]).WithChoice("class.barbarian.primalKnowledge", ["AnimalHandling"]);
        if (level >= 4)
            sheet = sheet.WithChoice("class.barbarian.feat4", ["ability-score-improvement"])
                .WithChoice("class.barbarian.feat4/feat.abilityScoreImprovement.increases", ["Strength", "Strength"])
                .WithChoice("class.barbarian.weaponMastery4", ["longsword"]);
        return CharacterCreation.WithFullHitPoints(sheet with { Level = level, Experience = Advancement.ExperienceThresholds[level - 1] }, Catalog);
    }

    private static CharacterStats Stats(CharacterSheet sheet)
    {
        var evaluation = CharacterEvaluator.Evaluate(sheet, Catalog);
        Assert.True(evaluation.IsComplete, string.Join(" ", evaluation.Errors.Select(e => e.English).Concat(evaluation.PendingChoices.Select(c => c.ChoiceId))));
        return evaluation.Stats!;
    }

    private static Fight Start(CharacterSheet sheet, string monster, CombatRange range, params int[] dice) =>
        Fight.Start(Catalog, sheet, [new EnemyGroup(monster, 1, range)], new ThenTen(dice));

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    [Fact]
    public void Level1_HasUnarmoredDefense_Rages_AndMeleeMasteries()
    {
        var stats = Stats(Korga());
        Assert.Equal(13, stats.ArmorClass.Total); // 10 + DEX 1 + CON 2
        Assert.Contains(stats.ArmorClass.Parts, p => p.Source.French == "Défense sans armure");
        Assert.Equal(12 + 2 + 1, stats.MaxHitPoints); // d12 + CON + Dwarven Toughness
        Assert.Equal(2, stats.Rage!.Maximum);
        Assert.Equal(2, stats.RageDamage);

        // Weapon Mastery: melee weapons only.
        var pending = CharacterEvaluator.Evaluate(Korga() with { Choices = Korga().Choices.Where(c => c.Key != "class.barbarian.weaponMastery").ToDictionary() }, Catalog)
            .PendingChoices.Single();
        Assert.Contains(pending.Options, o => o.Id == "greataxe");
        Assert.DoesNotContain(pending.Options, o => o.Id is "longbow" or "javelin-thrown" or "light-crossbow");
    }

    [Fact]
    public void Rage_GivesResistance_RageDamage_AndEndsWithoutAttacking()
    {
        // Korga first; greataxe 15 + 5 hits; 1d12 [6] + 3 + 2 Rage. The goblin: scimitar 15 + 4 hits AC 13, 1d6 [6] + 2 = 8, halved.
        var fight = Start(Korga(), "gnoll-warrior", CombatRange.Melee, 20, 1, /* attack */ 15, /* greataxe, Savage Attacker */ 6, 1,
            /* gnoll: bite */ 15, 6, 6);
        Assert.Null(fight.CanRage());
        fight.Rage();
        Assert.True(fight.Player.Raging);
        Assert.NotNull(fight.CanRage());
        fight.Attack("greataxe", "gnoll-warrior");
        Assert.Contains("+3 +2 Rage = 11", Text(fight));

        fight.EndTurn();
        Assert.Contains("(résistance (perforants)", Text(fight));
        Assert.True(fight.Player.Raging);
        // A turn without attack nor extension: the Rage ends.
        fight.Dodge();
        fight.EndTurn();
        Assert.Contains("La Rage de Korga prend fin (ni attaque ni prolongation à ce tour).", Text(fight));
        Assert.False(fight.Player.Raging);
        Assert.Equal(1, fight.ResultingSheet.ExpendedUses[CharacterStats.RageId]);
    }

    [Fact]
    public void RecklessAttack_GivesAdvantage_ToBothSides()
    {
        var korga = Korga(2);
        Assert.Contains(Stats(korga).BuildTest(D20TestSpec.Save(Ability.Dexterity)).AdvantageSources, s => s.Source.French == "Sens du danger");

        var fight = Start(korga, "gnoll-warrior", CombatRange.Melee, 20, 1, /* attack with Advantage */ 2, 18, 6, 6, /* gnoll with Advantage */ 3, 2);
        fight.RecklessAttack();
        fight.Attack("greataxe", "gnoll-warrior");
        Assert.Contains("[Avantage : Témérité]", Text(fight));
        Assert.NotNull(fight.CanRecklessAttack());
        fight.EndTurn();
        Assert.Contains("[Avantage : cible téméraire]", Text(fight));
    }

    [Fact]
    public void Frenzy_AddsRageDamageD6_ToTheFirstRecklessHitWhileRaging()
    {
        var fight = Start(Korga(3), "gnoll-warrior", CombatRange.Melee, 20, 1, /* attack */ 2, 18, /* greataxe x2 */ 1, 1, /* Frenzy 2d6 */ 1, 1);
        fight.Rage();
        fight.RecklessAttack();
        fight.Attack("greataxe", "gnoll-warrior");
        Assert.Contains("+ Frénésie 2d6 [1, 1]", Text(fight));
        Assert.Equal(27 - (1 + 3 + 2 + 2), fight.Enemies[0].HitPoints);
    }

    [Fact]
    public void Level5_AttacksTwice_AndMovesFaster()
    {
        var stats = Stats(Korga(5));
        Assert.Equal(2, stats.AttacksPerAction);
        Assert.Equal(40, stats.Speed);
        Assert.Equal(19, stats.Abilities.Strength);
        Assert.Equal(3, stats.Rage!.Maximum);

        var fight = Fight.Start(Catalog, Korga(5), [new EnemyGroup("gnoll-warrior", 1, CombatRange.Melee)], new ScriptedRandomSource([20, 1, 2, 2]));
        fight.Attack("greataxe", "gnoll-warrior");
        Assert.Equal(1, fight.Player.AttacksLeft);
    }

    [Fact]
    public void ARagingBarbarian_CannotCastSpells()
    {
        var korga = Korga() with
        {
            BackgroundId = "acolyte",
            AbilityIncreases = new Dictionary<Ability, int> { [Ability.Intelligence] = 1, [Ability.Wisdom] = 1, [Ability.Charisma] = 1 },
            Choices = new Dictionary<string, IReadOnlyList<string>>(Korga().Choices.Where(c => c.Key != "background.soldier.gamingSet"))
            {
                ["feat.magicInitiateCleric.ability"] = ["Wisdom"],
                ["feat.magicInitiateCleric.cantrips"] = ["guidance", "sacred-flame"],
                ["feat.magicInitiateCleric.spell"] = ["cure-wounds"],
            },
        };
        var fight = Start(korga, "gnoll-warrior", CombatRange.Near, 20, 1);
        fight.Rage();
        Assert.Equal("Impossible de lancer un sort en Rage.", fight.CanCast("sacred-flame", "gnoll-warrior")!.French);
    }
}
