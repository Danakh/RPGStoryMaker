using Rpg.Localization;

namespace Rpg.Core.Dice;

/// <summary>Roll two d20 and keep the higher (advantage) or the lower (disadvantage).</summary>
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

    public static LocalizedText Name(this RollMode mode) => mode switch
    {
        RollMode.Advantage => new("Avantage", "Advantage"),
        RollMode.Disadvantage => new("Désavantage", "Disadvantage"),
        _ => new("normal", "normal"),
    };
}
