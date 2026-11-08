using Avalonia;

namespace Rpg.ServerManager;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) => Rpg.Desktop.ErrorLog.Run("server", () => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args));

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
