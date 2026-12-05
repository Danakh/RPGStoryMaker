using System.Globalization;

namespace Rpg.AI.Configuration;

/// <summary>
/// The graphics memory of this machine, which decides which local models fit (<see cref="ModelRecommendations"/>): the largest
/// card's, as well as the platform tells it. Windows: the display adapters' registry entries (the 64-bit size the drivers write);
/// Linux: <c>nvidia-smi</c>, else the AMD driver's <c>mem_info_vram_total</c>; macOS on Apple silicon: the memory shared with
/// the processor, of which about two thirds can hold a model. Null when nothing says.
/// </summary>
/// <param name="Gpu">The card's name, when known.</param>
/// <param name="Unified">Memory shared with the processor (Apple silicon): <see cref="Bytes"/> is the part a model can use.</param>
public sealed record VideoMemory(string? Gpu, long Bytes, bool Unified = false)
{
    public double Gigabytes => Math.Round(Bytes / 1_073_741_824.0, 1);

    public static VideoMemory? Detect()
    {
        try
        {
            if (OperatingSystem.IsWindows())
                return Windows();
            if (OperatingSystem.IsLinux())
                return Nvidia() ?? Amd();
            if (OperatingSystem.IsMacOS())
                return AppleSilicon();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or FormatException)
        {
        }
        return null;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static VideoMemory? Windows()
    {
        // The display adapters' class; AdapterRAM (WMI) stops at 4 GB, qwMemorySize does not.
        using var adapters = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
        if (adapters is null)
            return null;
        VideoMemory? best = null;
        foreach (var name in adapters.GetSubKeyNames().Where(n => n.All(char.IsDigit)))
        {
            using var adapter = adapters.OpenSubKey(name);
            var size = adapter?.GetValue("HardwareInformation.qwMemorySize") switch
            {
                long value => value,
                byte[] { Length: 8 } raw => BitConverter.ToInt64(raw),
                _ => 0L,
            };
            if (size > (best?.Bytes ?? 0))
                best = new VideoMemory(adapter?.GetValue("DriverDesc") as string, size);
        }
        return best;
    }

    private static VideoMemory? Nvidia()
    {
        var output = SystemKeychain.Run("nvidia-smi", ["--query-gpu=name,memory.total", "--format=csv,noheader,nounits"]);
        if (output is null)
            return null;
        VideoMemory? best = null;
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var comma = line.LastIndexOf(',');
            if (comma > 0 && long.TryParse(line[(comma + 1)..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var mebibytes)
                && mebibytes * 1_048_576 > (best?.Bytes ?? 0))
                best = new VideoMemory(line[..comma].Trim(), mebibytes * 1_048_576);
        }
        return best;
    }

    private static VideoMemory? Amd()
    {
        VideoMemory? best = null;
        foreach (var card in Directory.Exists("/sys/class/drm") ? Directory.GetDirectories("/sys/class/drm", "card*") : [])
        {
            var file = Path.Combine(card, "device", "mem_info_vram_total");
            if (File.Exists(file) && long.TryParse(File.ReadAllText(file).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var bytes)
                && bytes > (best?.Bytes ?? 0))
                best = new VideoMemory("AMD", bytes);
        }
        return best;
    }

    private static VideoMemory? AppleSilicon()
    {
        if (System.Runtime.InteropServices.RuntimeInformation.OSArchitecture != System.Runtime.InteropServices.Architecture.Arm64)
            return null;
        var output = SystemKeychain.Run("sysctl", ["-n", "hw.memsize"]);
        return long.TryParse(output, NumberStyles.Integer, CultureInfo.InvariantCulture, out var bytes)
            ? new VideoMemory("Apple silicon", bytes * 2 / 3, Unified: true)
            : null;
    }
}
