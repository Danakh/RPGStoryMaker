using System.Reflection;

namespace Rpg.Contracts;

/// <summary>
/// The version of this build of Soroto (<c>Version</c> in Directory.Build.props: the latest git tag with "-dev" in a development build; the release workflow
/// sets it from the tag). Every application of one build has the same.
/// </summary>
public static class SorotoVersion
{
    public static string Current { get; } =
        typeof(SorotoVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(SorotoVersion).Assembly.GetName().Version?.ToString(3) ?? "0.0.0-dev";

    /// <summary>A development build, not a published release.</summary>
    public static bool IsDevelopment => Current.EndsWith("-dev", StringComparison.Ordinal);
}
