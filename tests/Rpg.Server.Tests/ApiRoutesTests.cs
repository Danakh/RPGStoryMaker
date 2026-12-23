using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Rpg.AI.Configuration;
using Rpg.Core.Systems;
using Rpg.Game.Rules;
using Rpg.Hosting;

namespace Rpg.Server.Tests;

/// <summary>
/// The API is answered twice: by the server (<see cref="Endpoints"/>, on the public server and on the player's machine) and by
/// the page that has no server (<see cref="InProcessApi"/>). The interface calls the same addresses on both: a route written in
/// one place only is a button that fails in the other.
/// </summary>
public sealed class ApiRoutesTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "rpg-routes-tests-" + Guid.NewGuid().ToString("N"));

    /// <summary>What only a server has, by the first part of the address: accounts, bridges, administration, the machine.</summary>
    private static readonly string[] ServerOnly = ["auth", "bridge", "admin", "manager", "local"];

    /// <summary>What only the page without a server has: the models it calls itself, kept in the browser.</summary>
    private static readonly string[] PageOnly = ["page"];

    /// <summary>
    /// Exceptions to the two lists above. The page answers the session's question (the interface asks it first) as always signed
    /// in; it checks its own models on request, where the bridge says by itself which models a server's player has.
    /// </summary>
    private static readonly string[] SharedAnyway = ["GET auth/session"], PageOnlyAnyway = ["POST models/check"];

    public ApiRoutesTests()
    {
        // A machine already searched for its models: the local server does not look for LM Studio or Claude Code.
        new JsonFile<LocalModelSettings>(Path.Combine(_folder, "models.json")).Save(new LocalModelSettings { Detected = true });
    }

    public void Dispose()
    {
        TestAccounts.Release();
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void TheServerAndThePage_AnswerTheSameRoutes()
    {
        using var publicServer = Factory(local: false);
        using var localServer = Factory(local: true);
        var server = RoutesOf(publicServer).Union(RoutesOf(localServer)).ToHashSet();
        var page = new DemoBackend(publicServer.Services.GetServices<IGameRules>(), publicServer.Services.GetRequiredService<RuleSystemRegistry>())
            .Api.Routes.ToHashSet();
        Assert.Contains("GET systems/{system}/games/{id}", server);
        Assert.Contains("GET systems/{system}/games/{id}", page);

        Assert.Empty(server.Except(page).Where(r => !ServerOnly.Contains(Family(r))).Order());
        Assert.Empty(page.Except(server).Where(r => !PageOnly.Contains(Family(r))).Except(PageOnlyAnyway).Order());
        // The lists stay true: nothing in them is on both sides, but for what is said to be.
        Assert.Equal(SharedAnyway, page.Intersect(server).Where(r => ServerOnly.Contains(Family(r)) || PageOnly.Contains(Family(r))));
        Assert.Empty(PageOnlyAnyway.Except(page.Except(server)));
    }

    private WebApplicationFactory<Program> Factory(bool local) => new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
    {
        if (local)
        {
            builder.UseSetting("Mode", "local");
            builder.UseSetting("DataFolder", _folder);
            builder.UseSetting("LocalRuntimes:LmStudio", "http://127.0.0.1:1/v1");
            builder.UseSetting("LocalRuntimes:Ollama", "http://127.0.0.1:1/v1");
            return;
        }
        var database = Path.Combine(_folder, "soroto.db");
        TestAccounts.Prepare(database);
        builder.UseSetting("Database", database);
        builder.UseSetting("Saves", Path.Combine(_folder, "saves"));
        builder.UseSetting("AdminSettingsFile", Path.Combine(_folder, "admin-settings.json"));
    });

    /// <summary>The server's API routes as the page writes them: "GET systems/{system}/games/{id}", without the constraints.</summary>
    private static IEnumerable<string> RoutesOf(WebApplicationFactory<Program> factory) =>
        from endpoint in factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
        let path = endpoint.RoutePattern.RawText!.Trim('/')
        where path.StartsWith("api/", StringComparison.Ordinal) && !path.Contains("{**", StringComparison.Ordinal)
        from method in endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? []
        select $"{method} {Regex.Replace(path["api/".Length..], @"\{(\w+):\w+\}", "{$1}")}";

    private static string Family(string route) => route.Split(' ')[1].Split('/')[0];
}
