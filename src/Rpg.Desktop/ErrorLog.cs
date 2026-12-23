using Rpg.AI.Configuration;
using Avalonia.Threading;

namespace Rpg.Desktop;

/// <summary>
/// Safety net of the desktop applications: an unexpected error in the interface is written to
/// %APPDATA%\Soroto\&lt;application&gt;\errors.log (and shown by what <see cref="Install"/> is given) instead of closing the application.
/// An error that does close it (another thread, the window procedure) is still written there first.
/// </summary>
public static class ErrorLog
{
    public static string PathOf(string application) => Path.Combine(JsonFile<object>.ApplicationFolder(application), "errors.log");

    /// <summary>Writes the error to the application's errors.log; never throws.</summary>
    public static void Record(string application, Exception error, string? context = null)
    {
        try
        {
            var path = PathOf(application);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {context}{(context is null ? "" : " ")}{error}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nowhere to write.
        }
    }

    public static void Install(string application, Action<string>? show = null)
    {
        void Report(Exception error)
        {
            Record(application, error);
            show?.Invoke($"[{application}] Unexpected error (details in {PathOf(application)}): {error.Message}");
        }
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Report(e.Exception);
            e.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Report(e.Exception);
            e.SetObserved();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception error)
                Record(application, error, "FATAL (the application closes):");
        };
    }

    /// <summary>Runs the application's main loop; an error escaping it is written to errors.log before the crash.</summary>
    public static void Run(string application, Action main)
    {
        try
        {
            main();
        }
        catch (Exception ex)
        {
            Record(application, ex, "FATAL (the application closes):");
            throw;
        }
    }
}
