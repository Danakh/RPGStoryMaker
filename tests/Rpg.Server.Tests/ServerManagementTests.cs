using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rpg.Contracts;
using Rpg.Server.Data;

namespace Rpg.Server.Tests;

/// <summary>What Soroto Server relies on: database checks and backups, account deletion, Server Test Model settings, status route.</summary>
public sealed class ServerManagementTests : IDisposable
{
    private const string System = "srd-5.2.1";
    private readonly string _saves = Path.Combine(Path.GetTempPath(), "rpg-management-tests-" + Guid.NewGuid().ToString("N"));
    private readonly SorotoDatabase _database;
    private readonly AccountService _accounts;
    private readonly WebApplicationFactory<Program> _factory;

    public ServerManagementTests()
    {
        _database = new SorotoDatabase(Path.Combine(_saves, "soroto.db"));
        _accounts = TestAccounts.Prepare(_database.Path);
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Saves", _saves);
            builder.UseSetting("Database", _database.Path);
            builder.UseSetting("LlmSettingsFile", Path.Combine(_saves, "llm-settings.json"));
            builder.UseSetting("AdminSettingsFile", Path.Combine(_saves, "admin-settings.json"));
            builder.UseSetting("ServerTestModelUrl", "http://127.0.0.1:1/v1");
            // Requests come from the server's own machine (Soroto Server runs there).
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter>(new ClientAddress(IPAddress.Loopback)));
        });
    }

    public void Dispose()
    {
        _factory.Dispose();
        TestAccounts.Release();
        if (Directory.Exists(_saves))
            Directory.Delete(_saves, recursive: true);
    }

    private sealed class ClientAddress(IPAddress address) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = address;
                return nextMiddleware(context);
            });
            next(app);
        };
    }

    private HttpClient ClientFrom(IPAddress address) => _factory.WithWebHostBuilder(builder =>
        builder.ConfigureServices(services => services.AddSingleton<IStartupFilter>(new ClientAddress(address)))).CreateClient();

    [Fact]
    public void TheDatabase_IsChecked_AndBackedUp()
    {
        var report = DatabaseMaintenance.Check(_database);
        Assert.True(report.IsHealthy, report.Integrity ?? report.Error);

        var backup = DatabaseMaintenance.Backup(_database, new DateTime(2026, 11, 8, 9, 30, 0));
        Assert.EndsWith(Path.Combine("backups", "soroto-2026-11-08-093000.db"), backup);
        Assert.Single(new AccountService(new SorotoDatabase(backup)).Accounts());

        var missing = new SorotoDatabase(Path.Combine(_saves, "neuve", "soroto.db"));
        Assert.Equal(DatabaseState.Missing, DatabaseMaintenance.Check(missing).State);
        Assert.Null(DatabaseMaintenance.MigrateWithBackup(missing));
        Assert.True(DatabaseMaintenance.Check(missing).IsHealthy);

        File.WriteAllText(Path.Combine(_saves, "abime.db"), "pas une base SQLite, mais un texte assez long pour en avoir l'air.......");
        var damaged = DatabaseMaintenance.Check(new SorotoDatabase(Path.Combine(_saves, "abime.db")));
        Assert.False(damaged.IsHealthy);
        Assert.NotNull(damaged.Error);
    }

    [Fact]
    public void DeletingAnAccount_RemovesItsTokensInvitationsAndSaves()
    {
        var account = _accounts.FindByEmail(TestAccounts.Email)!;
        _accounts.IssueBridgeToken(account.Id, "PC");
        _accounts.SetModelChoice(account.Id, "gm", "lm");
        var store = AccountSaves.Store(_saves, System, account.Id);
        store.Write("games", "x", "{}");

        _accounts.DeleteAccount(account.Id);
        AccountSaves.DeleteAccount(_saves, account.Id);

        Assert.Null(_accounts.FindByEmail(TestAccounts.Email));
        Assert.Empty(_accounts.BridgeTokens(account.Id));
        Assert.Empty(_accounts.ModelChoices(account.Id));
        Assert.Empty(_accounts.Invitations());
        Assert.Empty(store.List("games"));
        // The e-mail can be invited again.
        Assert.Equal(InvitationState.Valid, _accounts.CheckInvitation(_accounts.Invite(TestAccounts.Email).Code).State);
    }

    [Fact]
    public async Task ServerTestModel_TurnedOffInSorotoServer_IsRefusedWithoutRestart()
    {
        var accountId = _accounts.FindByEmail(TestAccounts.Email)!.Id;
        AccountIsolationTests.SaveThorin(AccountSaves.Store(_saves, System, accountId));
        _accounts.SetModelChoice(accountId, "gm", ModelChoice.ServerTestModule);
        using var player = _factory.CreateClient();
        player.DefaultRequestHeaders.AcceptLanguage.ParseAdd("fr");
        await TestAccounts.SignInAsync(player);
        var game = (await (await player.PostAsJsonAsync($"api/systems/{System}/games", new NewGameRequest("thorin"))).Content.ReadFromJsonAsync<GameStateDto>())!;

        // On: LM Studio is asked (nothing listens on port 1 in tests).
        var on = await player.PostAsync($"api/systems/{System}/games/{game.Id}/start", null);
        Assert.Equal(HttpStatusCode.BadGateway, on.StatusCode);
        Assert.DoesNotContain("désactivé", (await on.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);

        var settings = new ServerSettingsService(_database);
        settings.SetServerTestModel(new ServerTestModelSettings(Enabled: false, Url: "http://127.0.0.1:1234/v1", Model: "qwen3-14b"));
        Assert.Equal(new ServerTestModelSettings(false, "http://127.0.0.1:1234/v1", "qwen3-14b"), settings.ServerTestModel());
        var off = await player.PostAsync($"api/systems/{System}/games/{game.Id}/start", null);
        Assert.StartsWith("Server Test Model est désactivé", (await off.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);
        var models = (await player.GetFromJsonAsync<ModelsDto>("api/models"))!;
        Assert.DoesNotContain(models.Options, o => o.ServerTest);
        Assert.False(models.Available);
    }

    [Fact]
    public async Task TheStatusRoute_NeedsTheManagementKey_OnTheServersMachine()
    {
        var key = new ServerSettingsService(_database).ManagementKey();
        Assert.Equal(key, new ServerSettingsService(_database).ManagementKey());
        var accountId = _accounts.FindByEmail(TestAccounts.Email)!.Id;
        await using var bridge = new HubConnectionBuilder()
            .WithUrl(new Uri(_factory.Server.BaseAddress, "hubs/bridge"), options =>
            {
                options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.AccessTokenProvider = () => Task.FromResult<string?>(_accounts.IssueBridgeToken(accountId, "PC").Token);
            })
            .Build();
        await bridge.StartAsync();
        await bridge.InvokeAsync<BridgeWelcomeDto>("Hello", new BridgeHelloDto(BridgeProtocol.Version, "0.1", "PC du salon", [new("lm", "LM", "lmstudio", "q")]));

        using var local = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await local.GetAsync("api/manager/status")).StatusCode);
        var request = new HttpRequestMessage(HttpMethod.Get, "api/manager/status");
        request.Headers.Add(ManagerAccess.Header, key);
        var status = (await (await local.SendAsync(request)).Content.ReadFromJsonAsync<ManagerStatusDto>())!;
        var connected = Assert.Single(status.Bridges);
        Assert.Equal((accountId, "PC du salon", 1), (connected.AccountId, connected.MachineName, connected.Modules));

        using var remote = ClientFrom(IPAddress.Parse("203.0.113.5"));
        var remoteRequest = new HttpRequestMessage(HttpMethod.Get, "api/manager/status");
        remoteRequest.Headers.Add(ManagerAccess.Header, key);
        Assert.Equal(HttpStatusCode.NotFound, (await remote.SendAsync(remoteRequest)).StatusCode);
    }

    [Fact]
    public void FullBackups_HoldTheDatabaseAndTheSaves_AndAreRestored()
    {
        var saves = Path.Combine(_saves, "saves-backup");
        var games = AccountSaves.Store(saves, System, 1);
        games.Write("games", "pont", "{ \"avant\": true }");
        var folder = Path.Combine(_saves, "backups");

        var backup = ServerBackups.Create(_database, saves, folder, "manual", new DateTime(2026, 11, 8, 10, 0, 0));
        Assert.Equal(("manual", new DateTime(2026, 11, 8, 10, 0, 0)), (backup.Reason, backup.CreatedAt));

        // Things change after the backup…
        games.Write("games", "pont", "{ \"après\": true }");
        File.WriteAllText(Path.Combine(saves, "nouveau.json"), "{}");
        _accounts.Invite("apres@example.com");

        var safety = ServerBackups.Restore(backup, _database, saves, folder);
        Assert.Equal("before-restore", safety.Reason);
        Assert.Contains("avant", games.Read("games", "pont"));
        Assert.False(File.Exists(Path.Combine(saves, "nouveau.json")));
        Assert.DoesNotContain(new AccountService(_database).Invitations(), i => i.Email == "apres@example.com");
        Assert.Equal(2, ServerBackups.List(folder).Count);

        // Automatic backups: only the last ones are kept.
        for (int i = 0; i < ServerBackups.KeptAutomatic + 2; i++)
            ServerBackups.Create(_database, saves, folder, "update", new DateTime(2026, 11, 9, 0, 0, i));
        Assert.Equal(ServerBackups.KeptAutomatic, ServerBackups.List(folder).Count(b => b.Reason == "update"));
    }

    /// <summary>
    /// Soroto Server stops the server by force: its last changes are left in SQLite's journal, beside the database. A restored
    /// backup is the backup, without them; they are in the safety backup.
    /// </summary>
    [Fact]
    public void ABackup_IsRestored_WithoutTheJournalOfAServerStoppedByForce()
    {
        var stopped = new SorotoDatabase(Path.Combine(_saves, "stopped", SorotoDatabase.FileName));
        var (saves, folder) = (Path.Combine(_saves, "stopped", "saves"), Path.Combine(_saves, "stopped", "backups"));
        var backup = ServerBackups.Create(_database, saves, folder, "manual", new DateTime(2026, 11, 8, 10, 0, 0));
        using (var server = _database.CreateContext())
        {
            // The files as they are while the server runs: a connection that has read the database keeps its journal, where the
            // invitation is.
            server.Database.OpenConnection();
            Assert.Single(server.Accounts);
            _accounts.Invite("apres@example.com");
            foreach (var file in new[] { "", "-wal" })
                File.Copy(_database.Path + file, stopped.Path + file);
        }

        var safety = ServerBackups.Restore(backup, stopped, saves, folder);

        Assert.DoesNotContain(new AccountService(stopped).Invitations(), i => i.Email == "apres@example.com");
        Assert.Equal("ok", DatabaseMaintenance.IntegrityCheck(stopped));
        var before = new SorotoDatabase(Path.Combine(_saves, "before", SorotoDatabase.FileName));
        ServerBackups.Restore(safety, before, Path.Combine(_saves, "before", "saves"), Path.Combine(_saves, "before", "backups"));
        Assert.Contains(new AccountService(before).Invitations(), i => i.Email == "apres@example.com");
    }

    [Fact]
    public async Task SorotoServer_ReadsTheActivity_AndTurnsTheTraceOn()
    {
        var key = new ServerSettingsService(_database).ManagementKey();
        using var local = _factory.CreateClient();
        HttpRequestMessage Request(HttpMethod method, string url, object? body = null)
        {
            var request = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
            request.Headers.Add(ManagerAccess.Header, key);
            return request;
        }

        Assert.Equal(HttpStatusCode.NotFound, (await local.GetAsync("api/manager/trace")).StatusCode);
        Assert.True((await (await local.SendAsync(Request(HttpMethod.Post, "api/manager/trace", new AdminSettingsDto(true)))).Content.ReadFromJsonAsync<AdminSettingsDto>())!.ShowLlmTrace);

        // A turn whose model fails: recorded in the trace and among the recent errors.
        var accountId = _accounts.FindByEmail(TestAccounts.Email)!.Id;
        AccountIsolationTests.SaveThorin(AccountSaves.Store(_saves, System, accountId));
        _accounts.SetModelChoice(accountId, "gm", ModelChoice.ServerTestModule);
        using var player = _factory.CreateClient();
        await TestAccounts.SignInAsync(player);
        var game = (await (await player.PostAsJsonAsync($"api/systems/{System}/games", new NewGameRequest("thorin"))).Content.ReadFromJsonAsync<GameStateDto>())!;
        Assert.Equal(HttpStatusCode.BadGateway, (await player.PostAsync($"api/systems/{System}/games/{game.Id}/start", null)).StatusCode);

        var trace = (await (await local.SendAsync(Request(HttpMethod.Get, "api/manager/trace"))).Content.ReadFromJsonAsync<List<ManagerTraceDto>>())!;
        var turn = Assert.Single(trace);
        Assert.Equal((accountId, System, game.Id, "start"), (turn.AccountId, turn.System, turn.Game, turn.Turn.Kind));
        Assert.NotNull(turn.Turn.Error);
        var status = (await (await local.SendAsync(Request(HttpMethod.Get, "api/manager/status"))).Content.ReadFromJsonAsync<ManagerStatusDto>())!;
        Assert.True(status.ShowLlmTrace);
        Assert.Equal(accountId, Assert.Single(status.RecentErrors!).AccountId);
    }
}
