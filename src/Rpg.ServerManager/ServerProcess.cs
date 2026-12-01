using Rpg.AI.Configuration;
using System.Diagnostics;
using System.Net.Http.Json;
using Rpg.Contracts;

namespace Rpg.ServerManager;

/// <summary>
/// Publishes Rpg.Server (Release) and runs it as a child process, its output kept as a log. Stopping kills the process tree.
/// </summary>
public sealed class ServerProcess(ManagerSettings settings, SecretProtector? secrets = null) : IDisposable
{
    private const int MaxLogLines = 3000;
    private readonly List<string> _log = [];
    private Process? _process;

    public event Action? Changed;

    /// <summary>A line was added to the log.</summary>
    public event Action<string>? Logged;

    public bool IsRunning => _process is { HasExited: false };

    public bool IsPublishing { get; private set; }

    public IReadOnlyList<string> Log
    {
        get
        {
            lock (_log)
                return [.. _log];
        }
    }

    /// <summary>Adds a line of ORACLE Server itself to the log (window and file).</summary>
    public void Note(string line) => Write(line);

    private void Write(string line)
    {
        lock (_log)
        {
            _log.Add(line);
            if (_log.Count > MaxLogLines)
                _log.RemoveRange(0, _log.Count - MaxLogLines);
            // Kept on disk too, one file per day (publish\data\logs): connections, errors, publications.
            try
            {
                Directory.CreateDirectory(settings.LogFolder);
                File.AppendAllText(Path.Combine(settings.LogFolder, $"server-{DateTime.Now:yyyy-MM-dd}.log"), $"{DateTime.Now:HH:mm:ss} {line}{Environment.NewLine}");
            }
            catch (IOException)
            {
                // The window still shows it.
            }
            catch (UnauthorizedAccessException)
            {
                // The window still shows it.
            }
        }
        Logged?.Invoke(line);
    }

    /// <summary>The repository's current commit (git rev-parse HEAD), or null without git.</summary>
    public async Task<string?> CurrentCommitAsync()
    {
        var (code, output) = await RunAsync("git", ["rev-parse", "HEAD"], settings.RepositoryRoot, log: false);
        return code == 0 ? output.Trim() : null;
    }

    /// <summary>Whether the sources changed since the last publication (another commit, or never published).</summary>
    public async Task<bool> NeedsPublishingAsync() =>
        !File.Exists(settings.ServerExecutable) || await CurrentCommitAsync() is not { } commit || commit != settings.LastPublishedCommit;

    /// <summary>dotnet publish of Rpg.Server into publish\server (the server must be stopped). Returns success.</summary>
    public async Task<bool> PublishAsync()
    {
        if (IsRunning)
        {
            Write("[ORACLE Server] Stop the server before publishing it.");
            return false;
        }
        if (IsPublishingBridge)
        {
            // Both builds share the libraries' obj folders.
            Write("[ORACLE Server] Wait for the bridge's publication to end.");
            return false;
        }
        IsPublishing = true;
        Changed?.Invoke();
        try
        {
            Write($"[ORACLE Server] Publishing Rpg.Server into {settings.PublishFolder}…");
            var (code, _) = await RunAsync("dotnet",
                ["publish", Path.Combine(settings.RepositoryRoot, "src", "Rpg.Server", "Rpg.Server.csproj"), "-c", "Release", "-o", settings.PublishFolder, "--nologo", "-v", "minimal"],
                settings.RepositoryRoot, log: true);
            if (code != 0)
            {
                Write($"[ORACLE Server] Publishing failed (exit code {code}).");
                return false;
            }
            settings.LastPublishedCommit = await CurrentCommitAsync() ?? "";
            Write("[ORACLE Server] Published.");
            return true;
        }
        finally
        {
            IsPublishing = false;
            Changed?.Invoke();
        }
    }

    /// <summary>The platforms the bridge is published for (those the server offers).</summary>
    public static readonly IReadOnlyList<string> BridgePlatforms = ["win-x64", "linux-x64", "osx-x64", "osx-arm64"];

    public bool IsPublishingBridge { get; private set; }

    /// <summary>The bridge's executable for a platform in a folder of builds.</summary>
    public static string BridgeExecutable(string folder, string platform) =>
        Path.Combine(folder, platform, platform.StartsWith("win", StringComparison.Ordinal) ? "oracle-bridge.exe" : "oracle-bridge");

