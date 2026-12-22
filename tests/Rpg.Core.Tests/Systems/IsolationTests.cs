using System.Xml.Linq;

namespace Rpg.Core.Tests.Systems;

/// <summary>
/// Guards the architecture: generic projects (src/) must not depend on any rule system (systems/).
/// Only the applications that ship systems (CLI, server, downloaded Soroto, page in the browser) may reference them.
/// </summary>
public class IsolationTests
{
    private static readonly string[] Applications = ["Rpg.Cli", "Rpg.Server", "Rpg.Local", "Rpg.Web.Demo"];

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

    private static List<string> SystemFolders() =>
        [.. Directory.EnumerateDirectories(Path.Combine(RepositoryRoot(), "systems")).Select(d => Path.GetFileName(d))];

    public static TheoryData<string> Systems() => [.. SystemFolders()];

    /// <summary>What two systems have in common belongs to src/ (or to the contract tests), never to one of them.</summary>
    [Theory]
    [MemberData(nameof(Systems))]
    public void ASystem_DoesNotUseAnotherSystem(string system)
    {
        var root = RepositoryRoot();
        var others = SystemFolders().Where(other => other != system).ToList();
        var separator = Path.DirectorySeparatorChar;
        var offenders = Directory.EnumerateFiles(Path.Combine(root, "systems", system), "*.cs*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs") || f.EndsWith(".csproj"))
            .Where(f => !f.Contains($"{separator}obj{separator}") && !f.Contains($"{separator}bin{separator}"))
            .Where(f => File.ReadAllText(f) is var text && others.Any(other => text.Contains($"Rpg.Systems.{other}")))
            .Select(f => Path.GetRelativePath(root, f))
            .ToList();

        Assert.Empty(offenders);
    }

    /// <summary>The tests every system inherits know none of them.</summary>
    [Fact]
    public void TheContractTests_KnowNoSystem() =>
        Assert.DoesNotContain(Directory.EnumerateFiles(Path.Combine(RepositoryRoot(), "tests", "Rpg.RuleSystem.Contract")), f => File.ReadAllText(f).Contains("Rpg.Systems."));

    /// <summary>Sources of the libraries that may touch the disk: what reads or writes a file the user names.</summary>
    private static readonly string[] FileAccessAllowed =
    [
        "src/Rpg.Game/AutoPlay/AutoPlayReportWriter.cs",
        "src/Rpg.Game/ScenarioScript.cs",
        // Bench cases are test material read from the repository, like scenarios.
        "src/Rpg.Game/Evaluation/BenchCase.cs",
    ];

    /// <summary>
    /// Games, characters and content go through <c>IDocumentStore</c>: the game library, the MCP tools and the rule
    /// systems never read or write files themselves, so that the storage can change (a SQLite database, memory).
    /// </summary>
    [Fact]
    public void GameAndRuleSystemLibraries_ReachStorageOnlyThroughTheDocumentStore()
    {
        var root = RepositoryRoot();
        var separator = Path.DirectorySeparatorChar;
        var libraries = new[] { Path.Combine(root, "src", "Rpg.Game"), Path.Combine(root, "src", "Rpg.Mcp") }
            .Concat(Directory.EnumerateDirectories(Path.Combine(root, "systems"))
                .SelectMany(system => Directory.EnumerateDirectories(Path.Combine(system, "src")))
                // A system's CLI module is part of an application: it prints and reads the user's files.
                .Where(project => !project.EndsWith(".Cli", StringComparison.Ordinal)));
        var fileAccess = new System.Text.RegularExpressions.Regex(@"(?<![\w.])(System\.IO\.)?(File|Directory|FileInfo|DirectoryInfo|StreamWriter|StreamReader|FileStream)\b(\.[A-Z]|\()");
        var offenders = libraries
            .SelectMany(library => Directory.EnumerateFiles(library, "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{separator}obj{separator}") && !f.Contains($"{separator}bin{separator}"))
            .Select(f => (File: f, Relative: Path.GetRelativePath(root, f).Replace('\\', '/')))
            .Where(f => !FileAccessAllowed.Contains(f.Relative))
            .Where(f => File.ReadLines(f.File).Any(line => !line.TrimStart().StartsWith("//") && fileAccess.IsMatch(line)))
            .Select(f => f.Relative)
            .ToList();

        Assert.Empty(offenders);
    }
}
