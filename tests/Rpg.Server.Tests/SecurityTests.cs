using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Rpg.Contracts;
using Rpg.Server.Data;

namespace Rpg.Server.Tests;

/// <summary>Hardening: anonymous routes, rate and size limits, quotas per account, security headers.</summary>
public sealed class SecurityTests : IDisposable
{
    private const string System = "srd-5.2.1";
    private readonly string _saves = Path.Combine(Path.GetTempPath(), "rpg-security-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _database;
    private readonly int _accountId;

    public SecurityTests()
    {
        _database = Path.Combine(_saves, "soroto.db");
        var accounts = TestAccounts.Prepare(_database);
        _accountId = accounts.FindByEmail(TestAccounts.Email)!.Id;
        AccountIsolationTests.SaveThorin(AccountSaves.Store(_saves, System, _accountId));
    }

    public void Dispose()
    {
        TestAccounts.Release();
        if (Directory.Exists(_saves))
            Directory.Delete(_saves, recursive: true);
    }

    private WebApplicationFactory<Program> Factory(params (string Key, string Value)[] settings) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Saves", _saves);
            builder.UseSetting("Database", _database);
            builder.UseSetting("AdminSettingsFile", Path.Combine(_saves, "admin-settings.json"));
            builder.UseSetting("ServerTestModelUrl", "http://127.0.0.1:1/v1");
            foreach (var (key, value) in settings)
                builder.UseSetting(key, value);
        });

    private static async Task<HttpClient> PlayerAsync(WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("fr");
        await TestAccounts.SignInAsync(client);
        return client;
    }

    /// <summary>Routes open without an account. Everything else under /api, /hubs and /downloads requires one.</summary>
    private static readonly string[] AnonymousRoutes =
    [
        "/api/health", "/api/systems", "/api/auth/session", "/api/auth/sign-in", "/api/auth/sign-out", "/api/auth/invitation",
        "/api/auth/invitation/accept", "/api/auth/bridge-token", "/api/bridge/version",
        // Filtered themselves: the server's machine only (else 404), plus an account (admin) or the management key (manager).
        "/api/admin/settings", "/api/admin/systems/{system}/games/{id}/llm-trace", "/api/admin/systems/{system}/games/{id}/diagnostic", "/api/manager/status", "/api/manager/trace",
        // Unknown API routes: 404.
        "/api/{**path}",
    ];

    [Fact]
    public void NoRoute_IsAnonymous_ButThePublicOnes()
    {
        using var factory = Factory();
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();
        Assert.NotEmpty(endpoints);
        var open = endpoints
            .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            .Select(e => "/" + e.RoutePattern.RawText!.TrimStart('/'))
            .Where(p => p.StartsWith("/api", StringComparison.Ordinal) || p.StartsWith("/hubs", StringComparison.Ordinal) || p.StartsWith("/downloads", StringComparison.Ordinal))
            .Distinct()
            .ToList();
        Assert.Empty(open.Except(AnonymousRoutes));
        // The bridge hub needs a bridge token, the game hub a session.
        Assert.Contains(endpoints, e => e.RoutePattern.RawText!.Contains("hubs/bridge") && e.Metadata.GetOrderedMetadata<IAuthorizeData>().Any(a => a.Policy == Accounts.BridgePolicy));
        // Removed for good: the server no longer takes model settings.
        Assert.DoesNotContain(endpoints, e => e.RoutePattern.RawText!.Contains("api/llm"));
    }

    [Fact]
    public async Task SignIns_AreRateLimitedPerAddress()
    {
        using var factory = Factory(("Limits:AuthPerMinute", "3"));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("fr");
        for (int i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("api/auth/sign-in", new SignInRequest("x@example.com", "mauvais"))).StatusCode);
        var limited = await client.PostAsJsonAsync("api/auth/sign-in", new SignInRequest("x@example.com", "mauvais"));
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.StartsWith("Trop de demandes", (await limited.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);
    }

    [Fact]
    public async Task Turns_AreRateLimitedPerAccount_AndInputsHaveAMaximumLength()
    {
        using var factory = Factory(("Limits:TurnsPerMinute", "2"));
        using var player = await PlayerAsync(factory);
        var game = (await (await player.PostAsJsonAsync($"api/systems/{System}/games", new NewGameRequest("thorin"))).Content.ReadFromJsonAsync<GameStateDto>())!;
        var input = $"api/systems/{System}/games/{game.Id}/input";

        var tooLong = await player.PostAsJsonAsync(input, new PlayerInputRequest(new string('a', Security.MaxInputLength + 1)));
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.StartsWith("Texte trop long", (await tooLong.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);
        await player.PostAsJsonAsync(input, new PlayerInputRequest("Bonjour"));
        Assert.Equal(HttpStatusCode.TooManyRequests, (await player.PostAsJsonAsync(input, new PlayerInputRequest("Bonjour"))).StatusCode);
    }

    [Fact]
    public async Task Quotas_LimitGamesPerAccount_AndContentHasAMaximumSize()
    {
        new ServerSettingsService(new SorotoDatabase(_database)).SetQuotas(new AccountQuotas(Games: 1));
        using var factory = Factory();
        using var player = await PlayerAsync(factory);
        Assert.True((await player.PostAsJsonAsync($"api/systems/{System}/games", new NewGameRequest("thorin"))).IsSuccessStatusCode);
        var second = await player.PostAsJsonAsync($"api/systems/{System}/games", new NewGameRequest("thorin"));
        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
        Assert.StartsWith("Limite atteinte : 1 parties", (await second.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);

        var huge = await player.PostAsJsonAsync($"api/systems/{System}/content/import", new ContentImportRequest(new string(' ', Security.MaxContentLength + 1), "world", "fr"));
        Assert.StartsWith("Contenu trop long", (await huge.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);
    }

    [Fact]
    public async Task InProduction_ResponsesCarrySecurityHeaders()
    {
        using var factory = Factory().WithWebHostBuilder(builder => builder.UseEnvironment("Production"));
        using var client = factory.CreateClient();
        var response = await client.GetAsync("api/health");
        Assert.Contains("script-src 'self' 'wasm-unsafe-eval'", response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
    }
}
