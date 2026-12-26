namespace Rpg.Contracts;

/// <summary>What a rule system offers to a practice fight (<c>GET practice-fight/setup</c>).</summary>
/// <param name="Modes">The ways of fighting, the one proposed first; the system's ordinary fights have an empty id.</param>
/// <param name="Terrains">The lands it can take place on.</param>
/// <param name="Creatures">The foes, by strength, with their figures in words.</param>
/// <param name="MaxParty">The most fighters in the party.</param>
/// <param name="MaxFoes">The most foes in all.</param>
public sealed record PracticeSetupDto(IReadOnlyList<PracticeModeDto> Modes, IReadOnlyList<ContentReferenceDto> Terrains, IReadOnlyList<ContentReferenceDto> Creatures,
    int MaxParty, int MaxFoes);

public sealed record PracticeModeDto(string Id, string Name, string Description);

/// <summary>Someone of a game who can fight (<c>GET games/{id}/fighters</c>).</summary>
/// <param name="Id">"hero", a companion's id, or a follower's NPC id.</param>
/// <param name="Kind">hero, companion or follower (no sheet: played by the engine).</param>
public sealed record FighterDto(string Id, string Name, string Summary, string Kind);

/// <summary>Someone in a practice fight, copied from the library, or from a game when <paramref name="GameId"/> is given.</summary>
/// <param name="Id">The character's id, or <see cref="FighterDto.Id"/> in the game.</param>
public sealed record PracticeFighterDto(string Id, string? GameId = null);

public sealed record PracticeFoeDto(string Creature, int Count);

/// <summary>Starts a practice fight (<c>POST practice-fight</c>), in place of the one before.</summary>
/// <param name="Party">The first with a sheet leads.</param>
/// <param name="Mode"><see cref="PracticeModeDto.Id"/>; null or empty: the system's ordinary fights.</param>
/// <param name="Rested">The party recovers before the fight.</param>
/// <param name="Seed">For a fight that can be played again the same; null: drawn.</param>
public sealed record PracticeFightRequest(IReadOnlyList<PracticeFighterDto> Party, IReadOnlyList<PracticeFoeDto> Foes, string? Mode = null, string? Terrain = null,
    bool Rested = true, ulong? Seed = null);

/// <summary>A practice fight after a call.</summary>
/// <param name="Lines">What happened: since the previous command, or since the start when it is read again (<c>GET practice-fight</c>).</param>
/// <param name="Encounter">As in a game; its last state once over, null when an ended fight is read again.</param>
/// <param name="AutoCommand">The command that has the engine play this turn; null: none.</param>
public sealed record PracticeFightDto(IReadOnlyList<GameOutputDto> Lines, EncounterDto? Encounter, bool IsOver, string? AutoCommand);
