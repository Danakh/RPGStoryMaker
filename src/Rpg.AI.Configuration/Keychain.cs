using System.Diagnostics;

namespace Rpg.AI.Configuration;

/// <summary>
/// The system keychain outside Windows, through its command-line tool: macOS Keychain (<c>security</c>), Linux Secret Service
/// (<c>secret-tool</c>, GNOME Keyring or KWallet). Holds the key <see cref="SecretProtector"/> encrypts with; when the tool is
/// missing or refuses (no keyring unlocked, a server without a session), the key stays in a file of the application folder
/// readable by the user only.
/// </summary>
public interface IKeychain
{
    /// <summary>The stored secret, or null (missing, or no keychain).</summary>
    string? Read(string account);

    /// <summary>Stores the secret; false when no keychain could take it.</summary>
    bool Write(string account, string secret);
}

public sealed class SystemKeychain : IKeychain
{
    private const string Service = "Soroto";

    public static IKeychain? ForThisSystem() => OperatingSystem.IsMacOS() || OperatingSystem.IsLinux() ? new SystemKeychain() : null;

    public string? Read(string account) => OperatingSystem.IsMacOS()
        ? Run("security", ["find-generic-password", "-s", Service, "-a", account, "-w"])
        : Run("secret-tool", ["lookup", "service", Service, "account", account]);

    public bool Write(string account, string secret) => OperatingSystem.IsMacOS()
        ? Run("security", ["add-generic-password", "-U", "-s", Service, "-a", account, "-w", secret]) is not null
        : Run("secret-tool", ["store", $"--label=Soroto ({account})", "service", Service, "account", account], input: secret) is not null;

    /// <summary>The trimmed standard output, or null when the tool is missing, fails or takes too long.</summary>
    internal static string? Run(string tool, IReadOnlyList<string> arguments, string? input = null)
    {
        try
        {
            var start = new ProcessStartInfo(tool)
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var argument in arguments)
                start.ArgumentList.Add(argument);
            using var process = Process.Start(start);
            if (process is null)
                return null;
            if (input is not null)
                process.StandardInput.Write(input);
            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(TimeSpan.FromSeconds(10)))
            {
                process.Kill(entireProcessTree: true);
                return null;
            }
            return process.ExitCode == 0 ? output.Result.Trim() : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }
}
