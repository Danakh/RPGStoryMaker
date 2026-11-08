using Avalonia.Threading;

namespace Rpg.Desktop;

/// <summary>
/// Safety net of the desktop applications: an unexpected error in the interface is written to
/// %APPDATA%\ORACLE\&lt;application&gt;\errors.log (and shown through <paramref name="show"/>) instead of closing the application.
/// </summary>
public static class ErrorLog
{
    public static void Install(string application, Action<string>? show = null)
    {
        var path = Path.Combine(JsonFile<object>.ApplicationFolder(application), "errors.log");
        void Record(Exception error)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {error}{Environment.NewLine}{Environment.NewLine}");
            }
            catch (IOException)
            {
                // Nowhere to write: still shown below.
            }
            show?.Invoke($"[{application}] Unexpected error (details in {path}): {error.Message}");
        }
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Record(e.Exception);
            e.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Record(e.Exception);
            e.SetObserved();
        };
    }
}
