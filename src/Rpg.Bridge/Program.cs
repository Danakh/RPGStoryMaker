using Avalonia;

namespace Rpg.Bridge;

internal static class Program
{
    /// <summary>The GitHub repository Soroto is published from (owner/name): releases, update notice.</summary>
    public const string Repository = "Danakh/RPGStoryMaker";

    [STAThread]
    public static void Main(string[] args) => Rpg.Desktop.ErrorLog.Run("bridge", () => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args));

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