    /// <summary>The builds found in publish\bridge: platform, file and its date.</summary>
    public static IReadOnlyList<(string Platform, FileInfo File)> BridgeBuilds(ManagerSettings settings) =>
        [.. BridgePlatforms.Select(p => (p, new FileInfo(BridgeExecutable(settings.BridgeFolder, p)))).Where(b => b.Item2.Exists)];

    /// <summary>Whether the bridge should be published again: a build is missing, or the sources changed since its publication.</summary>
    public async Task<bool> BridgeNeedsPublishingAsync() =>
        BridgeBuilds(settings).Count < BridgePlatforms.Count || await CurrentCommitAsync() is not { } commit || commit != settings.LastBridgeCommit;

    /// <summary>
    /// dotnet publish of the bridge (self-contained single file) for each platform into publish\bridge\&lt;platform&gt;, where the
    /// server finds it on every request: no restart. Each build goes to a staging folder first and replaces the previous one only
    /// once complete, so a player never downloads half a file. Returns success (every platform).
    /// </summary>
    public async Task<bool> PublishBridgeAsync(IReadOnlyList<string>? platforms = null)
    {
        if (IsPublishingBridge || IsPublishing)
        {
            Write("[ORACLE Server] A publication is already running.");
            return false;
        }
        IsPublishingBridge = true;
        Changed?.Invoke();
        var staging = Path.Combine(settings.RepositoryRoot, "publish", "bridge-staging");
        try
        {
            var commit = await CurrentCommitAsync();
            bool ok = true;
            foreach (var platform in platforms ?? BridgePlatforms)
            {
                Write($"[ORACLE Server] Publishing the bridge for {platform}…");
                var output = Path.Combine(staging, platform);
                if (Directory.Exists(output))
                    Directory.Delete(output, recursive: true);
                var (code, _) = await RunAsync("dotnet",
                    ["publish", Path.Combine(settings.RepositoryRoot, "src", "Rpg.Bridge", "Rpg.Bridge.csproj"), "-c", "Release", "-r", platform,
                        "--self-contained", "true", "-p:PublishSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=true", "-p:DebugType=None",
                        "-o", output, "--nologo", "-v", "minimal"],
                    settings.RepositoryRoot, log: true);
                if (code != 0 || !File.Exists(BridgeExecutable(staging, platform)))
                {
                    Write($"[ORACLE Server] Publishing the bridge for {platform} failed (exit code {code}).");
                    ok = false;
                    continue;
                }
                var target = Path.Combine(settings.BridgeFolder, platform);
                try
                {
                    if (Directory.Exists(target))
                        Directory.Delete(target, recursive: true);
                    Directory.CreateDirectory(settings.BridgeFolder);
                    Directory.Move(output, target);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // A download in progress keeps the file open: try again later.
                    Write($"[ORACLE Server] Cannot replace the bridge for {platform} (file in use?): {ex.Message}");
                    ok = false;
                }
            }
            if (ok && commit is not null && (platforms is null || platforms.Count == BridgePlatforms.Count))
                settings.LastBridgeCommit = commit;
            Write(ok ? $"[ORACLE Server] Bridge published into {settings.BridgeFolder}." : "[ORACLE Server] The bridge was not published for every platform.");
            return ok;
        }
        finally
        {
            try
            {
                if (Directory.Exists(staging))
                    Directory.Delete(staging, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Cleaned up by the next publication.
            }
            IsPublishingBridge = false;
            Changed?.Invoke();
        }
    }

    /// <summary>Starts the published server on every interface at the port; returns false when it is missing.</summary>
    public bool Start()
    {
        if (IsRunning)
            return true;
        if (!File.Exists(settings.ServerExecutable))
        {
            Write("[ORACLE Server] The server is not published yet.");
            return false;
        }
        var start = new ProcessStartInfo(settings.ServerExecutable)
        {
            WorkingDirectory = settings.PublishFolder,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var argument in Arguments(settings))
            start.ArgumentList.Add(argument);
        // Production whatever the machine's settings (another app may set ASPNETCORE_ENVIRONMENT).
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        if (settings.UsesHttps && secrets?.Unprotect(settings.ProtectedCertificatePassword) is { } password)
            start.Environment["Kestrel__Certificates__Default__Password"] = password;
        var process = new Process { StartInfo = start, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) Write(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) Write(e.Data); };
        process.Exited += (_, _) =>
        {
            Write($"[ORACLE Server] Server stopped (exit code {process.ExitCode}).");
            Changed?.Invoke();
        };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        _process = process;
        Write($"[ORACLE Server] Server started on port {settings.Port}.");
        Changed?.Invoke();
        return true;
    }

