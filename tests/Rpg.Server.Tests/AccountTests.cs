using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Rpg.Contracts;
using Rpg.Localization;
using Rpg.Server.Data;

namespace Rpg.Server.Tests;

/// <summary>Accounts end to end: anonymous access refused, sign-in and lockout, invitations, passwords, bridge tokens.</summary>
public sealed class AccountTests : IDisposable
{
    private const string Games = "api/systems/srd-5.2.1/games";
    private readonly string _saves = Path.Combine(Path.GetTempPath(), "rpg-account-tests-" + Guid.NewGuid().ToString("N"));
    private readonly AccountService _accounts;
    private readonly WebApplicationFactory<Program> _factory;

    public AccountTests()
    {
        var database = Path.Combine(_saves, "soroto.db");
        _accounts = TestAccounts.Prepare(database);
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Saves", _saves);
            builder.UseSetting("Database", database);
            builder.UseSetting("LlmSettingsFile", Path.Combine(_saves, "llm-settings.json"));
            builder.UseSetting("AdminSettingsFile", Path.Combine(_saves, "admin-settings.json"));
        });
    }

    public void Dispose()
    {
        _factory.Dispose();
        TestAccounts.Release();
        if (Directory.Exists(_saves))
            Directory.Delete(_saves, recursive: true);
    }

    private HttpClient Client()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("fr");
        return client;
    }

    private static async Task<string> ErrorOf(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ErrorResponse>())!.Error;
    }

    [Fact]
    public async Task WithoutAccount_OnlyThePublicRoutesAnswer()
    {
        using var client = Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Games)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("api/systems/srd-5.2.1/characters")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("api/dice/roll", new DiceRollRequest("1d20"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("api/models")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("hubs/game/negotiate?negotiateVersion=1", null)).StatusCode);

        var health = await client.GetFromJsonAsync<System.Text.Json.JsonElement>("api/health");
        Assert.Equal(SorotoVersion.Current, health.GetProperty("version").GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("api/systems")).StatusCode);
        Assert.False((await client.GetFromJsonAsync<SessionDto>("api/auth/session"))!.SignedIn);
        // Unknown API routes stay 404; pages are the web client, which shows its sign-in page.
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("api/nope")).StatusCode);
        var page = await client.GetAsync("games");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal("text/html", page.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task SigningIn_OpensTheApi_AndSigningOutClosesIt()
    {
        using var client = Client();
        Assert.Equal("Adresse e-mail ou mot de passe incorrect.",
            await ErrorOf(await client.PostAsJsonAsync("api/auth/sign-in", new SignInRequest(TestAccounts.Email, "mauvais mot de passe"))));
        Assert.Equal("Adresse e-mail ou mot de passe incorrect.",
            await ErrorOf(await client.PostAsJsonAsync("api/auth/sign-in", new SignInRequest("inconnu@example.com", TestAccounts.Password))));

        // The e-mail is not case-sensitive.
        var session = await (await client.PostAsJsonAsync("api/auth/sign-in", new SignInRequest(" Joueur@Example.com", TestAccounts.Password)))
            .Content.ReadFromJsonAsync<SessionDto>();
        Assert.Equal((true, TestAccounts.Email), (session!.SignedIn, session.Email));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Games)).StatusCode);
        Assert.True((await client.GetFromJsonAsync<SessionDto>("api/auth/session"))!.SignedIn);

        await client.PostAsync("api/auth/sign-out", null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Games)).StatusCode);
    }

    [Fact]
    public async Task TheSessionCookie_IsHttpOnlyAndStrict()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var response = await client.PostAsJsonAsync("api/auth/sign-in", new SignInRequest(TestAccounts.Email, TestAccounts.Password));
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task FailedSignIns_LockTheAccountForAWhile()
    {
        using var client = Client();
        for (int i = 0; i < AccountService.MaxFailedLogins; i++)
            await client.PostAsJsonAsync("api/auth/sign-in", new SignInRequest(TestAccounts.Email, "mauvais mot de passe"));

        var error = await ErrorOf(await client.PostAsJsonAsync("api/auth/sign-in", new SignInRequest(TestAccounts.Email, TestAccounts.Password)));
        Assert.StartsWith("Trop d’essais manqués", error);
        // The bridge goes through the same lock.
        Assert.StartsWith("Trop d’essais manqués",
            await ErrorOf(await client.PostAsJsonAsync("api/auth/bridge-token", new BridgeTokenRequest(TestAccounts.Email, TestAccounts.Password, "PC"))));
    }

    [Fact]
    public async Task AnInvitation_CreatesTheAccountOnce()
    {
        var code = _accounts.Invite("Nouvelle@Example.com").Code;
        using var client = Client();

        var check = await (await client.PostAsJsonAsync("api/auth/invitation", new InvitationCodeRequest(code))).Content.ReadFromJsonAsync<InvitationDto>();
        Assert.Equal(("valid", "nouvelle@example.com", (string?)null), (check!.State, check.Email, check.Message));

        Assert.StartsWith("Le mot de passe doit faire au moins",
            await ErrorOf(await client.PostAsJsonAsync("api/auth/invitation/accept", new AcceptInvitationRequest(code, "court"))));
        Assert.StartsWith("Choisissez un mot de passe différent",
            await ErrorOf(await client.PostAsJsonAsync("api/auth/invitation/accept", new AcceptInvitationRequest(code, "nouvelle@example.com"))));

        var accepted = await client.PostAsJsonAsync("api/auth/invitation/accept", new AcceptInvitationRequest(code, "un long mot de passe"));
        Assert.True(accepted.IsSuccessStatusCode);
        // Signed in right away.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Games)).StatusCode);

        // Single use.
        using var other = Client();
        Assert.StartsWith("Ce lien d’invitation a déjà servi",
            await ErrorOf(await other.PostAsJsonAsync("api/auth/invitation/accept", new AcceptInvitationRequest(code, "un autre mot de passe"))));
        var used = await (await other.PostAsJsonAsync("api/auth/invitation", new InvitationCodeRequest(code))).Content.ReadFromJsonAsync<InvitationDto>();
        Assert.Equal("used", used!.State);
        Assert.Null(used.Email);
        await TestAccounts.SignInAsync(other, "nouvelle@example.com", "un long mot de passe");

        // No second account for the same e-mail.
        Assert.Throws<LocalizedException>(() => _accounts.Invite("nouvelle@example.com"));
    }

    [Fact]
    public async Task ExpiredReplacedAndUnknownInvitations_AreRefusedWithAClearMessage()
    {
        using var client = Client();
        client.DefaultRequestHeaders.AcceptLanguage.Clear();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");

        var expired = _accounts.Invite("tard@example.com", TimeSpan.FromMinutes(-1)).Code;
        var check = await (await client.PostAsJsonAsync("api/auth/invitation", new InvitationCodeRequest(expired))).Content.ReadFromJsonAsync<InvitationDto>();
        Assert.Equal("expired", check!.State);
        Assert.StartsWith("This invitation link has expired", check.Message);
        Assert.StartsWith("This invitation link has expired",
            await ErrorOf(await client.PostAsJsonAsync("api/auth/invitation/accept", new AcceptInvitationRequest(expired, "un long mot de passe"))));

        // A new invitation for the same e-mail replaces the previous one.
        var first = _accounts.Invite("deux@example.com").Code;
        var second = _accounts.Invite("deux@example.com").Code;
        Assert.Equal(InvitationState.Cancelled, _accounts.CheckInvitation(first).State);
        Assert.Equal(InvitationState.Valid, _accounts.CheckInvitation(second).State);

        var unknown = await (await client.PostAsJsonAsync("api/auth/invitation", new InvitationCodeRequest("n-importe-quoi"))).Content.ReadFromJsonAsync<InvitationDto>();
        Assert.Equal("unknown", unknown!.State);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Games)).StatusCode);
    }

    [Fact]
    public async Task ChangingThePassword_EndsTheOtherSessions()
    {
        using var first = Client();
        using var second = Client();
        await TestAccounts.SignInAsync(first);
        await TestAccounts.SignInAsync(second);

        Assert.Equal("Mot de passe actuel incorrect.",
            await ErrorOf(await first.PostAsJsonAsync("api/auth/password", new ChangePasswordRequest("mauvais", "nouveau mot de passe"))));
        var changed = await first.PostAsJsonAsync("api/auth/password", new ChangePasswordRequest(TestAccounts.Password, "nouveau mot de passe"));
        Assert.True(changed.IsSuccessStatusCode, await changed.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, (await first.GetAsync(Games)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await second.GetAsync(Games)).StatusCode);
        using var third = Client();
        await TestAccounts.SignInAsync(third, TestAccounts.Email, "nouveau mot de passe");
    }

    [Fact]
    public async Task ADisabledAccount_IsSignedOut()
    {
        using var client = Client();
        await TestAccounts.SignInAsync(client);
        _accounts.SetDisabled(_accounts.FindByEmail(TestAccounts.Email)!.Id, true);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Games)).StatusCode);
        Assert.Equal("Ce compte est désactivé.",
            await ErrorOf(await client.PostAsJsonAsync("api/auth/sign-in", new SignInRequest(TestAccounts.Email, TestAccounts.Password))));
    }

    [Fact]
    public async Task ABridgeToken_OnlyOpensTheBridgeRoutes_UntilRevoked()
    {
        using var client = Client();
        var issued = await client.PostAsJsonAsync("api/auth/bridge-token", new BridgeTokenRequest(TestAccounts.Email, TestAccounts.Password, "PC du salon"));
        Assert.True(issued.IsSuccessStatusCode, await issued.Content.ReadAsStringAsync());
        var token = (await issued.Content.ReadFromJsonAsync<BridgeTokenDto>())!;
        Assert.True(token.ExpiresAt > DateTime.UtcNow.AddDays(30));
        // Getting a token does not open a browser session.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Games)).StatusCode);

        using var bridge = Client();
        bridge.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        Assert.Equal(TestAccounts.Email, (await bridge.GetFromJsonAsync<BridgeSessionDto>("api/bridge/session"))!.Email);
        Assert.Equal(HttpStatusCode.Unauthorized, (await bridge.GetAsync(Games)).StatusCode);

        var record = Assert.Single(_accounts.BridgeTokens(_accounts.FindByEmail(TestAccounts.Email)!.Id));
        Assert.Equal("PC du salon", record.MachineName);
        Assert.NotNull(record.LastUsedAt);
        Assert.NotEqual(token.Token, record.TokenHash);

        // A browser session does not open the bridge routes.
        await TestAccounts.SignInAsync(client);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("api/bridge/session")).StatusCode);

        Assert.Equal(1, _accounts.RevokeBridgeTokens(record.AccountId));
        Assert.Equal(HttpStatusCode.Unauthorized, (await bridge.GetAsync("api/bridge/session")).StatusCode);
        using var forged = Client();
        forged.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "faux-jeton");
        Assert.Equal(HttpStatusCode.Unauthorized, (await forged.GetAsync("api/bridge/session")).StatusCode);
    }

    [Fact]
    public async Task TheGameHub_RequiresAnAccount()
    {
        await using var anonymous = new HubConnectionBuilder()
            .WithUrl(new Uri(_factory.Server.BaseAddress, "hubs/game"), options =>
            {
                options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
            })
            .Build();
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => anonymous.StartAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);

        var cookie = await TestAccounts.SessionCookieAsync(_factory);
        await using var signedIn = new HubConnectionBuilder()
            .WithUrl(new Uri(_factory.Server.BaseAddress, "hubs/game"), options =>
            {
                options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.Headers["Cookie"] = cookie;
            })
            .Build();
        await signedIn.StartAsync();
        Assert.Equal(HubConnectionState.Connected, signedIn.State);
    }

    [Fact]
    public void TheServer_RefusesToStartWithoutItsDatabase()
    {
        var missing = Path.Combine(_saves, "absente.db");
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.UseSetting("Database", missing));
        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        var notReady = error as DatabaseNotReadyException ?? Assert.IsType<DatabaseNotReadyException>(error.InnerException);
        Assert.Contains("db migrate", notReady.Message);
        Assert.False(File.Exists(missing));
    }
}
