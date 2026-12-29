using Rpg.Localization;

namespace Rpg.Game.Settings;

/// <summary>
/// The setting of a game with the places its GM invented: a generic quest may begin in, or lead to, a village no content wrote, and a
/// game without a world has only those. Built from the game each time, never saved.
/// </summary>
public static class PlayedWorld
{
    /// <summary>The world of a game that copied none. Kept in the quests filled there: never rename it.</summary>
    public const string Unwritten = "unwritten";

    private static readonly WorldDefinition Nowhere = new()
    {
        Id = Unwritten,
        Title = new("Monde de la partie", "World of the game"),
        Summary = LocalizedText.Empty,
        Description = LocalizedText.Empty,
    };

    /// <summary>The content's places first; an invented one has its name in the language of the game, whichever is asked.</summary>
    public static ResolvedSetting Of(GameSession session)
    {
        var written = session.Setting?.Resolve() ?? new ResolvedSetting(Nowhere, null);
        return written.With([.. session.World.Locations.Where(p => written.FindLocation(p.Id) is null).Select(p => new SettingLocation
        {
            Id = p.Id,
            Name = LocalizedText.Invariant(p.Name),
            Description = LocalizedText.Invariant(p.Description),
            Kind = p.Kind,
            Parent = p.ParentId,
            Terrain = p.Terrain,
        })]);
    }
}
