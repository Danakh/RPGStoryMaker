namespace Rpg.Contracts;

// DTOs shared by Rpg.Server and Rpg.Web. They must stay free of any game logic.

public sealed record ErrorResponse(string Error);

/// <param name="Mode">"normal", "advantage" or "disadvantage".</param>
/// <param name="Seed">Optional, for reproducible rolls.</param>
public sealed record DiceRollRequest(string Expression, string Mode = "normal", ulong? Seed = null);

public sealed record DieDto(int Sides, int Value, bool Kept);

public sealed record DiceTermDto(string Term, int Sign, IReadOnlyList<DieDto> Dice, int Value);

public sealed record DiceRollResponse(
    string Expression,
    string Mode,
    int Total,
    int? NaturalD20,
    string Description,
    IReadOnlyList<DiceTermDto> Terms);

public sealed record ReferenceDocumentDto(string Language, string Title, string Path);

/// <summary>A rule system, with texts already in the requested language.</summary>
public sealed record RuleSystemDto(
    string Id,
    string Name,
    string Description,
    string Attribution,
    bool IsDefault,
    IReadOnlyList<ReferenceDocumentDto> Documents);
