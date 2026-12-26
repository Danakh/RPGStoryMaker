using Rpg.Game.Settings;
using Rpg.Localization;

namespace Rpg.Game.World;

/// <summary>How widely the hero is known for something in a game (<see cref="SettingStanding"/>), in the game's language.</summary>
public sealed class Standing
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? Description { get; init; }
    public required List<StandingLevel> Levels { get; init; }
    public int Value { get; set; }

    public int Max => Levels[^1].At;

    /// <summary>The number of the current level, the first one being 0.</summary>
    public int Rank => Math.Max(0, Levels.FindLastIndex(l => l.At <= Value));

    public string Level => Levels[Rank].Name;

    public static Standing Of(SettingStanding written, Language language) => new()
    {
        Id = written.Id,
        Name = written.Name[language],
        Description = written.Description?[language],
        Levels = [.. written.Levels.Select(l => new StandingLevel(l.At, l.Name[language]))],
    };
}

public sealed record StandingLevel(int At, string Name);
