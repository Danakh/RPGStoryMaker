using Rpg.Localization;

namespace Rpg.Cli.Abstractions;

/// <summary>Minimal argument parser: positional arguments, "--name value" options and "--flag" switches.</summary>
public sealed class CliArgs
{
    private readonly Dictionary<string, string?> _options = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Positional { get; } = [];

    /// <param name="flags">Option names that take no value; with a "?" at the end ("map?"), a value that may be left out.</param>
    public CliArgs(IEnumerable<string> args, IReadOnlySet<string> flags)
    {
        var all = args.ToList();
        for (int i = 0; i < all.Count; i++)
        {
            var arg = all[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                Positional.Add(arg);
                continue;
            }

            var name = arg[2..];
            if (flags.Contains(name) || flags.Contains(name + "?") && (i + 1 == all.Count || all[i + 1].StartsWith("--", StringComparison.Ordinal)))
                _options[name] = null;
            else if (i + 1 < all.Count)
                _options[name] = all[++i];
            else
                throw new LocalizedException($"L’option --{name} attend une valeur.", $"Option --{name} expects a value.");
        }
    }

    public bool HasFlag(string name) => _options.ContainsKey(name);

    public string? Get(string name) => _options.TryGetValue(name, out var value) ? value : null;

    public int GetInt(string name, int defaultValue) =>
        Get(name) is { } text
            ? int.TryParse(text, out var value)
                ? value
                : throw new LocalizedException($"--{name} doit être un entier.", $"--{name} must be an integer.")
            : defaultValue;

    public ulong? GetULong(string name) =>
        Get(name) is { } text
            ? ulong.TryParse(text, out var value)
                ? value
                : throw new LocalizedException($"--{name} doit être un entier positif.", $"--{name} must be a positive integer.")
            : null;
}
