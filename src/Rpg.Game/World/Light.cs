using Rpg.Localization;

namespace Rpg.Game.World;

/// <summary>
/// How lit a place is, from the brightest. Content sets it on places (<see cref="Settings.SettingLocation.Light"/>) and
/// adventure scenes (<see cref="Adventures.AdventureScene.Light"/>), the GM changes it (<c>change_location</c>,
/// <c>update_location</c>); the rule system decides what the character sees there (<see cref="Rules.IPartyRules.Perceive"/>).
/// </summary>
public enum LightLevel
{
    /// <summary>Daylight, a lit room: nothing hinders sight. The default.</summary>
    Bright,
    /// <summary>Twilight, a dark night outdoors, the edge of a fire's light: shapes are seen, details hardly.</summary>
    Dim,
    /// <summary>A cave, a crypt, a moonless night indoors: nothing is seen without a light or a special sense.</summary>
    Darkness,
}

/// <summary>Where the player character is, as the engine tells the rule system (<see cref="Rules.IPartyRules.Perceive"/>).</summary>
/// <param name="Place">Id of the current place in the world state (<see cref="Location.Id"/>); null when not set.</param>
/// <param name="Light">The light there, before the character's own light sources.</param>
/// <param name="Sunlight">Daylight under the sky (an outdoor place by day): some creatures fare worse in it.</param>
/// <param name="Time">The game clock (<see cref="Story.StoryState.Time"/>, minutes since midnight of day 1); null when unknown.</param>
/// <param name="Terrain">Id of the land there (<see cref="Rules.Terrain"/>), that of the place containing it when it has none of its own; null when unknown.</param>
/// <param name="Area">Id of the outermost place of that same land containing the current one, itself included (<see cref="WorldState.AreaOf"/>: the floor of a labyrinth, whatever the room); null when the land is unknown.</param>
/// <param name="Kind">What the place is (a building, a road…).</param>
public sealed record Surroundings(string? Place, LightLevel Light, bool Sunlight = false, long? Time = null, string? Terrain = null, string? Area = null,
    Settings.LocationKind Kind = Settings.LocationKind.Other)
{
    public static Surroundings Unknown { get; } = new(null, LightLevel.Bright);
}

public static class LightLevels
{
    private static readonly (LightLevel Value, LocalizedText Label)[] Labels =
    [
        (LightLevel.Bright, new("lumière vive", "bright light")),
        (LightLevel.Dim, new("lumière faible", "dim light")),
        (LightLevel.Darkness, new("ténèbres", "darkness")),
    ];

    /// <summary>"lumière faible", "darkness".</summary>
    public static LocalizedText Label(this LightLevel light) => Labels.First(l => l.Value == light).Label;

    /// <summary>The labels in <paramref name="language"/>, brightest first (enum values of GM actions).</summary>
    public static IEnumerable<string> Names(Language language) => Labels.Select(l => l.Label[language]);

    /// <summary>A label in either language (case and accents ignored), or the enum name; null when unknown.</summary>
    public static LightLevel? Parse(string? text)
    {
        if (text is null)
            return null;
        var key = TextKeys.Normalize(text);
        foreach (var (value, label) in Labels)
        {
            if (key == TextKeys.Normalize(label.French) || key == TextKeys.Normalize(label.English) || key == TextKeys.Normalize(value.ToString()))
                return value;
        }
        return key switch
        {
            "vive" or "eclaire" or "lit" or "jour" or "daylight" => LightLevel.Bright,
            "faible" or "penombre" or "obscurite" => LightLevel.Dim,
            "noir" or "dark" or "obscur" => LightLevel.Darkness,
            _ => null,
        };
    }

    /// <summary>The brighter of two lights.</summary>
    public static LightLevel Brighter(LightLevel a, LightLevel b) => a < b ? a : b;

    public static LightLevel Darker(LightLevel a, LightLevel b) => a > b ? a : b;
}
