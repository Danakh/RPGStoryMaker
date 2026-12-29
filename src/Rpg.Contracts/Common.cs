namespace Rpg.Contracts;

// DTOs shared by Rpg.Server and Rpg.Web. They must stay free of any game logic.

public sealed record ErrorResponse(string Error);

public sealed record ReferenceDocumentDto(string Language, string Title, string Path);

/// <summary>A rule system, with texts already in the requested language.</summary>
/// <param name="StartsWithCompanions">The new game form may offer companions (Rpg.Game.Rules.IGameRules.StartsWithCompanions).</param>
/// <param name="ContentWarning">Themes to know of before choosing the system; empty: none.</param>
public sealed record RuleSystemDto(
    string Id,
    string Name,
    string Description,
    string Attribution,
    bool IsDefault,
    IReadOnlyList<ReferenceDocumentDto> Documents,
    bool StartsWithCompanions = true,
    string ContentWarning = "");
