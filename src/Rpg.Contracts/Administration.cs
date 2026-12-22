namespace Rpg.Contracts;

// ───────────── Administration (only for clients on the server's machine) ─────────────

/// <param name="ShowLlmTrace">Records the exchanges with the models during games and shows them under the player's input.</param>
public sealed record AdminSettingsDto(bool ShowLlmTrace);

/// <summary>The model calls made during one turn of a game.</summary>
/// <param name="Kind">"start", "input", "roll", "choices" or "command".</param>
/// <param name="Input">The player's text for an input, else null.</param>
/// <param name="Error">The turn's failure, if any.</param>
public sealed record LlmTraceTurnDto(long Id, string Kind, string? Input, DateTimeOffset Time, IReadOnlyList<LlmTraceCallDto> Calls, string? Error);

/// <summary>One model call: the prompt, the raw answer (before the engine reads it) and its failure.</summary>
/// <param name="Source">The role of the model called: "gm", "summarizer", "author" or "key-moments".</param>
/// <param name="Correction">The call sends the previous answer back with the engine's errors: <see cref="Messages"/> only holds what was added.</param>
/// <param name="Schema">Name of the JSON schema constraining the answer, null for free text.</param>
public sealed record LlmTraceCallDto(string Source, bool Correction, string? Schema, IReadOnlyList<LlmTraceMessageDto> Messages,
    string Response, string? Error, bool Streamed, double Seconds);

/// <param name="Role">"system", "user" or "assistant".</param>
public sealed record LlmTraceMessageDto(string Role, string Content);

// ---- Management by Soroto Server (local route, header X-Soroto-Manager = the key kept in the database) ----

public sealed record ManagerBridgeDto(int AccountId, string MachineName, string BridgeVersion, int Modules, DateTimeOffset ConnectedAt);

/// <param name="Players">Browser connections to the game hub (open play pages).</param>
public sealed record ManagerStatusDto(DateTimeOffset StartedAt, int Players, IReadOnlyList<ManagerBridgeDto> Bridges,
    int PendingCalls = 0, IReadOnlyList<ManagerErrorDto>? RecentErrors = null, bool ShowLlmTrace = false);

/// <summary>A recent error of the server: when, for which account (0 = none), what (in English, without game content).</summary>
public sealed record ManagerErrorDto(DateTimeOffset Time, int AccountId, string Message);

/// <summary>A recorded turn of a game for Soroto Server's trace (<c>GET /api/manager/trace</c>, while the trace is on).</summary>
public sealed record ManagerTraceDto(int AccountId, string System, string Game, LlmTraceTurnDto Turn);
