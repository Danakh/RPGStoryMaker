using Avalonia;

namespace Rpg.Bridge;

internal static class Program
{
    /// <summary>Soroto's site: the page, and the packages of each release (<c>downloads/</c>, update notice).</summary>
    public const string Site = "http://www.ratzngodz.fr/soroto/";

    [STAThread]
    public static void Main(string[] args) => Rpg.Desktop.ErrorLog.Run("bridge", () => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args));

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
