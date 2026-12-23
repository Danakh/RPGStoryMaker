using System.Globalization;
using System.Text.RegularExpressions;
using Rpg.Localization;

namespace Rpg.Game.Rules;

/// <summary>
/// An item whose count the GM wrote in its name: a give_item "Ration (3 jours)" ×1 is three rations, not a new item
/// of the story beside the "Rations" already carried.
/// </summary>
public static partial class CountedName
{
    /// <summary>
    /// The catalog item meant and how many: <paramref name="name"/> and <paramref name="quantity"/> unchanged when the catalog
    /// knows the name ("Flèches (20)") or knows no item under the name without its count. A measure ("Corde (15 m)") is no count.
    /// </summary>
    /// <param name="known">Whether the system's catalog has an item of that name.</param>
    public static (string Name, int Quantity) Resolve(string name, int quantity, Func<string, bool> known)
    {
        if (known(name))
            return (name, quantity);
        foreach (var form in new[] { After(), Before(), For() })
        {
            if (form.Match(name) is not { Success: true } match || !known(match.Groups["name"].Value))
                continue;
            int count = int.Parse(match.Groups["count"].Value, CultureInfo.InvariantCulture);
            if (count == 0)
                continue;
            // "Rations (3 jours)" ×3: the count said twice, not nine rations.
            return (match.Groups["name"].Value, count == quantity ? quantity : (int)Math.Min(int.MaxValue, (long)count * quantity));
        }
        return (name, quantity);
    }

    /// <summary>Whether two names mean the same item, whatever count they hold and in the singular or the plural ("Rations (3 jours)", "Ration").</summary>
    public static bool SameItem(string a, string b) => Key(a) == Key(b);

    private static string Key(string name) =>
        TextKeys.Normalize(Resolve(name, 1, n => n != name).Name).TrimEnd('s');

    /// <summary>
    /// The name of what was moved, in the unit of <paramref name="quantity"/>: the item's own when it counts the same, else the
    /// name told ("Ration (3 jours)" ×1), so that a place or another member gets as many as were given up.
    /// </summary>
    public static LocalizedText InUnitOf(string told, int quantity, LocalizedText item, int resolved) =>
        resolved == quantity ? item : LocalizedText.Invariant(told.Trim());

    private const string Unit = @"(?:jours?|days?|doses?|portions?|rations?|flasques?|flasks?|fioles?|vials?|unités?|units?|pièces?|pieces?)";

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>"Rations (3 jours)", "Rations (x3)", "Rations x3".</summary>
    [GeneratedRegex(@"^\s*(?<name>.+?)\s*(?:\(\s*[x×]?\s*(?<count>[0-9]{1,3})\s*" + Unit + @"?\s*\)|\s[x×]\s*(?<count>[0-9]{1,3}))\s*$", Options)]
    private static partial Regex After();

    /// <summary>"3 rations", "3 jours de rations", "2 flasks of oil".</summary>
    [GeneratedRegex(@"^\s*(?<count>[0-9]{1,3})\s*[x×]?\s+(?:" + Unit + @"\s+(?:de\s+|d['’]\s*|of\s+))?(?<name>.+?)\s*$", Options)]
    private static partial Regex Before();

    /// <summary>"Rations pour 3 jours", "Rations for 3 days".</summary>
    [GeneratedRegex(@"^\s*(?<name>.+?)\s+(?:pour|for)\s+(?<count>[0-9]{1,3})\s+(?:jours?|days?)\s*$", Options)]
    private static partial Regex For();
}
