namespace Rpg.Rules.Abilities;

public enum Ability
{
    Strength,
    Dexterity,
    Constitution,
    Intelligence,
    Wisdom,
    Charisma,
}

/// <summary>The six ability scores of a creature.</summary>
public sealed record AbilityScores(int Strength, int Dexterity, int Constitution, int Intelligence, int Wisdom, int Charisma)
{
    public const int Minimum = 1;
    public const int Maximum = 30;
    /// <summary>Cap for player characters outside of exceptional effects.</summary>
    public const int CharacterMaximum = 20;

    public static IReadOnlyList<Ability> All { get; } = Enum.GetValues<Ability>();

    public int this[Ability ability] => ability switch
    {
        Ability.Strength => Strength,
        Ability.Dexterity => Dexterity,
        Ability.Constitution => Constitution,
        Ability.Intelligence => Intelligence,
        Ability.Wisdom => Wisdom,
        Ability.Charisma => Charisma,
        _ => throw new ArgumentOutOfRangeException(nameof(ability)),
    };

    public int Modifier(Ability ability) => ModifierFor(this[ability]);

    /// <summary>(score - 10) / 2 rounded down.</summary>
    public static int ModifierFor(int score) => (int)Math.Floor((score - 10) / 2.0);

    public AbilityScores With(Ability ability, int value) => ability switch
    {
        Ability.Strength => this with { Strength = value },
        Ability.Dexterity => this with { Dexterity = value },
        Ability.Constitution => this with { Constitution = value },
        Ability.Intelligence => this with { Intelligence = value },
        Ability.Wisdom => this with { Wisdom = value },
        Ability.Charisma => this with { Charisma = value },
        _ => throw new ArgumentOutOfRangeException(nameof(ability)),
    };

    public AbilityScores Add(IReadOnlyDictionary<Ability, int> increases) =>
        increases.Aggregate(this, (scores, kv) => scores.With(kv.Key, scores[kv.Key] + kv.Value));

    public static AbilityScores FromDictionary(IReadOnlyDictionary<Ability, int> values) => new(
        values[Ability.Strength], values[Ability.Dexterity], values[Ability.Constitution],
        values[Ability.Intelligence], values[Ability.Wisdom], values[Ability.Charisma]);
}

public static class Proficiency
{
    /// <summary>+2 at levels 1–4, +3 at 5–8, … +6 at 17–20.</summary>
    public static int BonusForLevel(int level)
    {
        if (level is < 1 or > 20)
            throw new ArgumentOutOfRangeException(nameof(level), "Le niveau doit être compris entre 1 et 20.");
        return 2 + (level - 1) / 4;
    }
}
