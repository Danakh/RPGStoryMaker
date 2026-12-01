using Rpg.AI.Configuration;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Rpg.AI;
using Rpg.Contracts;
using Rpg.Desktop;
using Rpg.Localization;
using Rpg.Server;
using Rpg.Server.Data;
using Rpg.Systems.Srd521;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Game.Storage;

namespace Rpg.Bridge.Tests;

/// <summary>The bridge application's client against a real ORACLE server: sign-in, token, reconnection, answering model calls.</summary>
public sealed class BridgeClientTests : IAsyncLifetime
{
    private const string Email = "joueur@example.com";
    private const string Password = "mot de passe de test";
    private const string System = "srd-5.2.1";
    private const string Games = $"api/systems/{System}/games";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rpg-bridge-client-tests-" + Guid.NewGuid().ToString("N"));
    private readonly AccountService _accounts;
    private readonly int _accountId;
    private readonly WebApplicationFactory<global::Program> _factory;
    private readonly SecretProtector _secrets;
    private readonly Queue<string> _answers = new();
    private readonly List<BridgeClient> _clients = [];

    public BridgeClientTests()
    {
        var database = new OracleDatabase(Path.Combine(_root, "oracle.db"));
        database.Migrate();
        _accounts = new AccountService(database);
        _accounts.AcceptInvitation(_accounts.Invite(Email).Code, Password, Language.French);
        _accountId = _accounts.FindByEmail(Email)!.Id;
        SaveThorin(AccountSaves.Directory(Path.Combine(_root, "saves"), System, _accountId));
        _factory = new WebApplicationFactory<global::Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Saves", Path.Combine(_root, "saves"));
            builder.UseSetting("Database", database.Path);
            builder.UseSetting("LlmSettingsFile", Path.Combine(_root, "llm-settings.json"));
            builder.UseSetting("AdminSettingsFile", Path.Combine(_root, "admin-settings.json"));
        });
        _secrets = new SecretProtector(Path.Combine(_root, "bridge"));
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var client in _clients)
            await client.DisposeAsync();
        _factory.Dispose();
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private static void SaveThorin(string systemDirectory)
    {
        var catalog = Srd521System.Instance.Catalog;
        var sheet = new CharacterSheet
        {
            Id = "thorin",
            Name = "Thorin",
            SpeciesId = "dwarf",
            BackgroundId = "soldier",
            ClassId = "fighter",
            BaseAbilityScores = new AbilityScores(Strength: 15, Dexterity: 13, Constitution: 14, Intelligence: 10, Wisdom: 12, Charisma: 8),
            AbilityIncreases = new Dictionary<Ability, int> { [Ability.Strength] = 2, [Ability.Constitution] = 1 },
            Choices = new Dictionary<string, IReadOnlyList<string>>
            {
                ["creation.languages"] = ["dwarvish", "giant"],
                ["background.soldier.gamingSet"] = ["dice-set"],
                ["class.fighter.skills"] = ["Perception", "Survival"],
                ["class.fighter.fightingStyle"] = ["fighting-style-defense"],
                ["class.fighter.weaponMastery"] = ["greatsword", "flail", "javelin"],
            },
        };
        new CharacterRepository(new FileDocumentStore(systemDirectory))
            .Save(CharacterCreation.WithFullHitPoints(CharacterCreation.ApplyStartingEquipment(sheet, catalog, "A", "A"), catalog));
    }

    /// <summary>A model answering from the shared queue (an empty queue fails like LM Studio stopped).</summary>
    private ILlmProvider Provider(LlmProviderOptions options, HttpClient http) => new QueueProvider(_answers, options.Model);

    private sealed class QueueProvider(Queue<string> answers, string model) : ILlmProvider
    {
        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default) =>
            answers.TryDequeue(out var answer)
                ? Task.FromResult(new LlmResponse(answer, "stop", null))
                : throw new LlmException("LM Studio ne répond pas (test).", "LM Studio does not answer (test).", failure: LlmFailure.Unreachable);

        public async IAsyncEnumerable<string> StreamAsync(LlmRequest request, [global::System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var answer = (await CompleteAsync(request, cancellationToken)).Content;
            for (int i = 0; i < answer.Length; i += 8)
                yield return answer.Substring(i, Math.Min(8, answer.Length - i));
        }

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([model]);
    }

    private BridgeClient NewClient(string settingsName = "bridge.json")
    {
        var client = new BridgeClient(new JsonFile<BridgeSettings>(Path.Combine(_root, "bridge", settingsName)), _secrets,
            () => _factory.Server.CreateHandler(), HttpTransportType.LongPolling, Provider);
        _clients.Add(client);
        return client;
    }

    private static readonly ModelSettings LmStudio = new() { Id = "lm", Name = "LM Studio", Preset = "lmstudio", BaseUrl = "http://127.0.0.1:1234/v1", Model = "qwen3-14b" };

    private async Task<HttpClient> PlayerAsync()
    {
        var player = _factory.CreateClient();
        player.DefaultRequestHeaders.AcceptLanguage.ParseAdd("fr");
        (await player.PostAsJsonAsync("api/auth/sign-in", new SignInRequest(Email, Password))).EnsureSuccessStatusCode();
        return player;
    }

    private async Task WaitForAsync(Func<bool> condition)
    {
        for (int i = 0; i < 100 && !condition(); i++)
            await Task.Delay(30);
        Assert.True(condition());
    }

    [Fact]
    public async Task TheBridge_SignsIn_AndPlaysTheAccountsGames()
    {
        var client = NewClient();
        client.Settings.Modules = [LmStudio];
        Assert.Null(await client.SignInAsync(_factory.Server.BaseAddress.ToString(), Email, Password, remember: true));
        Assert.Equal(BridgeState.Connected, client.State);

        // The server sees the bridge and its module, tested ready.
        var registry = _factory.Services.GetRequiredService<BridgeRegistry>();
        await WaitForAsync(() => client.Readiness("lm") is { Ready: true });
        Assert.Equal("lm", Assert.Single(registry.Find(_accountId)!.Modules).Id);

        // Secrets are encrypted in the settings file.
        var file = File.ReadAllText(Path.Combine(_root, "bridge", "bridge.json"));
        Assert.DoesNotContain(Password, file);
        Assert.Equal(Password, _secrets.Unprotect(client.Settings.ProtectedPassword));
        Assert.True(client.HasToken);

        using var player = await PlayerAsync();
        var game = (await (await player.PostAsJsonAsync(Games, new NewGameRequest("thorin", Premise: "Un pont."))).Content.ReadFromJsonAsync<GameStateDto>())!;
        _answers.Enqueue("""{ "narration": "Un pont de pierre.", "actions": [] }""");
        var start = await player.PostAsync($"{Games}/{game.Id}/start", null);
        Assert.True(start.IsSuccessStatusCode, await start.Content.ReadAsStringAsync());
        Assert.NotNull(client.LastCallDuration);

        // The model's errors reach the player.
        var failed = await player.PostAsJsonAsync($"{Games}/{game.Id}/input", new PlayerInputRequest("J’avance."));
        Assert.StartsWith("LM Studio ne répond pas (test).", (await failed.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);

        // Modules change without reconnecting.
        await client.SaveModulesAsync([LmStudio, LmStudio with { Id = "ollama", Preset = "ollama", Model = "llama3" }]);
        Assert.Equal(2, registry.Find(_accountId)!.Modules.Count);
    }

    [Fact]
    public async Task ARevokedToken_IsReplacedWithTheRememberedCredentials()
    {
        var client = NewClient();
        Assert.Null(await client.SignInAsync(_factory.Server.BaseAddress.ToString(), Email, Password, remember: true));
        await client.DisposeAsync();
        _accounts.RevokeBridgeTokens(_accountId);

        // Next start of the application: the old token is refused, a new one is obtained on its own.
        var restarted = NewClient();
        Assert.Null(await restarted.ConnectAsync());
        Assert.Equal(BridgeState.Connected, restarted.State);
        Assert.Equal(2, _accounts.BridgeTokens(_accountId).Count);
    }

    [Fact]
    public async Task WithoutRememberMe_ARevokedTokenAsksToSignInAgain()
    {
        var client = NewClient();
        Assert.Null(await client.SignInAsync(_factory.Server.BaseAddress.ToString(), Email, Password, remember: false));
        Assert.Equal("", client.Settings.ProtectedPassword);
        await client.DisposeAsync();
        _accounts.RevokeBridgeTokens(_accountId);

        var restarted = NewClient();
        Assert.NotNull(await restarted.ConnectAsync());
        Assert.Equal(BridgeState.SignedOut, restarted.State);
        Assert.False(restarted.HasToken);
    }

    [Fact]
    public async Task AWrongPassword_IsRefused_AndNothingIsRemembered()
    {
        var client = NewClient();
        var error = await client.SignInAsync(_factory.Server.BaseAddress.ToString(), Email, "mauvais", remember: true);
        Assert.Equal("Adresse e-mail ou mot de passe incorrect.", error?[Language.French]);
        Assert.Equal(BridgeState.SignedOut, client.State);
        Assert.Equal("", client.Settings.ProtectedPassword);
        Assert.False(client.HasToken);

        await client.SignOutAsync();
        Assert.Equal(BridgeState.SignedOut, client.State);
    }

    [Fact]
    public async Task AnUnreachableServer_IsReported()
    {
        var client = new BridgeClient(new JsonFile<BridgeSettings>(Path.Combine(_root, "bridge", "down.json")), _secrets, providers: Provider);
        _clients.Add(client);
        var error = await client.SignInAsync("http://127.0.0.1:1", Email, Password, remember: false);
        Assert.StartsWith("Serveur injoignable", error?[Language.French]);
    }

    [Fact]
    public void Secrets_AreEncrypted_AndDamagedValuesAreIgnored()
    {
        var secret = _secrets.Protect("clé-secrète");
        Assert.NotEqual("clé-secrète", secret);
        Assert.Equal("clé-secrète", _secrets.Unprotect(secret));
        Assert.Null(_secrets.Unprotect("pas du base64 !"));
        Assert.Null(_secrets.Unprotect(Convert.ToBase64String([1, 2, 3])));
        Assert.Equal("", _secrets.Protect(""));
    }
}
