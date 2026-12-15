namespace Rpg.Contracts;

// ---- Protocol of the Soroto bridge (hub /hubs/bridge, bearer token of the bridge) ----
// The bridge connects to the server, calls Hello, then answers the server's "Complete" calls (SignalR client results);
// while streaming it sends the text chunks with the hub method StreamChunk(callId, text) before returning the result.

public static class BridgeProtocol
{
    /// <summary>Raised on every incompatible change of the messages below.</summary>
    public const int Version = 1;

    /// <summary>The oldest protocol version the server still accepts.</summary>
    public const int MinimumVersion = 1;

    public const string HubPath = "/hubs/bridge";

    /// <summary>Server → bridge: answer a model call (argument <see cref="BridgeCallDto"/>, result <see cref="BridgeResultDto"/>).</summary>
    public const string Complete = "Complete";

    /// <summary>Server → bridge: another bridge of the same account connected and replaced this one.</summary>
    public const string Replaced = "Replaced";
}

/// <summary>A model configured in the bridge.</summary>
/// <param name="Kind">Its type: "claude-code", "codex", "lmstudio", "ollama", "llamacpp", "anthropic", "openai-compatible"…</param>
/// <param name="Streaming">The bridge can stream its answers.</param>
/// <param name="JsonSchema">The model can be constrained by a JSON schema.</param>
/// <param name="Ready">Detected as usable (installed, server running, model loaded…).</param>
/// <param name="Problem">Why it is not ready, in the bridge's language.</param>
/// <param name="ContextTokens">Tokens the model's context holds (set by the player or found on its server); null: unknown.</param>
public sealed record BridgeModuleDto(string Id, string Name, string Kind, string Model, bool Streaming = true, bool JsonSchema = true,
    bool Ready = true, string? Problem = null, int? ContextTokens = null, bool AdultContent = false);

/// <summary>First message of the bridge after connecting (hub method Hello). <paramref name="Language"/>: of its interface ("fr", "en"), for the errors.</summary>
public sealed record BridgeHelloDto(int ProtocolVersion, string BridgeVersion, string MachineName, IReadOnlyList<BridgeModuleDto> Modules,
    string Language = "en");

/// <summary>The server's answer to Hello.</summary>
public sealed record BridgeWelcomeDto(string Email, int ProtocolVersion);

/// <param name="Role">"system", "user" or "assistant".</param>
public sealed record BridgeMessageDto(string Role, string Content);

/// <summary>A model request. <paramref name="Schema"/>: JSON text of the schema constraining the answer, with its name.</summary>
public sealed record BridgeRequestDto(IReadOnlyList<BridgeMessageDto> Messages, double? Temperature = null, int? MaxTokens = null,
    string? SchemaName = null, string? Schema = null, int? StableSystemPrefix = null);

public sealed record BridgeCallDto(string CallId, string Module, BridgeRequestDto Request, bool Stream);

/// <summary>The answer of a call, or its error (<paramref name="Failure"/> = name of the failure kind, messages in both languages).</summary>
public sealed record BridgeResultDto(string? Content, string? FinishReason = null, int? PromptTokens = null, int? CompletionTokens = null,
    string? Failure = null, string? ErrorFrench = null, string? ErrorEnglish = null)
{
    public bool IsError => Failure is not null;
}

/// <summary>What the server accepts from bridges (<c>GET /api/bridge/version</c>, no account needed): checked before signing in.</summary>
public sealed record BridgeServerInfoDto(int ProtocolVersion, int MinimumProtocolVersion);

// ---- The bridge for Soroto in the browser: a small HTTP API on this computer only (http://localhost:<port>) ----
// The web page (GitHub Pages) calls it with the key the bridge's window shows (header "Authorization: Bearer <key>"):
// GET <Modules> → BridgePageInfoDto; POST <Complete> with a BridgeCallDto (Stream ignored) → BridgeResultDto;
// POST <Stream> with a BridgeCallDto → BridgePageStreamLineDto lines (chunks, then the result).

public static class BridgePageProtocol
{
    /// <summary>The port the bridge listens on by default (local Soroto uses 5055).</summary>
    public const int DefaultPort = 5056;

    public const string Modules = "/soroto/modules";

    public const string Complete = "/soroto/complete";

    /// <summary>
    /// The same call streamed (the bridge of v0.1 does not have it: it answers 404 and the page uses <see cref="Complete"/>): the answer
    /// is newline-delimited JSON (<see cref="NdJson"/>), one <see cref="BridgePageStreamLineDto"/> per line, the text chunks as the
    /// module writes them, then the result.
    /// </summary>
    public const string Stream = "/soroto/stream";

    /// <summary>The content type of <see cref="Stream"/>'s answer.</summary>
    public const string NdJson = "application/x-ndjson";

    /// <summary>The bridge's address for the page by default.</summary>
    public static string DefaultUrl => $"http://localhost:{DefaultPort}";
}

/// <summary>A line of a streamed call (<see cref="BridgePageProtocol.Stream"/>): a chunk of the answer's text, or the call's result (the last line).</summary>
public sealed record BridgePageStreamLineDto(string? Chunk = null, BridgeResultDto? Result = null);

/// <summary>What the bridge offers the page: its version, machine and modules.</summary>
public sealed record BridgePageInfoDto(int ProtocolVersion, string BridgeVersion, string MachineName, IReadOnlyList<BridgeModuleDto> Modules);
