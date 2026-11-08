using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Themes.Fluent;
using Rpg.Desktop;

namespace Rpg.ServerManager;

/// <summary>ORACLE Server: one window; closing it stops the server it runs.</summary>
public sealed class App : Application
{
    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var file = ManagerSettings.File();
            var settings = file.Load().WithDefaults();
            // "--port N" (updateLaunch.bat) sets the port for good.
            var args = desktop.Args ?? [];
            var portIndex = Array.IndexOf(args, "--port");
            if (portIndex >= 0 && portIndex + 1 < args.Length && int.TryParse(args[portIndex + 1], out var port) && port is > 0 and < 65536)
                settings.Port = port;
            file.Save(settings);
            var language = new DesktopLanguage(settings.Language is { Length: > 0 } code ? code : null);
            var window = new MainWindow(settings, file, language)
            {
                Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://oracle-server/Assets/oracle.png"))),
            };
            desktop.MainWindow = window;
            _ = window.StartupAsync();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
