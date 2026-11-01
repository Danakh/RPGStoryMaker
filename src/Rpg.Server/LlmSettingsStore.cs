using System.Text.Json;
using System.Text.Json.Serialization;
using Rpg.AI;

namespace Rpg.Server;

/// <summary>What a model is used for in games.</summary>
public enum ModelRole
{
    /// <summary>The game master: narration and actions (the demanding role).</summary>
    GameMaster,
    /// <summary>Scene and chapter summaries: a smaller, faster model is enough.</summary>
    Summarizer,
}

/// <summary>
/// LLM connection settings per <see cref="ModelRole"/>. Defaults come from the "Llm" configuration section (game master)
/// and the optional "LlmSummarizer" section; changes made from the UI are persisted to data/llm-settings.json
/// (gitignored, may contain API keys). The summarizer uses the game master's settings unless it has its own.
/// </summary>
public sealed class LlmSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>File format; a file holding a single <see cref="LlmProviderOptions"/> (before roles existed) is read as the game master's.</summary>
    private sealed record StoredSettings(LlmProviderOptions GameMaster, LlmProviderOptions? Summarizer);

    private readonly string _filePath;
    private readonly Lock _lock = new();
    private LlmProviderOptions _gameMaster;
    private LlmProviderOptions? _summarizer;

    public LlmSettingsStore(IConfiguration configuration, IWebHostEnvironment environment)
    {
        // "LlmSettingsFile" lets tests use their own file instead of the user's settings.
        _filePath = configuration["LlmSettingsFile"] ?? Path.Combine(environment.ContentRootPath, "data", "llm-settings.json");
        if (File.Exists(_filePath))
        {
            var json = File.ReadAllText(_filePath);
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.TryGetProperty(nameof(StoredSettings.GameMaster), out _))
            {
                var stored = JsonSerializer.Deserialize<StoredSettings>(json, JsonOptions)!;
                (_gameMaster, _summarizer) = (stored.GameMaster, stored.Summarizer);
            }
            else
            {
                _gameMaster = JsonSerializer.Deserialize<LlmProviderOptions>(json, JsonOptions) ?? new();
            }
        }
        else
        {
            _gameMaster = configuration.GetSection("Llm").Get<LlmProviderOptions>() ?? new();
            _summarizer = configuration.GetSection("LlmSummarizer").Get<LlmProviderOptions>();
        }
    }

    /// <summary>The game master's settings.</summary>
    public LlmProviderOptions Current => Get(ModelRole.GameMaster);

    /// <summary>Settings used for <paramref name="role"/> (the game master's when the role has none of its own).</summary>
    public LlmProviderOptions Get(ModelRole role)
    {
        lock (_lock)
            return role == ModelRole.Summarizer ? _summarizer ?? _gameMaster : _gameMaster;
    }

    /// <summary>True when <paramref name="role"/> has no settings of its own and uses the game master's.</summary>
    public bool UsesGameMaster(ModelRole role)
    {
        lock (_lock)
            return role == ModelRole.Summarizer && _summarizer is null;
    }

    public void Update(LlmProviderOptions options) => Update(ModelRole.GameMaster, options);

    /// <param name="options">Null for the summarizer: use the game master's settings.</param>
    public void Update(ModelRole role, LlmProviderOptions? options)
    {
        lock (_lock)
        {
            if (role == ModelRole.GameMaster)
                _gameMaster = options ?? throw new ArgumentNullException(nameof(options), "The game master needs settings.");
            else
                _summarizer = options;
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            File.WriteAllText(_filePath, JsonSerializer.Serialize(new StoredSettings(_gameMaster, _summarizer), JsonOptions));
        }
    }
}
