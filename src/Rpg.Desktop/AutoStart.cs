using System.Security;
using Microsoft.Win32;

namespace Rpg.Desktop;

/// <summary>
/// Starting a desktop application with the user's session, minimized in the notification area: Windows = the current user's
/// "Run" key, Linux = an XDG autostart entry (~/.config/autostart), macOS = a launch agent (~/Library/LaunchAgents).
/// </summary>
/// <param name="name">Shown name ("Soroto Server").</param>
/// <param name="id">File and key name, without spaces ("soroto-server").</param>
/// <param name="executable">The program to start (default: this one).</param>
/// <param name="home">The user's home folder (tests).</param>
public sealed class AutoStart(string name, string id, string? executable = null, string? home = null)
{
    public const string MinimizedArgument = "--minimized";

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private string Executable => executable ?? Environment.ProcessPath ?? "";

    private string Home => home ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static bool IsSupported => OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS();

    /// <summary>
    /// Only a published release may start with the session: a development build started at login would run from its bin folder
    /// (hidden in the notification area) and lock its DLLs for the next build. It can still be turned off.
    /// </summary>
    public static bool CanEnable => !Rpg.Contracts.SorotoVersion.IsDevelopment;

    /// <summary>The Linux autostart entry.</summary>
    public string DesktopEntryPath => Path.Combine(Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } config && home is null
        ? config : Path.Combine(Home, ".config"), "autostart", $"{id}.desktop");

    /// <summary>The macOS launch agent.</summary>
    public string LaunchAgentPath => Path.Combine(Home, "Library", "LaunchAgents", $"org.soroto.{id}.plist");

    public bool IsEnabled
    {
        get
        {
            if (OperatingSystem.IsWindows() && home is null)
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(name) is string command && command.Contains(Executable, StringComparison.OrdinalIgnoreCase);
            }
            var file = OperatingSystem.IsMacOS() ? LaunchAgentPath : DesktopEntryPath;
            return File.Exists(file) && File.ReadAllText(file).Contains(Executable, StringComparison.Ordinal);
        }
    }

    public void Set(bool enabled)
    {
        if (OperatingSystem.IsWindows() && home is null)
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled)
                key.SetValue(name, $"\"{Executable}\" {MinimizedArgument}");
            else
                key.DeleteValue(name, throwOnMissingValue: false);
            return;
        }
        var (path, content) = OperatingSystem.IsMacOS() ? (LaunchAgentPath, LaunchAgent()) : (DesktopEntryPath, DesktopEntry());
        if (!enabled)
        {
            File.Delete(path);
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    /// <summary>XDG autostart entry (freedesktop.org Desktop Entry).</summary>
    public string DesktopEntry() => $"""
        [Desktop Entry]
        Type=Application
        Name={name}
        Exec="{Executable.Replace("\"", "\\\"", StringComparison.Ordinal)}" {MinimizedArgument}
        Terminal=false
        X-GNOME-Autostart-enabled=true

        """;

    /// <summary>launchd agent run at login.</summary>
    public string LaunchAgent() => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
          <key>Label</key><string>org.soroto.{id}</string>
          <key>ProgramArguments</key>
          <array><string>{SecurityElement.Escape(Executable)}</string><string>{MinimizedArgument}</string></array>
          <key>RunAtLoad</key><true/>
        </dict>
        </plist>

        """;
}
