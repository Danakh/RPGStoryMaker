namespace Rpg.Contracts;

// ---- The player's models (web page Tools) ----

/// <summary>A model the player can pick: a module of their bridge, or Server Test Model (<see cref="ServerTest"/>).</summary>
public sealed record ModelOptionDto(string Id, string Name, string Kind, string Model, bool Ready, string? Problem, bool ServerTest = false);

/// <summary>
/// The account's models: its bridge (connected or not), what it offers, Server Test Model when offered and loaded, the choice per role
/// ("gm", "summarizer", "author", "key-moments"; null = default) and the module each role uses now (null = nothing available).
/// <paramref name="Local"/>: local mode, the models are the server machine's own (no bridge; set up in the Soroto window).
/// <paramref name="Images"/>: the image model set up (null: none, no portrait can be drawn).
/// </summary>
public sealed record ModelsDto(bool BridgeConnected, string? BridgeMachine, IReadOnlyList<ModelOptionDto> Options,
    IReadOnlyDictionary<string, string?> Choices, IReadOnlyDictionary<string, string?> Effective, bool Local = false, bool SwitchLmStudio = false,
    ImageModelDto? Images = null)
{
    /// <summary>The game master has a model: games can be played.</summary>
    public bool Available => Effective.GetValueOrDefault("gm") is not null;
}

/// <param name="Module">A bridge module id, "server-test", or null for the default.</param>
public sealed record ModelChoiceRequest(string Role, string? Module);

/// <summary>A downloadable build of the bridge.</summary>
/// <param name="Platform">Runtime id: "win-x64", "linux-x64", "osx-x64", "osx-arm64".</param>
public sealed record BridgeDownloadDto(string Platform, string FileName, long Size);

// ---- First-run assistant of local Soroto (routes /api/local/*, local mode only) ----

/// <summary>
/// What the assistant shows: the graphics memory found on this machine (null: unknown, the player picks a tier), the models
/// recommended for any machine (<paramref name="Hosted"/>: subscriptions, API keys) and by tier of graphics memory, and the
/// online demo's address when nothing fits.
/// </summary>
public sealed record ModelSetupDto(double? VideoMemoryGb, string? Gpu, bool UnifiedMemory, string Updated,
    IReadOnlyList<RecommendedModelDto> Hosted, IReadOnlyList<RecommendedTierDto> Tiers, string? DemoUrl);

public sealed record RecommendedTierDto(int MinVideoMemoryGb, IReadOnlyList<RecommendedModelDto> Models);

/// <param name="Preset">Its model type ("claude-code", "openrouter", "ollama", "lmstudio"…).</param>
/// <param name="Ollama">Its Ollama tag (<c>ollama pull</c>), when it has one.</param>
/// <param name="LmStudio">What to search in LM Studio, when it is there.</param>
/// <param name="Context">The context to load it with (tokens).</param>
/// <param name="Score">The bench judge's average, out of 5.</param>
/// <param name="NeedsKey">Set up with an API key.</param>
/// <param name="DownloadGb">About how much its download weighs, when known.</param>
/// <param name="Variants">The models of a subscription the player ticks to have them in the role lists ("" = the tool's default model); null: one "Add" button.</param>
public sealed record RecommendedModelDto(string Name, string Preset, string Model, string? Ollama, string? LmStudio, int? Context, double? Score,
    string? Link, bool NeedsKey, string Note, double? DownloadGb = null, IReadOnlyList<string>? Variants = null);

/// <summary>
/// Where a recommended local model stands on this machine (local Soroto's assistant).
/// <see cref="Status"/>: "no-runtime" (neither LM Studio nor Ollama answers, or none can fetch it), "missing", "downloading",
/// "present" (on disk), "loading", "loaded", "failed" (<see cref="Problem"/>).
/// </summary>
/// <param name="Runtime">"lmstudio" or "ollama": the one that downloads and loads it.</param>
/// <param name="ModelId">Its id in that runtime once on disk.</param>
public sealed record LocalModelStateDto(string Name, string? Runtime, string Status, string? ModelId = null, long? DownloadedBytes = null,
    long? TotalBytes = null, string? Problem = null);

