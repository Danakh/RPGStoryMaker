using Avalonia;

namespace Rpg.Bridge;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) => Rpg.Desktop.ErrorLog.Run("bridge", () => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args));

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
