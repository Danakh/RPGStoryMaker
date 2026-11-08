using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;

namespace Rpg.AI;

/// <summary>A command to run: executable, arguments (passed as is, never through a shell), working directory and standard input.</summary>
public sealed record ProcessInvocation(string FileName, IReadOnlyList<string> Arguments, string WorkingDirectory, string StandardInput);

/// <summary>The process ended with a non-zero exit code (after every line of its output was read).</summary>
public sealed class ProcessFailedException(int exitCode, string standardError)
    : Exception($"Process exited with code {exitCode}: {standardError}")
{
    public int ExitCode { get; } = exitCode;
    public string StandardError { get; } = standardError;
}

/// <summary>Runs a process and streams its standard output line by line (replaced by a fake in tests).</summary>
public interface IProcessRunner
{
    /// <exception cref="ProcessFailedException">After the last line, when the exit code is not 0.</exception>
    IAsyncEnumerable<string> RunAsync(ProcessInvocation invocation, CancellationToken cancellationToken = default);
}

public sealed class SystemProcessRunner : IProcessRunner
{
    public static SystemProcessRunner Instance { get; } = new();

    public async IAsyncEnumerable<string> RunAsync(ProcessInvocation invocation, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var startInfo = new ProcessStartInfo(invocation.FileName)
        {
            WorkingDirectory = invocation.WorkingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = utf8,
            StandardOutputEncoding = utf8,
            StandardErrorEncoding = utf8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in invocation.Arguments)
            startInfo.ArgumentList.Add(argument);

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException($"Cannot start {invocation.FileName}.");
        await using var kill = cancellationToken.Register(() =>
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Already exited.
            }
        });

        var standardError = process.StandardError.ReadToEndAsync(CancellationToken.None);
        await process.StandardInput.WriteAsync(invocation.StandardInput.AsMemory(), cancellationToken);
        process.StandardInput.Close();

        while (await process.StandardOutput.ReadLineAsync(cancellationToken) is { } line)
            yield return line;

        await process.WaitForExitAsync(cancellationToken);
        if (process.ExitCode != 0)
            throw new ProcessFailedException(process.ExitCode, (await standardError).Trim());
    }
}

public static class CommandLocator
{
    /// <summary>
    /// Full path of a command: as given when it is a path (null if missing), else searched in PATH (on Windows with the
    /// .exe, .cmd and .bat extensions when it has none).
    /// </summary>
    public static string? Find(string command)
    {
        if (command.Contains(Path.DirectorySeparatorChar) || command.Contains(Path.AltDirectorySeparatorChar))
            return File.Exists(command) ? Path.GetFullPath(command) : null;
        var extensions = OperatingSystem.IsWindows() && !Path.HasExtension(command) ? new[] { ".exe", ".cmd", ".bat" } : [""];
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            if (extensions.Select(e => Path.Combine(directory.Trim('"'), command + e)).FirstOrDefault(File.Exists) is { } found)
                return found;
        return null;
    }

    /// <summary>True for a Windows launcher script (npm installs commands as .cmd files).</summary>
    public static bool IsScript(string path) => Path.GetExtension(path).ToLowerInvariant() is ".cmd" or ".bat";
}
