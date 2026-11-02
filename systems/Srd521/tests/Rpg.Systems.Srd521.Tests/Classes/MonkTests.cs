using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Classes;

/// <summary>Monk levels 1–5: Martial Arts, Unarmored Defense, Focus Points, Flurry of Blows, Stunning Strike.</summary>
public class MonkTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    /// <summary>Human-free Halfling Monk (Criminal): DEX 17, WIS 14; no armor (AC 15), spear, 5 daggers.</summary>
    internal static CharacterSheet Shen(int level = 1)
    {
        var sheet = new CharacterSheet
        {
            Id = "shen", Name = "Shen", SpeciesId = "halfling", BackgroundId = "criminal", ClassId = "monk",
            BaseAbilityScores = new AbilityScores(Strength: 10, Dexterity: 15, Constitution: 13, Intelligence: 8, Wisdom: 14, Charisma: 12),
            AbilityIncreases = new Dictionary<Ability, int> { [Ability.Dexterity] = 2, [Ability.Constitution] = 1 },
            Choices = new Dictionary<string, IReadOnlyList<string>>
            {
                ["creation.languages"] = ["halfling", "elvish"],
                ["class.monk.skills"] = ["Acrobatics", "Insight"],
                ["class.monk.tool"] = ["flute"],
            },
        };
        sheet = CharacterCreation.ApplyStartingEquipment(sheet, Catalog, "A", "A");
        if (level >= 3)
            sheet = sheet.WithChoice("class.monk.subclass", ["warrior-of-the-open-hand"]);
        if (level >= 4)
            sheet = sheet.WithChoice("class.monk.feat4", ["ability-score-improvement"])
                .WithChoice("class.monk.feat4/feat.abilityScoreImprovement.increases", ["Dexterity", "Wisdom"]);
        return CharacterCreation.WithFullHitPoints(sheet with { Level = level, Experience = Advancement.ExperienceThresholds[level - 1] }, Catalog);
    }

    private static CharacterStats Stats(CharacterSheet sheet)
    {
        var evaluation = CharacterEvaluator.Evaluate(sheet, Catalog);
        Assert.True(evaluation.IsComplete, string.Join(" ", evaluation.Errors.Select(e => e.English).Concat(evaluation.PendingChoices.Select(c => c.ChoiceId))));
        return evaluation.Stats!;
    }

    [Fact]
    public void MartialArts_UnarmoredDefense_AndLevel5()
    {
        var stats = Stats(Shen());
        Assert.Equal(15, stats.ArmorClass.Total); // 10 + DEX 3 + WIS 2
        var unarmed = AttackOptions.ForCharacter(() => stats, Catalog).Single(o => o.Id == AttackOptions.UnarmedStrikeId);
        Assert.Equal("1d6", unarmed.DamageDice!.ToString());
        Assert.Equal(Ability.Dexterity, unarmed.Ability);

        var five = Stats(Shen(5));
        Assert.Equal(5, five.Focus!.Maximum);
        Assert.Equal(2, five.AttacksPerAction);
        Assert.Equal(30 + 10, five.Speed);
    }

    [Fact]
    public void FlurryOfBlows_SpendsFocus_AndStunningStrike_Stuns()
    {
        var fight = Fight.Start(Catalog, Shen(5), [new EnemyGroup("gnoll-warrior", 1, CombatRange.Melee)],
            new ThenTen(20, 1, /* stun ready; attack */ 15, 1, /* Con save */ 2));
        fight.StunningStrike();
        fight.Attack("spear", "gnoll-warrior");
        Assert.True(fight.Enemies[0].Conditions.Has(Rpg.Systems.Srd521.Conditions.Condition.Stunned));
        int focus = fight.RemainingFocus;
        fight.FlurryOfBlows("gnoll-warrior");
        Assert.Equal(focus - 1, fight.RemainingFocus);
        Assert.Equal(2, fight.Log.Count(e => e.Text.French.Contains("(Déluge de coups)")));
    }
}
