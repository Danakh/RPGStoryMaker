using Avalonia.Controls;
using Avalonia.Threading;

namespace Rpg.Desktop;

/// <summary>
/// The desktop applications live in the notification area: minimized, their window hides (only the tray icon stays) and the
/// icon shows it back. The hiding is posted after the minimizing, never done while Windows is still handling it: hiding the
/// window from inside its own minimize message re-entered the window procedure.
/// </summary>
public static class TrayMinimize
{
    public static void Install(Window window) =>
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == Window.WindowStateProperty && window.WindowState == WindowState.Minimized)
                Dispatcher.UIThread.Post(() =>
                {
                    if (window.WindowState == WindowState.Minimized && window.IsVisible)
                        window.Hide();
                }, DispatcherPriority.Background);
        };

    public static void ShowBack(Window window)
    {
        window.Show();
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;
        window.Activate();
    }
}
