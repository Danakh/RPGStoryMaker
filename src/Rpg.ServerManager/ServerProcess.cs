using System.Diagnostics;
using System.Net.Http.Json;
using Rpg.Contracts;

namespace Rpg.ServerManager;

/// <summary>
/// Publishes Rpg.Server (Release) and runs it as a child process, its output kept as a log. Stopping kills the process tree.
/// </summary>
public sealed class ServerProcess(ManagerSettings settings, Rpg.Desktop.SecretProtector? secrets = null) : IDisposable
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
            "--BridgeDownloads", Path.Combine(settings.RepositoryRoot, "publish", "bridge"),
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
