namespace Rpg.Rules.Dice;

/// <summary>Advantage / disadvantage on a d20 test: roll two d20 and keep the higher / lower.</summary>
public enum RollMode
{
    Normal,
    Advantage,
    Disadvantage,
}

public static class RollModes
{
    /// <summary>Accepts English and French names and their short forms (adv, dis, avantage, desavantage…).</summary>
    public static bool TryParse(string? text, out RollMode mode)
    {
        mode = RollMode.Normal;
        switch (text?.Trim().ToLowerInvariant())
        {
            case null or "" or "normal" or "n":
                return true;
            case "advantage" or "adv" or "avantage" or "a":
                mode = RollMode.Advantage;
                return true;
            case "disadvantage" or "dis" or "desavantage" or "désavantage" or "d":
                mode = RollMode.Disadvantage;
                return true;
            default:
                return false;
        }
    }

    public static string ToFrench(this RollMode mode) => mode switch
    {
        RollMode.Advantage => "avantage",
        RollMode.Disadvantage => "désavantage",
        _ => "normal",
    };
}
