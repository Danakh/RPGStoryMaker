using Rpg.Desktop;

namespace Rpg.Desktop.Tests;

/// <summary>Start with the session outside Windows: an XDG autostart entry (Linux), a launch agent (macOS).</summary>
public sealed class AutoStartTests : IDisposable
{
    private readonly string _home = Path.Combine(Path.GetTempPath(), "rpg-autostart-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_home))
            Directory.Delete(_home, recursive: true);
    }

    [Fact]
    public void TheEntry_StartsTheProgramMinimized_AndIsRemovedWhenTurnedOff()
    {
        if (OperatingSystem.IsMacOS())
            return;
        var start = new AutoStart("Soroto", "soroto", "/opt/soroto/soroto", _home);
        Assert.False(start.IsEnabled);
        start.Set(true);
        Assert.True(start.IsEnabled);
        var entry = File.ReadAllText(start.DesktopEntryPath);
        Assert.Contains("Exec=\"/opt/soroto/soroto\" --minimized", entry);
        Assert.StartsWith(Path.Combine(_home, ".config", "autostart"), start.DesktopEntryPath);
        start.Set(false);
        Assert.False(start.IsEnabled);
    }

    [Fact]
    public void TheLaunchAgent_RunsAtLoad_WithEscapedPath()
    {
        var agent = new AutoStart("Soroto", "soroto", "/Applications/Soroto & co/soroto", _home).LaunchAgent();
        Assert.Contains("<string>/Applications/Soroto &amp; co/soroto</string><string>--minimized</string>", agent);
        Assert.Contains("<key>RunAtLoad</key><true/>", agent);
        Assert.Contains("org.soroto.soroto", agent);
    }
}
