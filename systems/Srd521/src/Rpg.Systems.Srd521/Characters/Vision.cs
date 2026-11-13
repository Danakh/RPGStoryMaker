using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>A light the character brings: an item held or set down lit, or the Light cantrip.</summary>
/// <param name="Held">In hand (false: on the ground where the character is, or the Light cantrip's object).</param>
public sealed record CarriedLight(LocalizedText Name, LightEmission Light, bool Held);

/// <summary>
/// SRD 5.2.1 "Vision and Light": Bright Light lets creatures see normally; Dim Light is Lightly Obscured (Disadvantage on
/// Wisdom (Perception) checks relying on sight); Darkness is Heavily Obscured (a creature trying to see there is Blinded).
/// Darkvision: within its range, Dim Light counts as Bright Light and Darkness as Dim Light. Light sources shed Bright Light
/// within a radius and Dim Light beyond (<see cref="LightEmission"/>). An attack against a target the attacker can't see has
/// Disadvantage; an attacker the target can't see has Advantage.
/// </summary>
public static class Vision
{
    /// <summary>The Light cantrip: Bright Light in a 20-foot radius and Dim Light for an additional 20 feet.</summary>
    public static readonly LightEmission LightSpell = new(20, 20);

    /// <summary>Distance of what the character examines or watches around them out of fights (a room), in feet.</summary>
    public const int Around = 15;

    /// <summary>Whether <paramref name="item"/> is a light source held in hand (torch, lamp, lantern, candle).</summary>
    public static bool IsLightSource(ItemDefinition? item) => item is GearDefinition { Light: not null, Hands: > 0 };

    /// <summary>The lights the character brings: lit items in hand, lit items set down here, the Light cantrip.</summary>
    public static IReadOnlyList<CarriedLight> Lights(CharacterSheet sheet, RulesCatalog catalog)
    {
        var lights = new List<CarriedLight>();
        foreach (var entry in sheet.Inventory.Where(e => e.Equipped))
            if (catalog.Items.GetValueOrDefault(entry.ItemId) is GearDefinition { Light: not null } item && !LightSources.IsEmpty(sheet, item))
                lights.Add(new(HoodLabel(sheet, item, ""), LightSources.Emission(sheet, item), Held: true));
        foreach (var entry in sheet.Ground)
            if (catalog.Items.GetValueOrDefault(entry.ItemId) is GearDefinition { Light: not null } item && !LightSources.IsEmpty(sheet, item))
                lights.Add(new(HoodLabel(sheet, item, "au sol", "on the ground"), LightSources.Emission(sheet, item), Held: false));
        if (sheet.ActiveSpells.Contains("light"))
            lights.Add(new(catalog.Spells.TryGetValue("light", out var spell) ? spell.Name : new("Lumière", "Light"), LightSpell, Held: false));
        return lights;
    }

    /// <summary>"Lanterne à capote (au sol, capote baissée)": the item's name with where it is and its hood.</summary>
    private static LocalizedText HoodLabel(CharacterSheet sheet, GearDefinition item, string french, string? english = null) => LocalizedText.Create(l =>
    {
        var parts = new List<string>();
        if (french.Length > 0)
            parts.Add(l.Pick(french, english ?? french));
        if (sheet.HoodsLowered.Contains(item.Id) && item.Light!.Hooded is not null)
            parts.Add(l.Pick("capote baissée", "hood lowered"));
        return item.Name[l] + (parts.Count == 0 ? "" : $" ({string.Join(", ", parts)})");
    });

    /// <summary>
    /// The light a follower holds lit (<see cref="Rpg.Game.World.Npc.Light"/>, named in either language), "Torche (Tobie)";
    /// null when the name is no light source of the catalog.
    /// </summary>
    public static CarriedLight? FollowerLight(string holder, string light, RulesCatalog catalog) =>
        Consumables.FindInCatalog(catalog, light) is GearDefinition { Light: { } emission } item
            ? new CarriedLight(LocalizedText.Create(l => $"{item.Name[l]} ({holder})"), emission, Held: false)
            : null;

    /// <summary>Light sources in the pack, not lit (to take in hand).</summary>
    public static IReadOnlyList<ItemDefinition> UnlitLights(CharacterSheet sheet, RulesCatalog catalog) => sheet.Inventory
        .Where(e => !e.Equipped)
        .Select(e => catalog.Items.GetValueOrDefault(e.ItemId))
        .Where(IsLightSource)
        .OfType<ItemDefinition>()
        .Distinct()
        .ToList();

    /// <summary>The light <paramref name="feet"/> away from the character: the ambient light or their lights', the brighter.</summary>
    public static LightLevel LightAt(LightLevel ambient, IEnumerable<CarriedLight> lights, int feet)
    {
        var level = ambient;
        foreach (var light in lights)
        {
            var shed = feet <= light.Light.Bright ? LightLevel.Bright : feet <= light.Light.Reach ? LightLevel.Dim : LightLevel.Darkness;
            level = LightLevels.Brighter(level, shed);
        }
        return level;
    }

    /// <summary>How a creature with <paramref name="darkvision"/> (feet) sees something <paramref name="feet"/> away in <paramref name="light"/>.</summary>
    public static LightLevel Seen(LightLevel light, int darkvision, int feet) =>
        darkvision > 0 && darkvision >= feet && light != LightLevel.Bright ? light - 1 : light;

    /// <summary>Whether a creature with <paramref name="darkvision"/> sees a creature <paramref name="feet"/> away in <paramref name="light"/>.</summary>
    public static bool CanSee(LightLevel light, int darkvision, int feet) => Seen(light, darkvision, feet) != LightLevel.Darkness;

    /// <summary>"Torche : Lumière vive sur 6 m, Lumière faible sur 6 m de plus".</summary>
    public static LocalizedText Describe(CarriedLight light) => LocalizedText.Create(l => light.Name[l] + (light.Light.Bright == 0
        ? l.Pick($" : Lumière faible sur {RulesText.Distance(light.Light.Dim, l)}", $": Dim Light within {RulesText.Distance(light.Light.Dim, l)}")
        : l.Pick(
            $" : Lumière vive sur {RulesText.Distance(light.Light.Bright, l)}, Lumière faible sur {RulesText.Distance(light.Light.Dim, l)} de plus",
            $": Bright Light within {RulesText.Distance(light.Light.Bright, l)}, Dim Light for {RulesText.Distance(light.Light.Dim, l)} more")));

    /// <summary>"Ténèbres", "Lumière faible" (the SRD's capitalized terms).</summary>
    public static LocalizedText Name(LightLevel light) => light switch
    {
        LightLevel.Bright => new("Lumière vive", "Bright Light"),
        LightLevel.Dim => new("Lumière faible", "Dim Light"),
        _ => new("Ténèbres", "Darkness"),
    };
}
