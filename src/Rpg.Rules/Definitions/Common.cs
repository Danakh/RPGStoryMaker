using System.Globalization;
using System.Text.RegularExpressions;

namespace Rpg.Rules.Definitions;

public enum DamageType
{
    Acid,
    Bludgeoning,
    Cold,
    Fire,
    Force,
    Lightning,
    Necrotic,
    Piercing,
    Poison,
    Psychic,
    Radiant,
    Slashing,
    Thunder,
}

public enum Size
{
    Tiny,
    Small,
    Medium,
    Large,
    Huge,
    Gargantuan,
}

/// <summary>An amount of coins, stored in copper pieces (1 pp = 10 gp = 100 sp = 1000 cp; 1 ep = 50 cp).</summary>
public readonly partial record struct Money(long CopperPieces) : IComparable<Money>
{
    public static Money Zero => new(0);

    public static Money Cp(long amount) => new(amount);
    public static Money Sp(long amount) => new(amount * 10);
    public static Money Ep(long amount) => new(amount * 50);
    public static Money Gp(long amount) => new(amount * 100);
    public static Money Pp(long amount) => new(amount * 1000);

    public static Money operator +(Money a, Money b) => new(a.CopperPieces + b.CopperPieces);
    public static Money operator -(Money a, Money b) => new(a.CopperPieces - b.CopperPieces);
    public static Money operator *(Money a, int factor) => new(a.CopperPieces * factor);
    public static bool operator <(Money a, Money b) => a.CopperPieces < b.CopperPieces;
    public static bool operator >(Money a, Money b) => a.CopperPieces > b.CopperPieces;
    public static bool operator <=(Money a, Money b) => a.CopperPieces <= b.CopperPieces;
    public static bool operator >=(Money a, Money b) => a.CopperPieces >= b.CopperPieces;

    public int CompareTo(Money other) => CopperPieces.CompareTo(other.CopperPieces);

    /// <summary>Parses "15 gp", "5 sp", "2 cp" (also French "po", "pa", "pc", "pe", "pp").</summary>
    public static Money Parse(string text)
    {
        var match = MoneyPattern().Match(text.Trim().ToLowerInvariant());
        if (!match.Success)
            throw new FormatException($"Montant invalide : « {text} ».");
        long amount = long.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        return match.Groups[2].Value switch
        {
            "cp" or "pc" => Cp(amount),
            "sp" or "pa" => Sp(amount),
            "ep" or "pe" => Ep(amount),
            "gp" or "po" => Gp(amount),
            "pp" => Pp(amount),
            _ => throw new FormatException($"Monnaie inconnue : « {text} »."),
        };
    }

    /// <summary>French display using the largest exact units, e.g. "12 po 5 pa".</summary>
    public override string ToString()
    {
        if (CopperPieces == 0)
            return "0 po";
        var parts = new List<string>();
        long rest = Math.Abs(CopperPieces);
        foreach (var (value, unit) in new[] { (100L, "po"), (10L, "pa"), (1L, "pc") })
        {
            if (rest >= value)
            {
                parts.Add($"{rest / value} {unit}");
                rest %= value;
            }
        }
        return (CopperPieces < 0 ? "-" : "") + string.Join(' ', parts);
    }

    [GeneratedRegex(@"^(\d+)\s*([a-z]{2})$")]
    private static partial Regex MoneyPattern();
}
