using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Themes.Fluent;
using Rpg.Desktop;

namespace Rpg.Local;

/// <summary>
/// ORACLE on this machine: starts the server, opens the browser (unless started with --minimized, e.g. with the computer), and
/// lives in the notification area: open ORACLE, the window (models, language), quit.
/// </summary>
public sealed class App : Application
{
    public static string[] Arguments { get; set; } = [];

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Default;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            ErrorLog.Install("local");
            var language = new DesktopLanguage();
            var icon = new WindowIcon(AssetLoader.Open(new Uri("avares://oracle/Assets/oracle.png")));
            var window = new MainWindow(language) { Icon = icon };
            desktop.MainWindow = window;
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            bool minimized = Arguments.Contains("--minimized");

            var open = new NativeMenuItem();
            var show = new NativeMenuItem();
            var quit = new NativeMenuItem();
            void Translate()
            {
                open.Header = language.T("Ouvrir ORACLE", "Open ORACLE");
                show.Header = language.T("Modèles et réglages", "Models and settings");
                quit.Header = language.T("Quitter", "Quit");
            }
            Translate();
            language.Changed += Translate;
            open.Click += (_, _) => window.OpenBrowser();
            show.Click += (_, _) => window.ShowFromTray();
            async Task QuitAsync()
            {
                await window.StopAsync();
                desktop.Shutdown();
            }
            quit.Click += async (_, _) => await QuitAsync();
            var tray = new TrayIcon { Icon = icon, ToolTipText = "ORACLE", Menu = [open, show, quit] };
            tray.Clicked += (_, _) => window.OpenBrowser();
            TrayIcon.SetIcons(this, [tray]);
            // Closing the window keeps ORACLE running in the notification area.
            window.Closing += (_, e) =>
            {
                if (!window.Stopping)
                {
                    e.Cancel = true;
                    window.Hide();
                }
            };
            if (!minimized)
                window.Show();
            _ = window.StartAsync(Arguments, openBrowser: !minimized);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
