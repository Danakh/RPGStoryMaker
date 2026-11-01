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

public sealed record LlmPresetDto(string Id, string DisplayName, string BaseUrl, bool IsLocal, bool RequiresApiKey);

/// <summary>Settings as returned to the browser: the API key itself is never sent back.</summary>
public sealed record LlmSettingsView(string BaseUrl, string Model, bool HasApiKey, int TimeoutSeconds);

/// <param name="ApiKey">null keeps the stored key, "" removes it.</param>
public sealed record LlmSettingsUpdate(string BaseUrl, string Model, string? ApiKey, int TimeoutSeconds);

public sealed record LlmPingResponse(bool Ok, IReadOnlyList<string> Models, string? Error);

public sealed record LlmChatRequest(string Prompt, string? System = null);

public sealed record LlmChatResponse(
    bool Ok,
    string? Content,
    string? Error,
    int? PromptTokens,
    int? CompletionTokens,
    double ElapsedSeconds);

public sealed record ReferenceDocumentDto(string Language, string Title, string Path);

/// <summary>A rule system, with texts already in the requested language.</summary>
public sealed record RuleSystemDto(
    string Id,
    string Name,
    string Description,
    string Attribution,
    bool IsDefault,
    IReadOnlyList<ReferenceDocumentDto> Documents);

// ───────────── Games ─────────────

/// <param name="Summary">One line, e.g. "Dwarf, level 1 Fighter".</param>
public sealed record CharacterSummaryDto(string Id, string Name, string Summary);

public sealed record GameSummaryDto(string Id, string Title, string Language, int Turn, int Scene, string? Location, DateTimeOffset LastPlayed);

/// <param name="Language">"fr" or "en": the language the GM narrates in; defaults to the request's language.</param>
/// <param name="Seed">Optional, for a reproducible game.</param>
public sealed record NewGameRequest(string CharacterId, string? Title = null, string? Premise = null, string? Language = null, ulong? Seed = null);

/// <param name="Kind">"narration", "note", "roll", "warning", "encounter" or "player".</param>
public sealed record GameOutputDto(string Kind, string Text);

/// <summary>An encounter in progress (a fight): the player's inputs are commands.</summary>
/// <param name="Status">Situation and options, as text.</param>
/// <param name="Help">List of the commands, as text.</param>
public sealed record EncounterDto(string Status, string Help);

/// <summary>A game as shown to the player. Texts are in the request's language, except the GM's narration (game language).</summary>
/// <param name="Character">Character sheet, as text.</param>
/// <param name="PendingRolls">Rolls requested by the GM, waiting for the player's confirmation.</param>
public sealed record GameStateDto(
    string SystemId,
    string Id,
    string Title,
    string Language,
    bool IsStarted,
    string CharacterName,
    string Character,
    string? Location,
    IReadOnlyList<GameOutputDto> History,
    IReadOnlyList<string> PendingRolls,
    EncounterDto? Encounter);

/// <summary>The player's text: an action or a line of their character, or a command during an encounter.</summary>
public sealed record PlayerInputRequest(string Text);

/// <summary>What happened during one turn, then the new state of the game.</summary>
public sealed record GameTurnResponse(IReadOnlyList<GameOutputDto> Outputs, GameStateDto State);
