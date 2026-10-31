namespace Rpg.Systems.Srd521.Conditions;

/// <summary>SRD 5.2 conditions. Exhaustion is tracked separately as a level (see <see cref="ConditionState"/>).</summary>
public enum Condition
{
    Blinded,
    Charmed,
    Deafened,
    Frightened,
    Grappled,
    Incapacitated,
    Invisible,
    Paralyzed,
    Petrified,
    Poisoned,
    Prone,
    Restrained,
    Stunned,
    Unconscious,
}

/// <summary>Conditions currently affecting a creature.</summary>
public sealed record ConditionState
{
    public const int MaxExhaustion = 6;

    public static ConditionState None { get; } = new();

    public IReadOnlySet<Condition> Active { get; init; } = new HashSet<Condition>();

    /// <summary>0 (none) to 6 (death).</summary>
    public int ExhaustionLevel { get; init; }

    public bool Has(Condition condition) => Active.Contains(condition);

    public ConditionState With(Condition condition) =>
        this with { Active = new HashSet<Condition>(Active) { condition } };

    public ConditionState Without(Condition condition)
    {
        var active = new HashSet<Condition>(Active);
        active.Remove(condition);
        return this with { Active = active };
    }

    public ConditionState WithExhaustion(int level) =>
        this with { ExhaustionLevel = Math.Clamp(level, 0, MaxExhaustion) };
}
