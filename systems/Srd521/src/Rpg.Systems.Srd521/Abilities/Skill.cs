namespace Rpg.Systems.Srd521.Abilities;

public enum Skill
{
    Acrobatics,
    AnimalHandling,
    Arcana,
    Athletics,
    Deception,
    History,
    Insight,
    Intimidation,
    Investigation,
    Medicine,
    Nature,
    Perception,
    Performance,
    Persuasion,
    Religion,
    SleightOfHand,
    Stealth,
    Survival,
}

public static class Skills
{
    public static IReadOnlyList<Skill> All { get; } = Enum.GetValues<Skill>();

    public static Ability AbilityOf(Skill skill) => skill switch
    {
        Skill.Athletics => Ability.Strength,
        Skill.Acrobatics or Skill.SleightOfHand or Skill.Stealth => Ability.Dexterity,
        Skill.Arcana or Skill.History or Skill.Investigation or Skill.Nature or Skill.Religion => Ability.Intelligence,
        Skill.AnimalHandling or Skill.Insight or Skill.Medicine or Skill.Perception or Skill.Survival => Ability.Wisdom,
        Skill.Deception or Skill.Intimidation or Skill.Performance or Skill.Persuasion => Ability.Charisma,
        _ => throw new ArgumentOutOfRangeException(nameof(skill)),
    };
}
