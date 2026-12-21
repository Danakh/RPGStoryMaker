using Rpg.Localization;
using Rpg.Systems.Hitloaw.Definitions;

namespace Rpg.Systems.Hitloaw;

/// <summary>The terms of docs/GLOSSARY.md that are not in the content, and amounts of money in words.</summary>
public static class Terms
{
    public static LocalizedText Name(Stat stat) => stat switch
    {
        Stat.Str => new("Force", "Strength"),
        Stat.Vit => new("Vitalité", "Vitality"),
        Stat.Agi => new("Agilité", "Agility"),
        Stat.Dex => new("Dextérité", "Dexterity"),
        Stat.Int => new("Intelligence", "Intelligence"),
        _ => new("Esprit", "Spirit"),
    };

    public static LocalizedText Short(Stat stat) => stat switch
    {
        Stat.Str => new("FOR", "STR"),
        Stat.Spi => new("ESP", "SPI"),
        _ => LocalizedText.Invariant(stat.ToString().ToUpperInvariant()),
    };

    public static LocalizedText Name(Element element) => element switch
    {
        Element.Fire => new("Feu", "Fire"),
        Element.Water => new("Eau", "Water"),
        Element.Wind => new("Vent", "Wind"),
        _ => new("Terre", "Earth"),
    };

    /// <summary>The six difficulties.</summary>
    public static readonly IReadOnlyList<(int Value, LocalizedText Name)> Difficulties =
    [
        (10, new("Facile", "Easy")), (13, new("Normal", "Normal")), (16, new("Difficile", "Hard")),
        (20, new("Très difficile", "Very hard")), (25, new("Héroïque", "Heroic")), (30, new("Légendaire", "Legendary")),
    ];

    public static readonly LocalizedText Normal = new("normal", "normal"), Favorable = new("favorable", "favorable"), Unfavorable = new("défavorable", "unfavorable");

    public static bool Same(string? text, LocalizedText name) => text is not null
        && (TextKeys.Normalize(text) == TextKeys.Normalize(name.French) || TextKeys.Normalize(text) == TextKeys.Normalize(name.English));

    public static Stat? ParseStat(string? text)
    {
        foreach (var stat in Enum.GetValues<Stat>())
            if (Same(text, Name(stat)) || Same(text, Short(stat)))
                return stat;
        return null;
    }

    public static Element? ParseElement(string? text)
    {
        foreach (var element in Enum.GetValues<Element>())
            if (Same(text, Name(element)))
                return element;
        return null;
    }

    public const int CopperPerSilver = 100, CopperPerGold = 10_000;

    /// <summary>"1 pièce d'or, 20 d'argent"… kept short: "1 or 20 argent 5 cuivre".</summary>
    public static LocalizedText Money(long copper) => LocalizedText.Create(l =>
    {
        var parts = new List<string>();
        if (copper / CopperPerGold is var gold and > 0)
            parts.Add($"{gold} {l.Pick("or", "gold")}");
        if (copper % CopperPerGold / CopperPerSilver is var silver and > 0)
            parts.Add($"{silver} {l.Pick("argent", "silver")}");
        if (copper % CopperPerSilver is var rest && (rest > 0 || parts.Count == 0))
            parts.Add($"{rest} {l.Pick("cuivre", "copper")}");
        return string.Join(" ", parts);
    });

    /// <summary>Colors of a mana stone, with the charges reached (RULES.md, 8.1): what the Explorers' guild pays, in copper.</summary>
    public static readonly IReadOnlyList<(int Charges, LocalizedText Name)> ManaStoneColors =
    [
        (0, new("noire", "black")), (10, new("rouge", "red")), (100, new("violette", "purple")), (1_000, new("bleue", "blue")),
        (10_000, new("verte", "green")), (100_000, new("jaune", "yellow")), (1_000_000, new("blanche", "white")),
    ];

    public static (int Charges, LocalizedText Name) ManaStoneColor(int charges) => ManaStoneColors.Last(c => c.Charges <= charges);
}
