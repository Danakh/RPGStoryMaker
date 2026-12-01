using Avalonia;

namespace Rpg.Local;

internal static class Program
{
    /// <summary>One ORACLE per user session: a second launch opens the browser on the running one and stops.</summary>
    private const string InstanceName = "ORACLE-local-single-instance";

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
