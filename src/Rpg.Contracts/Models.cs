namespace Rpg.Contracts;

// ---- The player's models (web page Tools) ----

/// <summary>A model the player can pick: a module of their bridge, or Server Test Model (<see cref="ServerTest"/>).</summary>
public sealed record ModelOptionDto(string Id, string Name, string Kind, string Model, bool Ready, string? Problem, bool ServerTest = false);

/// <summary>
/// The account's models: its bridge (connected or not), what it offers, Server Test Model when offered and loaded, the choice per role
/// ("gm", "summarizer", "author"; null = default) and the module each role uses now (null = nothing available).
/// <paramref name="Local"/>: local mode, the models are the server machine's own (no bridge; set up in the Soroto window).
/// </summary>
public sealed record ModelsDto(bool BridgeConnected, string? BridgeMachine, IReadOnlyList<ModelOptionDto> Options,
    IReadOnlyDictionary<string, string?> Choices, IReadOnlyDictionary<string, string?> Effective, bool Local = false)
{
    /// <summary>The game master has a model: games can be played.</summary>
    public bool Available => Effective.GetValueOrDefault("gm") is not null;
}

/// <param name="Module">A bridge module id, "server-test", or null for the default.</param>
public sealed record ModelChoiceRequest(string Role, string? Module);

/// <summary>A downloadable build of the bridge.</summary>
/// <param name="Platform">Runtime id: "win-x64", "linux-x64", "osx-x64", "osx-arm64".</param>
public sealed record BridgeDownloadDto(string Platform, string FileName, long Size);
