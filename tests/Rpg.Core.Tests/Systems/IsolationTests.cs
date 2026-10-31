using System.Xml.Linq;

namespace Rpg.Core.Tests.Systems;

/// <summary>
/// Guards the architecture: generic projects (src/) must not depend on any rule system (systems/).
/// Only the applications that ship systems (CLI, server) may reference them.
/// </summary>
public class IsolationTests
{
    private static readonly string[] Applications = ["Rpg.Cli", "Rpg.Server"];

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Rpg.slnx")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    public static TheoryData<string> GenericProjects()
    {
        var data = new TheoryData<string>();
        foreach (var project in Directory.EnumerateFiles(Path.Combine(RepositoryRoot(), "src"), "*.csproj", SearchOption.AllDirectories))
        {
            if (!Applications.Contains(Path.GetFileNameWithoutExtension(project)))
                data.Add(Path.GetRelativePath(RepositoryRoot(), project));
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(GenericProjects))]
    public void GenericProjects_DoNotReferenceRuleSystems(string project)
    {
        var references = XDocument.Load(Path.Combine(RepositoryRoot(), project))
            .Descendants("ProjectReference")
            .Select(r => (string?)r.Attribute("Include") ?? "");

        Assert.DoesNotContain(references, r => r.Replace('\\', '/').Contains("systems/", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void GenericSources_DoNotUseRuleSystemNamespaces()
    {
        var root = Path.Combine(RepositoryRoot(), "src");
        var offenders = Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs") || f.EndsWith(".razor"))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(f => !Applications.Any(app => f.Contains($"{Path.DirectorySeparatorChar}{app}{Path.DirectorySeparatorChar}")))
            .Where(f => File.ReadAllText(f).Contains("Rpg.Systems."))
            .Select(f => Path.GetRelativePath(root, f))
            .ToList();

        Assert.Empty(offenders);
    }
}
