using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Rpg.Contracts;
using Rpg.Server.Data;

namespace Rpg.Server.Tests;

/// <summary>The player's models on the web page: bridge state, choices per role, live updates, bridge downloads.</summary>
public sealed class PlayerModelsTests : IAsyncLifetime
{
    private const string System = "srd-5.2.1";
    private readonly string _saves = Path.Combine(Path.GetTempPath(), "rpg-models-tests-" + Guid.NewGuid().ToString("N"));
    private readonly AccountService _accounts;
    private readonly int _accountId;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly List<HubConnection> _connections = [];

    public PlayerModelsTests()
    {
        var database = Path.Combine(_saves, "oracle.db");
        _accounts = TestAccounts.Prepare(database);
        _accountId = _accounts.FindByEmail(TestAccounts.Email)!.Id;
        AccountIsolationTests.SaveThorin(AccountSaves.Directory(_saves, System, _accountId));
        var downloads = Path.Combine(_saves, "bridge");
        Directory.CreateDirectory(Path.Combine(downloads, "win-x64"));
        File.WriteAllBytes(Path.Combine(downloads, "win-x64", "oracle-bridge.exe"), [1, 2, 3, 4]);
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Saves", _saves);
            builder.UseSetting("Database", database);
            builder.UseSetting("LlmSettingsFile", Path.Combine(_saves, "llm-settings.json"));
            builder.UseSetting("AdminSettingsFile", Path.Combine(_saves, "admin-settings.json"));
            builder.UseSetting("ServerTestModelUrl", "http://127.0.0.1:1/v1");
            builder.UseSetting("BridgeDownloads", downloads);
        });
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var connection in _connections)
            await connection.DisposeAsync();
        _factory.Dispose();
        TestAccounts.Release();
        if (Directory.Exists(_saves))
            Directory.Delete(_saves, recursive: true);
    }

    private async Task<HttpClient> PlayerAsync()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("fr");
        await TestAccounts.SignInAsync(client);
        return client;
    }

    private async Task<HubConnection> ConnectBridgeAsync(params BridgeModuleDto[] modules)
    {
        var bridge = new HubConnectionBuilder()
            .WithUrl(new Uri(_factory.Server.BaseAddress, "hubs/bridge"), options =>
            {
                options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.AccessTokenProvider = () => Task.FromResult<string?>(_accounts.IssueBridgeToken(_accountId, "PC").Token);
            })
            .Build();
        _connections.Add(bridge);
        await bridge.StartAsync();
        await bridge.InvokeAsync<BridgeWelcomeDto>("Hello", new BridgeHelloDto(BridgeProtocol.Version, "0.1", "PC du salon", modules));
        return bridge;
    }

    [Fact]
    public async Task WithoutBridgeNorLoadedServerModel_NothingIsAvailable_AndAGameSaysSo()
    {
        using var player = await PlayerAsync();
        var models = (await player.GetFromJsonAsync<ModelsDto>("api/models"))!;
        Assert.False(models.BridgeConnected);
        Assert.Empty(models.Options);
        Assert.False(models.Available);

        // Server Test Model turned off: the game says no model is available, without calling anything.
        new ServerSettingsService(new OracleDatabase(Path.Combine(_saves, "oracle.db"))).SetServerTestModel(new ServerTestModelSettings(Enabled: false));
        var created = await player.PostAsJsonAsync($"api/systems/{System}/games", new NewGameRequest("thorin"));
        Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());
        var game = (await created.Content.ReadFromJsonAsync<GameStateDto>())!;
        var start = await player.PostAsync($"api/systems/{System}/games/{game.Id}/start", null);
        Assert.Equal(HttpStatusCode.BadGateway, start.StatusCode);
        Assert.StartsWith("Aucun modèle d’IA n’est disponible pour votre compte", (await start.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);
    }

    [Fact]
    public async Task TheBridgesModules_AreOffered_ChosenPerRole_AndPushedLive()
    {
        using var player = await PlayerAsync();
        // The page listens on the game hub.
        var cookie = await TestAccounts.SessionCookieAsync(_factory);
        var page = new HubConnectionBuilder()
            .WithUrl(new Uri(_factory.Server.BaseAddress, "hubs/game"), options =>
            {
                options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.Headers["Cookie"] = cookie;
            })
            .Build();
        _connections.Add(page);
        int notified = 0;
        page.On("ModelsChanged", () => Interlocked.Increment(ref notified));
        await page.StartAsync();

        await ConnectBridgeAsync(new("lm", "LM Studio", "lmstudio", "qwen3-14b", Ready: false, Problem: "LM Studio n'est pas lancé."),
            new("claude", "Claude Code", "claude-code", "sonnet"));
        for (int i = 0; i < 100 && notified == 0; i++)
            await Task.Delay(30);
        Assert.True(notified > 0);

        var models = (await player.GetFromJsonAsync<ModelsDto>("api/models"))!;
        Assert.True(models.BridgeConnected);
        Assert.Equal("PC du salon", models.BridgeMachine);
        Assert.Equal(["lm", "claude"], models.Options.Select(o => o.Id));
        Assert.Equal("LM Studio n'est pas lancé.", models.Options[0].Problem);
        // Default: the first ready module, for every role.
        Assert.Equal("claude", models.Effective["gm"]);
        Assert.Equal("claude", models.Effective["author"]);
        Assert.True(models.Available);

        var chosen = (await (await player.PostAsJsonAsync("api/models/choice", new ModelChoiceRequest("summarizer", "lm"))).Content.ReadFromJsonAsync<ModelsDto>())!;
        Assert.Equal("lm", chosen.Choices["summarizer"]);
        Assert.Equal(("claude", "lm"), (chosen.Effective["gm"], chosen.Effective["summarizer"]));
        var back = (await (await player.PostAsJsonAsync("api/models/choice", new ModelChoiceRequest("summarizer", null))).Content.ReadFromJsonAsync<ModelsDto>())!;
        Assert.Null(back.Choices["summarizer"]);
        Assert.Equal(HttpStatusCode.BadRequest, (await player.PostAsJsonAsync("api/models/choice", new ModelChoiceRequest("narrateur", "lm"))).StatusCode);
    }

    [Fact]
    public async Task TheBridgeBuilds_AreDownloadedWithAnAccount()
    {
        using var anonymous = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("downloads/bridge/win-x64")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("api/bridge/downloads")).StatusCode);

        using var player = await PlayerAsync();
        var download = Assert.Single((await player.GetFromJsonAsync<List<BridgeDownloadDto>>("api/bridge/downloads"))!);
        Assert.Equal(("win-x64", "oracle-bridge.exe", 4L), (download.Platform, download.FileName, download.Size));
        Assert.Equal([1, 2, 3, 4], await player.GetByteArrayAsync("downloads/bridge/win-x64"));
        Assert.Equal(HttpStatusCode.NotFound, (await player.GetAsync("downloads/bridge/osx-arm64")).StatusCode);
    }
}
