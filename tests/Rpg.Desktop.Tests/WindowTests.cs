using Rpg.AI.Configuration;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Themes.Fluent;
using Rpg.Bridge;
using Rpg.Desktop;
using Rpg.Localization;
using Rpg.ServerManager;

[assembly: AvaloniaTestApplication(typeof(Rpg.Desktop.Tests.TestApp))]

namespace Rpg.Desktop.Tests;

public sealed class TestApp : Application
{
    public override void Initialize() => Styles.Add(new FluentTheme());

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<TestApp>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
}

/// <summary>
/// The windows rebuild their content (language, state changes, database created…) while keeping some controls (fields, log,
/// lists): a rebuild must never fail, once the window is shown.
/// </summary>
public sealed class WindowTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "rpg-desktop-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    [AvaloniaFact]
    public void OracleServer_RebuildsItsTabs_WhenShown()
    {
        var file = new JsonFile<ManagerSettings>(Path.Combine(_folder, "server.json"));
        var settings = new ManagerSettings
        {
            RepositoryRoot = _folder,
            DatabasePath = Path.Combine(_folder, "data", "oracle.db"),
            SavesPath = Path.Combine(_folder, "saves"),
            Port = 7092,
        };
        var language = new DesktopLanguage("fr");
        var window = new Rpg.ServerManager.MainWindow(settings, file, language);
        window.Show();

        // What "Create the database" does, then a language change: both rebuild every tab.
        new Rpg.Server.Data.OracleDatabase(settings.DatabasePath).Migrate();
        language.Set(Language.English);
        language.Set(Language.French);
        window.Close();
    }

    [AvaloniaFact]
    public void TheBridge_RebuildsItsWindow_WhenShown()
    {
        var client = new BridgeClient(new JsonFile<BridgeSettings>(Path.Combine(_folder, "bridge.json")), new SecretProtector(_folder));
        var language = new DesktopLanguage("fr");
        var window = new Rpg.Bridge.MainWindow(client, language);
        window.Show();
        language.Set(Language.English);
        language.Set(Language.French);
        window.Close();
    }
}
