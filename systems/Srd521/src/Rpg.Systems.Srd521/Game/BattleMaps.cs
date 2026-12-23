using Rpg.Core.Dice;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Tactics;

namespace Rpg.Systems.Srd521.Game;

/// <summary>The map a fight is played on, drawn for the place the party is in (nobody wrote one).</summary>
public static class BattleMaps
{
    /// <summary>The kind of map a place calls for (<see cref="MapThemes"/>): what it is first (a building), then its land.</summary>
    public static string ThemeOf(Surroundings place, IRandomSource random)
    {
        string OneOf(params string[] themes) => themes[random.NextInt(0, themes.Length - 1)];
        return place.Kind == LocationKind.Building ? OneOf(MapThemes.Room, MapThemes.Room, MapThemes.Corridor)
            : place.Terrain switch
            {
                "underground" => OneOf(MapThemes.Cave, MapThemes.Cave, MapThemes.Room, MapThemes.Corridor),
                "urban" => MapThemes.Street,
                "road" => OneOf(MapThemes.Road, MapThemes.Road, MapThemes.Road, MapThemes.Bridge),
                "forest" => MapThemes.Forest,
                "hill" or "mountain" => MapThemes.Hills,
                "swamp" => MapThemes.Marsh,
                "water" => MapThemes.Bridge,
                _ => place.Kind == LocationKind.Route ? MapThemes.Road : MapThemes.Clearing,
            };
    }

    public static TacticalMap Draw(string theme, LightLevel light, IEnumerable<EnemyGroup> enemies, RulesCatalog catalog, IRandomSource random)
    {
        int largest = enemies.Select(e => catalog.Monsters[e.MonsterId].Size switch { Size.Large => 2, Size.Huge => 3, Size.Gargantuan => 4, _ => 1 }).DefaultIfEmpty(1).Max();
        // In the dark, a place someone built is often lit by them.
        bool lit = light != LightLevel.Bright && theme is (MapThemes.Room or MapThemes.Corridor or MapThemes.Street) && random.NextInt(1, 2) == 1;
        return MapGenerator.Generate(theme, random, largest, lit);
    }
}
