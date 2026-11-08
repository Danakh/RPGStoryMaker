using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Themes.Fluent;
using Rpg.Desktop;

namespace Rpg.ServerManager;

/// <summary>
/// ORACLE Server: one window and an icon in the notification area (minimized, the window hides there; "--minimized" starts it
/// there, for the start with Windows). Quitting — closing the window or the icon's menu — stops the game server.
/// </summary>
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
            var icon = new WindowIcon(AssetLoader.Open(new Uri("avares://oracle-server/Assets/oracle.png")));
            var window = new MainWindow(settings, file, language) { Icon = icon };
            // An unexpected error goes to the log and errors.log instead of closing the application (and stopping the server).
            ErrorLog.Install("server", window.Log);
            bool minimized = args.Contains(AutoStart.MinimizedArgument);
            if (!minimized)
                desktop.MainWindow = window;
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            window.Closed += (_, _) => desktop.Shutdown();

            var show = new NativeMenuItem();
            var quit = new NativeMenuItem();
            void Translate()
            {
                show.Header = language.T("Afficher ORACLE Server", "Show ORACLE Server");
                quit.Header = language.T("Quitter (arrête le serveur)", "Quit (stops the server)");
            }
            Translate();
            language.Changed += Translate;
            show.Click += (_, _) => window.ShowFromTray();
            quit.Click += (_, _) => window.Close();
            var tray = new TrayIcon { Icon = icon, ToolTipText = "ORACLE Server", Menu = [show, quit] };
            tray.Clicked += (_, _) => window.ShowFromTray();
            TrayIcon.SetIcons(this, [tray]);
            _ = window.StartupAsync();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
