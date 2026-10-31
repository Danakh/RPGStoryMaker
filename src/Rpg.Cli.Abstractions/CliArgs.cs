using Rpg.Localization;

namespace Rpg.Cli.Abstractions;

/// <summary>Minimal argument parser: positional arguments, "--name value" options and "--flag" switches.</summary>
public sealed class CliArgs
{
    private readonly Dictionary<string, string?> _options = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Positional { get; } = [];

    /// <param name="flags">Option names that take no value.</param>
    public CliArgs(IEnumerable<string> args, IReadOnlySet<string> flags)
    {
        using var e = args.GetEnumerator();
        while (e.MoveNext())
        {
            var arg = e.Current;
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                Positional.Add(arg);
                continue;
            }

            var name = arg[2..];
            if (flags.Contains(name))
                _options[name] = null;
            else if (e.MoveNext())
                _options[name] = e.Current;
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
