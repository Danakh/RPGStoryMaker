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
        var start = new AutoStart("ORACLE", "oracle", "/opt/oracle/oracle", _home);
        Assert.False(start.IsEnabled);
        start.Set(true);
        Assert.True(start.IsEnabled);
        var entry = File.ReadAllText(start.DesktopEntryPath);
        Assert.Contains("Exec=\"/opt/oracle/oracle\" --minimized", entry);
        Assert.StartsWith(Path.Combine(_home, ".config", "autostart"), start.DesktopEntryPath);
        start.Set(false);
        Assert.False(start.IsEnabled);
    }

    [Fact]
    public void TheLaunchAgent_RunsAtLoad_WithEscapedPath()
    {
        var agent = new AutoStart("ORACLE", "oracle", "/Applications/ORACLE & co/oracle", _home).LaunchAgent();
        Assert.Contains("<string>/Applications/ORACLE &amp; co/oracle</string><string>--minimized</string>", agent);
        Assert.Contains("<key>RunAtLoad</key><true/>", agent);
        Assert.Contains("org.oracle.oracle", agent);
    }
}
