using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Rpg.Contracts;
using Rpg.Server.Data;

namespace Rpg.Server.Tests;

/// <summary>The Soroto bridge protocol: a fake bridge connected to /hubs/bridge answers in place of the model.</summary>
public sealed class BridgeTests : IAsyncLifetime
{
    private const string System = "srd-5.2.1";
    private const string Games = $"api/systems/{System}/games";
    private const string Other = "autre@example.com";
    private readonly string _saves = Path.Combine(Path.GetTempPath(), "rpg-bridge-tests-" + Guid.NewGuid().ToString("N"));
    private readonly AccountService _accounts;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly int _ownerId;
    private readonly int _otherId;
    private readonly List<FakeBridge> _bridges = [];

    public BridgeTests()
    {
        var database = Path.Combine(_saves, "soroto.db");
        _accounts = TestAccounts.Prepare(database);
        TestAccounts.Create(_accounts, Other);
        _ownerId = _accounts.FindByEmail(TestAccounts.Email)!.Id;
        _otherId = _accounts.FindByEmail(Other)!.Id;
        AccountIsolationTests.SaveThorin(AccountSaves.Directory(_saves, System, _ownerId));
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Saves", _saves);
            builder.UseSetting("Database", database);
            builder.UseSetting("LlmSettingsFile", Path.Combine(_saves, "llm-settings.json"));
            builder.UseSetting("AdminSettingsFile", Path.Combine(_saves, "admin-settings.json"));
            builder.UseSetting("ServerTestModelUrl", "http://127.0.0.1:1/v1");
        });
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var bridge in _bridges)
            await bridge.DisposeAsync();
        _factory.Dispose();
        TestAccounts.Release();
        if (Directory.Exists(_saves))
            Directory.Delete(_saves, recursive: true);
    }

    /// <summary>A bridge answering the server's calls from a queue; records them.</summary>
    private sealed class FakeBridge(HubConnection connection) : IAsyncDisposable
    {
        public HubConnection Connection { get; } = connection;
        public Queue<string> Answers { get; } = new();
        public List<BridgeCallDto> Calls { get; } = [];
        public bool Replaced { get; set; }
        /// <summary>Drops the connection instead of answering the next call.</summary>
        public bool DisconnectOnCall { get; set; }

        public async Task<BridgeResultDto> AnswerAsync(BridgeCallDto call)
        {
            lock (Calls)
                Calls.Add(call);
            if (DisconnectOnCall)
            {
                _ = Task.Run(() => Connection.StopAsync());
                return await new TaskCompletionSource<BridgeResultDto>().Task;
            }
            if (!Answers.TryDequeue(out var answer))
                return new BridgeResultDto(null, Failure: "Unreachable", ErrorFrench: "LM Studio ne répond pas (pont de test).", ErrorEnglish: "LM Studio does not answer (test bridge).");
            if (call.Stream)
                for (int i = 0; i < answer.Length; i += 9)
                    await Connection.InvokeAsync("StreamChunk", call.CallId, answer.Substring(i, Math.Min(9, answer.Length - i)));
            return new BridgeResultDto(answer, "stop");
        }

        public ValueTask DisposeAsync() => Connection.DisposeAsync();
    }

    private HubConnection BridgeConnection(string token) => new HubConnectionBuilder()
        .WithUrl(new Uri(_factory.Server.BaseAddress, "hubs/bridge"), options =>
        {
            options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
            options.Transports = HttpTransportType.LongPolling;
            options.AccessTokenProvider = () => Task.FromResult<string?>(token);
        })
        .Build();

    private async Task<FakeBridge> ConnectAsync(int accountId, params string[] modules)
    {
        var bridge = new FakeBridge(BridgeConnection(_accounts.IssueBridgeToken(accountId, "PC").Token));
        _bridges.Add(bridge);
        bridge.Connection.On<BridgeCallDto, BridgeResultDto>(BridgeProtocol.Complete, bridge.AnswerAsync);
        bridge.Connection.On(BridgeProtocol.Replaced, () => bridge.Replaced = true);
        await bridge.Connection.StartAsync();
        await bridge.Connection.InvokeAsync<BridgeWelcomeDto>("Hello", new BridgeHelloDto(BridgeProtocol.Version, "test", "PC",
            [.. modules.Select(m => new BridgeModuleDto(m, m, "lmstudio", "qwen3-14b"))]));
        return bridge;
    }

    private async Task<HttpClient> PlayerAsync(string email = TestAccounts.Email)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("fr");
        await TestAccounts.SignInAsync(client, email);
        return client;
    }

    private const string Opening = """{ "narration": "Un pont de pierre enjambe le fleuve.", "actions": [] }""";

    [Fact]
    public async Task AGame_IsPlayedThroughTheAccountsBridge_WithTheNarrationStreamed()
    {
        var bridge = await ConnectAsync(_ownerId, "lmstudio");
        var otherBridge = await ConnectAsync(_otherId, "ollama");
        using var player = await PlayerAsync();
        var created = (await (await player.PostAsJsonAsync(Games, new NewGameRequest("thorin", Premise: "Un pont."))).Content.ReadFromJsonAsync<GameStateDto>())!;

        var cookie = await TestAccounts.SessionCookieAsync(_factory);
        await using var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(_factory.Server.BaseAddress, "hubs/game"), options =>
            {
                options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.Headers["Cookie"] = cookie;
            })
            .Build();
        var deltas = new List<string>();
        hub.On<string>("NarrationDelta", deltas.Add);
        await hub.StartAsync();

        bridge.Answers.Enqueue(Opening);
        var turn = await hub.InvokeAsync<GameTurnResponse>("Start", System, created.Id, "fr");

        Assert.True(turn.State.IsStarted);
        Assert.True(deltas.Count > 1);
        Assert.Equal("Un pont de pierre enjambe le fleuve.", string.Concat(deltas));
        var call = Assert.Single(bridge.Calls);
        Assert.Equal("lmstudio", call.Module);
        Assert.True(call.Stream);
        Assert.Equal("system", call.Request.Messages[0].Role);
        Assert.NotNull(call.Request.Schema);
        Assert.NotNull(call.Request.StableSystemPrefix);
        // The other account's bridge got nothing.
        Assert.Empty(otherBridge.Calls);

        // Without streaming (REST), the whole answer comes back as the result; errors of the bridge's model reach the player.
        bridge.Answers.Enqueue("""{ "narration": "Vous traversez.", "actions": [] }""");
        var input = await player.PostAsJsonAsync($"{Games}/{created.Id}/input", new PlayerInputRequest("Je traverse."));
        Assert.True(input.IsSuccessStatusCode, await input.Content.ReadAsStringAsync());
        Assert.False(bridge.Calls[1].Stream);
        var failed = await player.PostAsJsonAsync($"{Games}/{created.Id}/input", new PlayerInputRequest("Je saute."));
        Assert.Equal(HttpStatusCode.BadGateway, failed.StatusCode);
        var error = (await failed.Content.ReadFromJsonAsync<ErrorResponse>())!.Error;
        Assert.StartsWith("LM Studio ne répond pas (pont de test).", error);
        Assert.EndsWith("La partie n'a pas changé : renvoyez votre dernière action.", error);
    }

    [Fact]
    public async Task TheChosenModule_IsUsed_AndAMissingBridgeIsReported()
    {
        _accounts.SetModelChoice(_ownerId, "gm", "claude");
        using var player = await PlayerAsync();
        var created = (await (await player.PostAsJsonAsync(Games, new NewGameRequest("thorin"))).Content.ReadFromJsonAsync<GameStateDto>())!;

        var missing = await player.PostAsync($"{Games}/{created.Id}/start", null);
        Assert.Equal(HttpStatusCode.BadGateway, missing.StatusCode);
        Assert.StartsWith("Le pont Soroto de votre compte n’est pas connecté", (await missing.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);

        var bridge = await ConnectAsync(_ownerId, "lmstudio", "claude");
        bridge.Answers.Enqueue(Opening);
        var started = await player.PostAsync($"{Games}/{created.Id}/start", null);
        Assert.True(started.IsSuccessStatusCode, await started.Content.ReadAsStringAsync());
        Assert.Equal("claude", Assert.Single(bridge.Calls).Module);

        // A module the bridge no longer declares.
        _accounts.SetModelChoice(_ownerId, "gm", "parti");
        var gone = await player.PostAsJsonAsync($"{Games}/{created.Id}/input", new PlayerInputRequest("Bonjour."));
        Assert.Contains("n’est plus déclaré par votre pont", (await gone.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);
    }

    [Fact]
    public async Task ABridgeDisconnectingDuringATurn_LeavesTheSaveUntouched()
    {
        var bridge = await ConnectAsync(_ownerId, "lmstudio");
        bridge.DisconnectOnCall = true;
        using var player = await PlayerAsync();
        var created = (await (await player.PostAsJsonAsync(Games, new NewGameRequest("thorin"))).Content.ReadFromJsonAsync<GameStateDto>())!;

        var failed = await player.PostAsync($"{Games}/{created.Id}/start", null);
        Assert.Equal(HttpStatusCode.BadGateway, failed.StatusCode);
        Assert.Contains("s’est déconnecté", (await failed.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);

        var state = (await player.GetFromJsonAsync<GameStateDto>($"{Games}/{created.Id}"))!;
        Assert.False(state.IsStarted);
        Assert.Empty(state.History);
        Assert.Null(_factory.Services.GetRequiredService<BridgeRegistry>().Find(_ownerId));
    }

    [Fact]
    public async Task AnIncompatibleProtocol_IsRefused()
    {
        await using var connection = BridgeConnection(_accounts.IssueBridgeToken(_ownerId, "PC").Token);
        await connection.StartAsync();
        var old = await Assert.ThrowsAsync<HubException>(() =>
            connection.InvokeAsync<BridgeWelcomeDto>("Hello", new BridgeHelloDto(BridgeProtocol.MinimumVersion - 1, "0.1", "PC", [], "fr")));
        Assert.Contains("mettez le pont à jour", old.Message);
        var newer = await Assert.ThrowsAsync<HubException>(() =>
            connection.InvokeAsync<BridgeWelcomeDto>("Hello", new BridgeHelloDto(BridgeProtocol.Version + 1, "9.0", "PC", [], "en")));
        Assert.Contains("the server must be updated", newer.Message);
        Assert.Null(_factory.Services.GetRequiredService<BridgeRegistry>().Find(_ownerId));
    }

    [Fact]
    public async Task TheBridgeHub_NeedsABridgeToken_AndTheLastBridgeWins()
    {
        // A browser session does not open the bridge hub.
        var cookie = await TestAccounts.SessionCookieAsync(_factory);
        await using var browser = new HubConnectionBuilder()
            .WithUrl(new Uri(_factory.Server.BaseAddress, "hubs/bridge"), options =>
            {
                options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.Headers["Cookie"] = cookie;
            })
            .Build();
        var refused = await Assert.ThrowsAsync<HttpRequestException>(() => browser.StartAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);

        var first = await ConnectAsync(_ownerId, "a");
        var second = await ConnectAsync(_ownerId, "b");
        var registry = _factory.Services.GetRequiredService<BridgeRegistry>();
        Assert.Equal("b", Assert.Single(registry.Find(_ownerId)!.Modules).Id);
        for (int i = 0; i < 50 && !first.Replaced; i++)
            await Task.Delay(20);
        Assert.True(first.Replaced);

        // Modules change while connected; the first bridge's late updates are ignored.
        await second.Connection.InvokeAsync("UpdateModules", new List<BridgeModuleDto> { new("c", "C", "ollama", "llama3") });
        await first.Connection.InvokeAsync("UpdateModules", new List<BridgeModuleDto> { new("x", "X", "ollama", "x") });
        Assert.Equal("c", Assert.Single(registry.Find(_ownerId)!.Modules).Id);
    }
}
