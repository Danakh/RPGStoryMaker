using Rpg.AI;

namespace Rpg.AI.Configuration;

/// <summary>
/// A model configured in a desktop application (a module of the Soroto bridge, Server Test Model of Soroto Server): a preset of
/// <see cref="LlmPresets"/>, its URL (or command for Claude Code), its model and its API key, encrypted by <see cref="SecretProtector"/>.
/// </summary>
public sealed record ModelSettings
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; init; } = "";
    /// <summary>Id of a preset of <see cref="LlmPresets"/> ("lmstudio", "ollama", "claude-code", "codex", "anthropic"…).</summary>
    public string Preset { get; init; } = LlmPresets.LmStudio.Id;
    public string BaseUrl { get; init; } = LlmPresets.LmStudio.BaseUrl;
    public string Model { get; init; } = "";
    /// <summary>The API key encrypted with <see cref="SecretProtector.Protect"/>; empty when none.</summary>
    public string ProtectedApiKey { get; init; } = "";
    public int TimeoutSeconds { get; init; } = 300;
    /// <summary>
    /// Tokens the model's context holds, as loaded on its server (Ollama: OLLAMA_CONTEXT_LENGTH); null: found on the server when it
    /// says (LM Studio), else unknown. The engine keeps the game master's prompt within it.
    /// </summary>
    public int? ContextTokens { get; init; }
    /// <summary>Declared by the player: the model's terms of use allow adult content (never Server Test Model).</summary>
    public bool AdultContent { get; init; }

    public LlmPreset PresetOrDefault => LlmPresets.Find(Preset) ?? LlmPresets.LmStudio;

    public LlmProviderOptions ToOptions(SecretProtector secrets) => LlmPresets.PreferIpv4(new LlmProviderOptions
    {
        Kind = PresetOrDefault.Kind,
        BaseUrl = BaseUrl.Trim(),
        Model = Model.Trim(),
        ApiKey = secrets.Unprotect(ProtectedApiKey),
        Timeout = TimeSpan.FromSeconds(Math.Clamp(TimeoutSeconds, 10, 3600)),
        ContextTokens = ContextTokens is > 0 ? ContextTokens : null,
        AdultContent = AdultContent && PresetOrDefault.Kind != LlmProviderKind.ServerTestModel,
    });

    /// <summary>The name shown: the given one, else the preset and the model.</summary>
    public string DisplayName => Name.Trim().Length > 0 ? Name.Trim() : Model.Trim().Length > 0 ? $"{PresetOrDefault.DisplayName} — {Model.Trim()}" : PresetOrDefault.DisplayName;

    /// <summary>The presets a player can configure (Server Test Model is the server's own).</summary>
    public static IReadOnlyList<LlmPreset> PlayerPresets { get; } = [.. LlmPresets.All.Where(p => p.Kind != LlmProviderKind.ServerTestModel)];
}
