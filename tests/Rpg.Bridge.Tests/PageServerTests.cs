using System.Net;
using System.Net.Sockets;
using Rpg.AI;
using Rpg.AI.Configuration;
using Rpg.Contracts;

namespace Rpg.Bridge.Tests;

/// <summary>
/// The bridge's local API for Soroto in the browser, called as the web page does (<see cref="BridgePageClient"/>) over a real
/// HTTP connection on this machine: the key, the modules, a model call, the browser's preflight.
/// </summary>
public sealed class PageServerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rpg-bridge-page-tests-" + Guid.NewGuid().ToString("N"));
    private readonly BridgeClient _client;
    private readonly PageServer _page;
    private readonly HttpClient _http = new();
    private readonly int _port = FreePort();

    public PageServerTests()
    {
        _client = new BridgeClient(new JsonFile<BridgeSettings>(Path.Combine(_root, "bridge.json")), new SecretProtector(_root),
            providers: (options, _) => new ScriptedProvider([$$"""{ "narration": "Réponse de {{options.Model}}." }"""]));
        _client.Settings.Modules = [new ModelSettings { Id = "cc", Name = "Claude Code", Preset = "claude-code", BaseUrl = "claude", Model = "sonnet" }];
        _page = new PageServer(_client);
    }

    public void Dispose()
    {
        _page.Dispose();
        _http.Dispose();
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    [Fact]
    public async Task ThePage_ListsTheModules_AndRunsACall_WithTheKey()
    {
        Assert.True(_page.Start(_port, _client.PageKey()), _page.Error?.English);
        var bridge = new BridgePageClient(_http, $"localhost:{_port}", _client.PageKey());

        var info = await bridge.InfoAsync();
        Assert.Equal(Environment.MachineName, info.MachineName);
        Assert.Equal("cc", Assert.Single(info.Modules).Id);

        var answer = await bridge.Provider("cc").CompleteAsync(new LlmRequest([LlmMessage.User("Bonjour")]));
        Assert.Contains("Réponse de sonnet.", answer.Content);
        Assert.Equal(1, _page.Calls);

        // An unknown module is a model error for the page, not a failure of the bridge.
        var unknown = await Assert.ThrowsAsync<LlmException>(() => bridge.CompleteAsync("nope", new LlmRequest([LlmMessage.User("?")])));
        Assert.Equal(LlmFailure.NotFound, unknown.Failure);
    }

    [Fact]
    public async Task WithoutTheKey_NothingIsDone()
    {
        Assert.True(_page.Start(_port, _client.PageKey()));
        var wrong = new BridgePageClient(_http, $"http://localhost:{_port}", "not-the-key");
        var refused = await Assert.ThrowsAsync<LlmException>(() => wrong.InfoAsync());
        Assert.Equal(LlmFailure.Unauthorized, refused.Failure);

        // A new key replaces the old one.
        var old = _client.PageKey();
        _page.Start(_port, _client.PageKey(renew: true));
        Assert.NotEqual(old, _client.PageKey());
        await Assert.ThrowsAsync<LlmException>(() => new BridgePageClient(_http, $"http://localhost:{_port}", old).InfoAsync());
        Assert.NotEmpty((await new BridgePageClient(_http, $"http://localhost:{_port}", _client.PageKey()).InfoAsync()).Modules);
        // The key is kept encrypted.
        Assert.DoesNotContain(_client.PageKey(), File.ReadAllText(Path.Combine(_root, "bridge.json")));
    }

    [Fact]
    public async Task TheBrowsersPreflight_IsAnswered()
    {
        Assert.True(_page.Start(_port, _client.PageKey()));
        using var preflight = new HttpRequestMessage(HttpMethod.Options, $"http://localhost:{_port}{BridgePageProtocol.Complete}");
        preflight.Headers.Add("Origin", "https://example.github.io");
        preflight.Headers.Add("Access-Control-Request-Method", "POST");
        preflight.Headers.Add("Access-Control-Request-Private-Network", "true");
        using var response = await _http.SendAsync(preflight);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("https://example.github.io", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Contains("Authorization", response.Headers.GetValues("Access-Control-Allow-Headers").Single());
        Assert.Equal("true", response.Headers.GetValues("Access-Control-Allow-Private-Network").Single());
    }

    [Fact]
    public void APortAlreadyTaken_IsSaid()
    {
        Assert.True(_page.Start(_port, _client.PageKey()));
        using var other = new PageServer(_client);
        Assert.False(other.Start(_port, "key"));
        Assert.NotNull(other.Error);
    }
}
