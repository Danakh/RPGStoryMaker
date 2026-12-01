using System.Reflection;

namespace Rpg.Contracts;

/// <summary>
/// The version of this build of ORACLE (<c>Version</c> in Directory.Build.props, "0.0.0-dev" by default; the release workflow
/// sets it from the tag). Every application of one build has the same.
/// </summary>
public static class OracleVersion
{
    public static string Current { get; } =
        typeof(OracleVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(OracleVersion).Assembly.GetName().Version?.ToString(3) ?? "0.0.0-dev";

    /// <summary>A development build, not a published release.</summary>
    public static bool IsDevelopment => Current.EndsWith("-dev", StringComparison.Ordinal);
}
