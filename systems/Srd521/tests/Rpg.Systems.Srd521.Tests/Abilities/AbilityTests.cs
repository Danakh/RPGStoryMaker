using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Tests.Abilities;

public class AbilityTests
{
    [Theory]
    [InlineData(1, -5)]
    [InlineData(3, -4)]
    [InlineData(8, -1)]
    [InlineData(9, -1)]
    [InlineData(10, 0)]
    [InlineData(11, 0)]
    [InlineData(12, 1)]
    [InlineData(15, 2)]
    [InlineData(20, 5)]
    [InlineData(30, 10)]
    public void ModifierFor(int score, int expected)
    {
        Assert.Equal(expected, AbilityScores.ModifierFor(score));
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(4, 2)]
    [InlineData(5, 3)]
    [InlineData(9, 4)]
    [InlineData(13, 5)]
    [InlineData(17, 6)]
    [InlineData(20, 6)]
    public void ProficiencyBonus(int level, int expected)
    {
        Assert.Equal(expected, Proficiency.BonusForLevel(level));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(21)]
    public void ProficiencyBonus_RejectsInvalidLevel(int level)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Proficiency.BonusForLevel(level));
    }

    [Fact]
    public void Add_AppliesIncreases()
    {
        var scores = new AbilityScores(15, 14, 13, 12, 10, 8)
            .Add(new Dictionary<Ability, int> { [Ability.Strength] = 2, [Ability.Charisma] = 1 });

        Assert.Equal(17, scores.Strength);
        Assert.Equal(9, scores.Charisma);
        Assert.Equal(14, scores[Ability.Dexterity]);
    }

    [Theory]
    [InlineData(Skill.Athletics, Ability.Strength)]
    [InlineData(Skill.Stealth, Ability.Dexterity)]
    [InlineData(Skill.Arcana, Ability.Intelligence)]
    [InlineData(Skill.Perception, Ability.Wisdom)]
    [InlineData(Skill.Persuasion, Ability.Charisma)]
    public void SkillAbilities(Skill skill, Ability ability)
    {
        Assert.Equal(ability, Skills.AbilityOf(skill));
    }

    [Fact]
    public void EverySkillHasAnAbilityAndAName()
    {
        foreach (var skill in Skills.All)
        {
            _ = Skills.AbilityOf(skill);
            Assert.False(string.IsNullOrWhiteSpace(RulesText.Name(skill).French));
            Assert.False(string.IsNullOrWhiteSpace(RulesText.Name(skill).English));
        }
        Assert.Equal(18, Skills.All.Count);
    }

    [Theory]
    [InlineData("Discrétion", Skill.Stealth)]
    [InlineData("discretion", Skill.Stealth)]
    [InlineData("STEALTH", Skill.Stealth)]
    [InlineData("intuition", Skill.Insight)]
    [InlineData("Insight", Skill.Insight)]
    [InlineData("Sleight of hand", Skill.SleightOfHand)]
    [InlineData("escamotage", Skill.SleightOfHand)]
    public void TryParseSkill(string text, Skill expected)
    {
        Assert.True(RulesText.TryParseSkill(text, out var skill));
        Assert.Equal(expected, skill);
    }

    [Theory]
    [InlineData("FOR", Ability.Strength)]
    [InlineData("dex", Ability.Dexterity)]
    [InlineData("Str", Ability.Strength)]
    [InlineData("Sagesse", Ability.Wisdom)]
    [InlineData("wis", Ability.Wisdom)]
    [InlineData("charisma", Ability.Charisma)]
    public void TryParseAbility(string text, Ability expected)
    {
        Assert.True(RulesText.TryParseAbility(text, out var ability));
        Assert.Equal(expected, ability);
    }

    [Fact]
    public void TryParse_RejectsUnknown()
    {
        Assert.False(RulesText.TryParseSkill("cuisine", out _));
        Assert.False(RulesText.TryParseAbility("", out _));
    }

    [Theory]
    [InlineData(5, "1,50 m", "5 ft.")]
    [InlineData(30, "9 m", "30 ft.")]
    [InlineData(35, "10,50 m", "35 ft.")]
    [InlineData(120, "36 m", "120 ft.")]
    public void Distance_UsesEachSrdConvention(int feet, string french, string english)
    {
        Assert.Equal(french, RulesText.Distance(feet, Language.French));
        Assert.Equal(english, RulesText.Distance(feet, Language.English));
    }

    [Theory]
    [InlineData(55, "27,5 kg", "55 lb.")]
    [InlineData(1, "0,5 kg", "1 lb.")]
    [InlineData(0.25, "125 g", "0.25 lb.")]
    [InlineData(1.5, "750 g", "1.5 lb.")]
    public void Weight_UsesEachSrdConvention(decimal pounds, string french, string english)
    {
        Assert.Equal(french, RulesText.Weight(pounds, Language.French));
        Assert.Equal(english, RulesText.Weight(pounds, Language.English));
    }

    [Theory]
    [InlineData("les gobelins", "des gobelins")]
    [InlineData("le loup", "du loup")]
    [InlineData("la meunière", "de la meunière")]
    [InlineData("l'ogre", "de l'ogre")]
    [InlineData("Aldric", "d’Aldric")]
    [InlineData("Grisk", "de Grisk")]
    public void Of_ElidesTheFrenchPreposition(string name, string expected) => Assert.Equal(expected, RulesText.Of(name));
}
