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
    /// <summary>Writes worlds, campaigns and adventures (content creation): the strongest model available.</summary>
    Author,
}

/// <summary>
/// LLM connection settings per <see cref="ModelRole"/>. Defaults come from the "Llm" configuration section (game master)
/// and the optional "LlmSummarizer" and "LlmAuthor" sections; changes made from the UI are persisted to data/llm-settings.json
/// (gitignored, may contain API keys). The summarizer and the author use the game master's settings unless they have their own.
/// </summary>
public sealed class LlmSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>File format; a file holding a single <see cref="LlmProviderOptions"/> (before roles existed) is read as the game master's.</summary>
    private sealed record StoredSettings(LlmProviderOptions GameMaster, LlmProviderOptions? Summarizer, LlmProviderOptions? Author = null);

    private readonly string _filePath;
    private readonly Lock _lock = new();
    private LlmProviderOptions _gameMaster;
    private LlmProviderOptions? _summarizer;
    private LlmProviderOptions? _author;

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
                (_gameMaster, _summarizer, _author) = (stored.GameMaster, stored.Summarizer, stored.Author);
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
            _author = configuration.GetSection("LlmAuthor").Get<LlmProviderOptions>();
        }
        // Settings saved with "localhost" for LM Studio: 127.0.0.1 (and the web form recognizes the preset).
        _gameMaster = LlmPresets.PreferIpv4(_gameMaster);
        _summarizer = _summarizer is null ? null : LlmPresets.PreferIpv4(_summarizer);
        _author = _author is null ? null : LlmPresets.PreferIpv4(_author);
    }

    /// <summary>The game master's settings.</summary>
    public LlmProviderOptions Current => Get(ModelRole.GameMaster);

    /// <summary>Settings used for <paramref name="role"/> (the game master's when the role has none of its own).</summary>
    public LlmProviderOptions Get(ModelRole role)
    {
        lock (_lock)
            return Own(role) ?? _gameMaster;
    }

    /// <summary>True when <paramref name="role"/> has no settings of its own and uses the game master's.</summary>
    public bool UsesGameMaster(ModelRole role)
    {
        lock (_lock)
            return role != ModelRole.GameMaster && Own(role) is null;
    }

    private LlmProviderOptions? Own(ModelRole role) => role switch
    {
        ModelRole.Summarizer => _summarizer,
        ModelRole.Author => _author,
        _ => _gameMaster,
    };

    public void Update(LlmProviderOptions options) => Update(ModelRole.GameMaster, options);

    /// <param name="options">Null for the summarizer or the author: use the game master's settings.</param>
    public void Update(ModelRole role, LlmProviderOptions? options)
    {
        options = options is null ? null : LlmPresets.PreferIpv4(options);
        lock (_lock)
        {
            switch (role)
            {
                case ModelRole.GameMaster:
                    _gameMaster = options ?? throw new ArgumentNullException(nameof(options), "The game master needs settings.");
                    break;
                case ModelRole.Summarizer:
                    _summarizer = options;
                    break;
                default:
                    _author = options;
                    break;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            File.WriteAllText(_filePath, JsonSerializer.Serialize(new StoredSettings(_gameMaster, _summarizer, _author), JsonOptions));
        }
    }
}
