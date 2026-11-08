using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;

namespace Rpg.Desktop.Tests;

/// <summary>Minimized, a window hides (after the minimizing, not during it); the tray icon shows it back, again and again.</summary>
public sealed class TrayMinimizeTests
{
    [AvaloniaFact]
    public void Minimizing_HidesTheWindow_AndTheTrayShowsItBack()
    {
        var window = new Window();
        TrayMinimize.Install(window);
        window.Show();
        for (int round = 0; round < 3; round++)
        {
            window.WindowState = WindowState.Minimized;
            Assert.True(window.IsVisible); // not hidden while the minimizing is handled
            Dispatcher.UIThread.RunJobs();
            Assert.False(window.IsVisible);

            TrayMinimize.ShowBack(window);
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.IsVisible);
            Assert.Equal(WindowState.Normal, window.WindowState);
        }
        window.Close();
    }
}
