using System.Text.Json;
using System.Text.Json.Serialization;
using Rpg.AI;

namespace Rpg.Server;

/// <summary>
/// Current LLM connection settings. Defaults come from the "Llm" configuration section;
/// changes made from the UI are persisted to data/llm-settings.json (gitignored, may contain an API key).
/// </summary>
public sealed class LlmSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _filePath;
    private readonly Lock _lock = new();
    private LlmProviderOptions _current;

    public LlmSettingsStore(IConfiguration configuration, IWebHostEnvironment environment)
    {
        _filePath = Path.Combine(environment.ContentRootPath, "data", "llm-settings.json");
        _current = File.Exists(_filePath)
            ? JsonSerializer.Deserialize<LlmProviderOptions>(File.ReadAllText(_filePath), JsonOptions) ?? new()
            : configuration.GetSection("Llm").Get<LlmProviderOptions>() ?? new();
    }

    public LlmProviderOptions Current
    {
        get
        {
            lock (_lock)
                return _current;
        }
    }

    public void Update(LlmProviderOptions options)
    {
        lock (_lock)
        {
            _current = options;
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            File.WriteAllText(_filePath, JsonSerializer.Serialize(options, JsonOptions));
        }
    }
}
