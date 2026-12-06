using Rpg.AI.Configuration;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Themes.Fluent;
using Rpg.Desktop;

namespace Rpg.Bridge;

/// <summary>The bridge application: one window, an icon in the notification area (the window hides there when minimized).</summary>
public sealed class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Default;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // An unexpected error goes to errors.log instead of closing the application.
            ErrorLog.Install("bridge");
            var client = new BridgeClient(BridgeSettings.File(), BridgeSettings.Secrets());
            var language = new DesktopLanguage(client.Settings.Language is { Length: > 0 } code ? code : null);
            client.Language = language.Current;
            var icon = new WindowIcon(AssetLoader.Open(new Uri("avares://soroto-bridge/Assets/soroto.png")));
            var updates = new UpdateCheck(new JsonFile<UpdateState>(Path.Combine(JsonFile<UpdateState>.ApplicationFolder("bridge"), "update.json")),
                Program.Repository, BridgeClient.ApplicationVersion, () => new HttpClient());
            var page = new PageServer(client);
            var window = new MainWindow(client, language, updates, page) { Icon = icon };
            desktop.MainWindow = window;
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            var show = new NativeMenuItem();
            var quit = new NativeMenuItem();
            void Translate()
            {
                show.Header = language.T("Afficher le pont Soroto", "Show the Soroto bridge");
                quit.Header = language.T("Quitter", "Quit");
            }
            Translate();
            language.Changed += Translate;
            show.Click += (_, _) => window.ShowFromTray();
            quit.Click += async (_, _) =>
            {
                page.Dispose();
                await client.DisposeAsync();
                desktop.Shutdown();
            };
            var tray = new TrayIcon { Icon = icon, ToolTipText = "Soroto bridge", Menu = [show, quit] };
            tray.Clicked += (_, _) => window.ShowFromTray();
            TrayIcon.SetIcons(this, [tray]);
            window.Closed += async (_, _) =>
            {
                page.Dispose();
                await client.DisposeAsync();
                desktop.Shutdown();
            };
            _ = window.StartAsync();
            _ = updates.CheckAsync(DateTimeOffset.Now);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
