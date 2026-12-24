using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using Rpg.AI;

namespace Rpg.Server;

/// <summary>stable-diffusion.cpp on this machine: its server and its model folder.</summary>
public sealed record ImageServerInstall(string Executable, string Models)
{
    private static string FileName => OperatingSystem.IsWindows() ? "sd-server.exe" : "sd-server";

    /// <summary>Finds sd-server in a folder (itself or its <c>bin</c>) and its <c>models</c> (next to it or one level up); null when one is missing.</summary>
    public static ImageServerInstall? Locate(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder))
            return null;
        var executable = new[] { folder, Path.Combine(folder, "bin") }.Select(f => Path.Combine(f, FileName)).FirstOrDefault(File.Exists);
        var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(folder));
        var models = new[] { folder, parent }.OfType<string>().Select(f => Path.Combine(f, "models")).FirstOrDefault(Directory.Exists);
        return executable is null || models is null ? null : new(executable, models);
    }

    /// <summary>Looks for it where it is likely to be: an sd-server running now, the PATH, the folder the image assistant suggests.</summary>
    public static string? Detect()
    {
        var candidates = new List<string?>();
        foreach (var process in Process.GetProcessesByName("sd-server"))
            using (process)
                try
                {
                    candidates.Add(Path.GetDirectoryName(process.MainModule?.FileName));
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                {
                    // Another user's, or just ended.
                }
        candidates.Add(Path.GetDirectoryName(CommandLocator.Find("sd-server")));
        if (OperatingSystem.IsWindows())
            candidates.Add(@"C:\sd.cpp");
        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "sd.cpp"));
        return candidates.OfType<string>().FirstOrDefault(f => Locate(f) is not null);
    }
}

/// <summary>
/// Local mode: the sd-server Soroto starts itself (<see cref="EnsureAsync"/>, before each use: one that stopped is started again)
/// and stops when it quits. It starts without a model: each drawing names its recipe, and the weights leave the graphics card
/// soon after, so that LM Studio or Ollama can have it back. One already answering at the address (started by hand) is used as is.
/// </summary>
public sealed class LocalImageServer(IReadOnlyList<string> origins) : IDisposable
{
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(30);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Queue<string> _output = new();
    private Process? _process;
    private int _port;
    private bool _disposed;

    /// <summary>True while the sd-server started by Soroto runs.</summary>
    public bool IsRunning => _process is { HasExited: false };

    /// <summary>
    /// The command line. No drawing setting here: given at start, they would replace those of every recipe. A model unused for
    /// <c>--weight-residency-ttl</c> seconds leaves the graphics card: a few seconds when the chat models share it (long enough
    /// to keep it between the pictures of a series), ten minutes otherwise.
    /// </summary>
    public static IReadOnlyList<string> Arguments(ImageServerInstall install, int port, bool sharedGpu, IReadOnlyList<string> origins)
    {
        List<string> arguments =
        [
            "--model-dir", install.Models, "--listen-port", port.ToString(CultureInfo.InvariantCulture),
            "--weight-residency-ttl", sharedGpu ? "3" : "600",
        ];
        if (origins.Count > 0)
            arguments.AddRange(["--cors-origins", string.Join(',', origins)]);
        return arguments;
    }

    /// <summary>Makes sure an image server answers on the port of this machine, starting sd-server when none does.</summary>
    /// <exception cref="LlmException">It could not be started, or stopped at once.</exception>
    public async Task EnsureAsync(ImageServerInstall install, int port, bool sharedGpu, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (await AnswersAsync(port, cancellationToken))
                return;
            // Ours is on another port (the address changed), or no longer listens.
            Kill();
            var process = Start(install, port, sharedGpu);
            var clock = Stopwatch.StartNew();
            while (!await AnswersAsync(port, cancellationToken))
            {
                if (process.HasExited)
                    throw Failed(LastOutput() is { Length: > 0 } output ? output : $"exit code {process.ExitCode}");
                if (clock.Elapsed > StartTimeout)
                {
                    Kill();
                    throw Failed($"port {port}: no answer after {StartTimeout.TotalSeconds:0} s");
                }
                await Task.Delay(200, cancellationToken);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private Process Start(ImageServerInstall install, int port, bool sharedGpu)
    {
        var start = new ProcessStartInfo(install.Executable)
        {
            // It writes its "output" folder where it runs: next to the models.
            WorkingDirectory = Path.GetDirectoryName(install.Models)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in Arguments(install, port, sharedGpu, origins))
            start.ArgumentList.Add(argument);
        lock (_output)
            _output.Clear();
        var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) => Keep(e.Data);
        process.ErrorDataReceived += (_, e) => Keep(e.Data);
        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            process.Dispose();
            throw Failed(ex.Message);
        }
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        (_process, _port) = (process, port);
        return process;
    }

    /// <summary>The port of the server started by Soroto.</summary>
    public int Port => _port;

    private static LlmException Failed(string reason) => new(
        $"Soroto n’a pas pu lancer le serveur d’images (sd-server) : {reason}", $"Soroto could not start the image server (sd-server): {reason}",
        failure: LlmFailure.Unreachable);

    private void Keep(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return;
        lock (_output)
        {
            _output.Enqueue(line.Trim());
            while (_output.Count > 5)
                _output.Dequeue();
        }
    }

    private string LastOutput()
    {
        lock (_output)
            return string.Join(" / ", _output);
    }

    private static async Task<bool> AnswersAsync(int port, CancellationToken cancellationToken)
    {
        using var client = new TcpClient();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(500));
        try
        {
            await client.ConnectAsync("127.0.0.1", port, timeout.Token);
            return true;
        }
        catch (Exception ex) when (ex is SocketException || ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>Stops the sd-server started by Soroto (never one started by hand).</summary>
    public async Task StopAsync()
    {
        await _gate.WaitAsync();
        try
        {
            Kill();
        }
        finally
        {
            _gate.Release();
        }
    }

    private void Kill()
    {
        if (_process is not { } process)
            return;
        _process = null;
        try
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit(5000);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // Already gone.
        }
        process.Dispose();
    }

    public void Dispose()
    {
        // A start under way ends first: its process must not outlive Soroto.
        _gate.Wait(StartTimeout);
        _disposed = true;
        Kill();
        _gate.Release();
    }
}