    /// <summary>The server's command line: address, saves, database and its settings files kept in publish\data.</summary>
    public static IReadOnlyList<string> Arguments(ManagerSettings settings)
    {
        var urls = $"http://0.0.0.0:{settings.Port}" + (settings.UsesHttps ? $";https://0.0.0.0:{settings.HttpsPort}" : "");
        var arguments = new List<string>
        {
            "--urls", urls,
            "--contentRoot", settings.PublishFolder,
            "--Saves", settings.SavesPath,
            "--Database", settings.DatabasePath,
            "--AdminSettingsFile", Path.Combine(settings.DataFolder, "admin-settings.json"),
            "--BridgeDownloads", settings.BridgeFolder,
        };
        if (settings.UsesHttps)
            // The certificate's password goes through the environment (not visible in the process list): see Start.
            arguments.AddRange(["--Kestrel:Certificates:Default:Path", settings.CertificatePath.Trim(), "--HttpsRedirect", "true", "--https_port", settings.HttpsPort.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        if (settings.KnownProxies.Trim().Length > 0)
            arguments.AddRange(["--ForwardedHeaders:KnownProxies", settings.KnownProxies.Trim()]);
        return arguments;
    }

    public async Task StopAsync()
    {
        if (_process is not { } process || process.HasExited)
            return;
        Write("[ORACLE Server] Stopping the server…");
        process.Kill(entireProcessTree: true);
        await process.WaitForExitAsync();
        Changed?.Invoke();
    }

    /// <summary>The state of the running server (players, bridges), through its local management route.</summary>
    public async Task<ManagerStatusDto?> StatusAsync(string managementKey)
    {
        if (!IsRunning)
            return null;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{settings.Port}/api/manager/status");
            request.Headers.Add("X-Oracle-Manager", managementKey);
            using var response = await http.SendAsync(request);
            return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<ManagerStatusDto>() : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>The last recorded model calls (while the trace is on), newest first; null when the server does not answer.</summary>
    public async Task<IReadOnlyList<ManagerTraceDto>?> TraceAsync(string managementKey)
    {
        if (!IsRunning)
            return null;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{settings.Port}/api/manager/trace");
            request.Headers.Add("X-Oracle-Manager", managementKey);
            using var response = await http.SendAsync(request);
            return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<List<ManagerTraceDto>>() : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>Turns the record of the model calls on or off; false when the server does not answer.</summary>
    public async Task<bool> SetTraceAsync(string managementKey, bool on)
    {
        if (!IsRunning)
            return false;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            using var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{settings.Port}/api/manager/trace")
            {
                Content = JsonContent.Create(new AdminSettingsDto(on)),
            };
            request.Headers.Add("X-Oracle-Manager", managementKey);
            using var response = await http.SendAsync(request);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return false;
        }
    }

    /// <summary>The Windows firewall rule letting players reach the port (to run as administrator).</summary>
    public static string FirewallCommand(int port) =>
        $"netsh advfirewall firewall add rule name=\"ORACLE (TCP {port})\" dir=in action=allow protocol=TCP localport={port}";

    /// <summary>Creates the firewall rule with elevated rights (Windows asks the user). Returns false when refused.</summary>
    public static bool CreateFirewallRule(int port)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("netsh",
                $"advfirewall firewall add rule name=\"ORACLE (TCP {port})\" dir=in action=allow protocol=TCP localport={port}")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            process?.WaitForExit();
            return process?.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private async Task<(int Code, string Output)> RunAsync(string command, IReadOnlyList<string> arguments, string directory, bool log)
    {
        var start = new ProcessStartInfo(command)
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        // English messages from dotnet and git: no accented characters to garble through the console code page.
        start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        start.Environment["LANG"] = "en_US.UTF-8";
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        try
        {
            using var process = new Process { StartInfo = start };
            var output = new System.Text.StringBuilder();
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data is null)
                    return;
                output.AppendLine(e.Data);
                if (log)
                    Write(e.Data);
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is not null && log)
                    Write(e.Data);
            };
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            await process.WaitForExitAsync();
            return (process.ExitCode, output.ToString());
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            if (log)
                Write($"[ORACLE Server] Cannot run {command}: {ex.Message}");
            return (-1, "");
        }
    }

    public void Dispose()
    {
        if (_process is { HasExited: false } process)
            process.Kill(entireProcessTree: true);
        _process?.Dispose();
    }
}
