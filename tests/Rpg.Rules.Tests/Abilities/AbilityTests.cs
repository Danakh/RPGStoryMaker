using Rpg.Rules.Abilities;
using Rpg.Rules.Text;

namespace Rpg.Rules.Tests.Abilities;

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
            Assert.False(string.IsNullOrWhiteSpace(RulesText.Name(skill)));
        }
        Assert.Equal(18, Skills.All.Count);
    }

    [Theory]
    [InlineData("Discrétion", Skill.Stealth)]
    [InlineData("discretion", Skill.Stealth)]
    [InlineData("STEALTH", Skill.Stealth)]
    [InlineData("perspicacité", Skill.Insight)]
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
    [InlineData(5, "1,5 m")]
    [InlineData(30, "9 m")]
    [InlineData(35, "10,5 m")]
    public void Distance_UsesFrenchConvention(int feet, string expected)
    {
        Assert.Equal(expected, RulesText.Distance(feet));
    }
}