/// <summary>
/// A model LM Studio or Ollama already has on this machine (local Soroto's assistant), to add to Soroto's models.
/// </summary>
/// <param name="Runtime">"lmstudio" or "ollama".</param>
/// <param name="Loaded">In memory now: the one the assistant offers first.</param>
/// <param name="MaxContext">The longest context it takes, when the runtime says (LM Studio).</param>
public sealed record LocalRuntimeModelDto(string Runtime, string Id, bool Loaded, int? MaxContext = null);

/// <summary>A recommended local model to download or load (its name in the recommendations).</summary>
public sealed record LocalRecommendedRequest(string Name);

/// <summary>Local Soroto switches the model loaded in LM Studio when two roles use different ones.</summary>
public sealed record LocalSwitchingRequest(bool Enabled);

/// <summary>Adds a model to local Soroto from the browser (same machine: the API key never leaves it).</summary>
public sealed record LocalModelRequest(string Preset, string Model, string? ApiKey = null, int? ContextTokens = null, string? Name = null);

/// <summary>Removes the machine's models of this type and model (a variant unticked in the assistant).</summary>
public sealed record LocalModelRemoveRequest(string Preset, string Model);

/// <summary>The machine searched again: models found, and how many were not set up yet.</summary>
public sealed record LocalDetectResultDto(int Found, int Added);

/// <summary>
/// Local Soroto's version and the newer release found by the daily check (null: none, or the check is off);
/// <paramref name="Issues"/> = where testers report a problem (new GitHub issue), null when the repository is not set.
/// </summary>
public sealed record UpdateDto(string Current, string? Latest, string? Url, bool Enabled, string? Issues = null);

// ---- The models of Soroto in the browser (GitHub Pages; routes /api/page/*, answered in the page) ----
// Set up in the page and kept in the visitor's browser: an OpenAI-compatible server (OpenRouter, Ollama, LM Studio…) called
// from the page itself, and the Soroto bridge of the visitor's computer (its local address and key), which lends the page the
// models a browser cannot call (Claude Code, Codex, the Anthropic API…).

/// <summary>A model set up in the page. <paramref name="HasKey"/>: an API key is kept (never sent back to the interface).</summary>
/// <param name="Preset">Its type: "openrouter", "ollama", "lmstudio", "openai", "llamacpp", "openai-compatible".</param>
public sealed record PageModelDto(string Id, string Name, string Preset, string BaseUrl, string Model, bool HasKey, int? ContextTokens, bool AdultContent = false);

/// <summary>The bridge the page uses: its local address, whether it answered, its machine, and why not.</summary>
public sealed record PageBridgeDto(string Url, bool Connected, string? Machine, string? Problem);

/// <summary>The models set up in the page, and the visitor's bridge (null: none).</summary>
public sealed record PageModelsDto(IReadOnlyList<PageModelDto> Models, PageBridgeDto? Bridge);

/// <summary>Adds (<paramref name="Id"/> null) or changes a model of the page; <paramref name="ApiKey"/> null keeps the saved key.</summary>
public sealed record PageModelRequest(string? Id, string Name, string Preset, string BaseUrl, string Model, string? ApiKey = null, int? ContextTokens = null, bool AdultContent = false);

/// <summary>
/// Asks a server for its models before saving one (the Tools page fills its list from it): <paramref name="Id"/> = the model
/// being edited, whose saved key is used when <paramref name="ApiKey"/> is empty.
/// </summary>
public sealed record PageModelScanRequest(string Preset, string BaseUrl, string? ApiKey = null, string? Id = null);

/// <summary>The models a server offers (sorted), or why it could not be asked.</summary>
public sealed record PageModelScanDto(IReadOnlyList<string> Models, string? Problem);

/// <summary>Connects the page to the bridge of this computer: its address and the key its window shows.</summary>
public sealed record PageBridgeRequest(string Url, string Key);
