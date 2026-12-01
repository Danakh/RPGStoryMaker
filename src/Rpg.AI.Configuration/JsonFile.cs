using System.Text.Json;

namespace Rpg.AI.Configuration;

/// <summary>A settings file of a desktop application, in JSON, written atomically (temporary file then move).</summary>
public sealed class JsonFile<T>(string path) where T : class, new()
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public string Path { get; } = path;

    /// <summary>The application folder of the user: %APPDATA%\ORACLE\&lt;application&gt; (or ~/.config/ORACLE/…).</summary>
    public static string ApplicationFolder(string application) =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ORACLE", application);

    /// <summary>The saved settings, or new ones when the file is missing or damaged.</summary>
    public T Load()
    {
        try
        {
            return File.Exists(Path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(Path), Options) ?? new T() : new T();
        }
        catch (JsonException)
        {
            return new T();
        }
    }

    public void Save(T value)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var temporary = Path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(value, Options));
        File.Move(temporary, Path, overwrite: true);
    }
}
