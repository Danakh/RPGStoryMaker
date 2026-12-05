using Avalonia;

namespace Rpg.Local;

internal static class Program
{
    /// <summary>The GitHub repository Soroto is published from (owner/name): online demo, releases.</summary>
    public const string Repository = "Danakh/RPGStoryMaker";

    /// <summary>One Soroto per user session: a second launch opens the browser on the running one and stops.</summary>
    private const string InstanceName = "Soroto-local-single-instance";

    [STAThread]
    public static void Main(string[] args)
    {
        using var instance = new Mutex(initiallyOwned: true, InstanceName, out bool first);
        if (!first)
        {
            if (LocalServer.RunningAddress() is { } address)
                LocalServer.OpenBrowser(address);
            return;
        }
        App.Arguments = args;
        Rpg.Desktop.ErrorLog.Run("local", () => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args));
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
