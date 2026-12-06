using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Rpg.AI.Configuration;
using Rpg.Contracts;
using Rpg.Server.Data;

namespace Rpg.Server.Tests;

/// <summary>
/// Soroto on the player's machine (<c>Mode: local</c>): no account to create, no sign-in, the database made at start-up, the
/// machine's own models; and none of it on the public server.
/// </summary>
public sealed class LocalModeTests : IDisposable
{
    private const string System = "srd-5.2.1";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "rpg-local-tests-" + Guid.NewGuid().ToString("N"));

    public LocalModeTests()
    {
        // A model already set up (and the machine searched once): the test does not look for LM Studio or Claude Code.
        new JsonFile<LocalModelSettings>(Path.Combine(_folder, "models.json")).Save(new LocalModelSettings
        {
            Detected = true,
            Modules = [new ModelSettings { Id = "lm", Name = "LM Studio — qwen", Preset = "lmstudio", BaseUrl = "http://127.0.0.1:1/v1", Model = "qwen" }],
        });
    }

    public void Dispose()
    {
        TestAccounts.Release();
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    private WebApplicationFactory<Program> Factory(IPAddress? client = null, bool local = true) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            if (local)
            {
                builder.UseSetting("Mode", "local");
                builder.UseSetting("DataFolder", _folder);
            }
            else
            {
                builder.UseSetting("Database", Path.Combine(_folder, "public.db"));
                builder.UseSetting("Saves", Path.Combine(_folder, "public-saves"));
            }
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter>(new ClientAddress(client ?? IPAddress.Loopback)));
        });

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

    [Fact]
    public async Task TheMachine_IsSignedIn_WithoutAccountNorDatabaseToPrepare()
    {
        using var factory = Factory();
        using var client = factory.CreateClient();
        var session = await client.GetFromJsonAsync<SessionDto>("api/auth/session");
        Assert.True(session!.SignedIn);
        Assert.True(session.Local);
        Assert.Equal(DatabaseState.Ready, new SorotoDatabase(Path.Combine(_folder, "soroto.db")).State);

        // Games and characters without signing in: the saves are in the data folder.
        var characters = await client.GetFromJsonAsync<List<CharacterSummaryDto>>($"api/systems/{System}/characters");
        Assert.Contains(characters!, c => c.Pregenerated);
        var created = await client.PostAsJsonAsync($"api/systems/{System}/games", new NewGameRequest(characters!.First().Id));
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        Assert.True(File.Exists(Path.Combine(_folder, "saves", Rpg.Storage.SavesDatabase.FileName)));
    }

    [Fact]
    public async Task TheModels_AreTheMachines_WithoutBridgeNorServerTestModel()
    {
        using var factory = Factory();
        using var client = factory.CreateClient();
        var models = await client.GetFromJsonAsync<ModelsDto>("api/models");
        Assert.True(models!.Local);
        var option = Assert.Single(models.Options);
        Assert.Equal("lm", option.Id);
        Assert.Equal("lm", models.Effective["gm"]);
    }

    [Fact]
    public async Task ARequestFromElsewhere_GetsNothing()
    {
        using var factory = Factory(IPAddress.Parse("192.168.1.20"));
        using var client = factory.CreateClient();
        Assert.False((await client.GetFromJsonAsync<SessionDto>("api/auth/session"))!.SignedIn);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync($"api/systems/{System}/games")).StatusCode);
    }

    /// <summary>The public server never registers the local account nor runs models itself.</summary>
    [Fact]
    public async Task ThePublicServer_HasNoLocalAccount_NorLocalModels()
    {
        TestAccounts.Prepare(Path.Combine(_folder, "public.db"));
        using var factory = Factory(local: false);
        Assert.Null(factory.Services.GetService<LocalModules>());
        Assert.IsType<BridgeModules>(factory.Services.GetRequiredService<IModelModules>());
        var schemes = await factory.Services.GetRequiredService<IAuthenticationSchemeProvider>().GetAllSchemesAsync();
        Assert.DoesNotContain(schemes, s => s.Name == LocalMode.Scheme);
        using var client = factory.CreateClient();
        Assert.False((await client.GetFromJsonAsync<SessionDto>("api/auth/session"))!.SignedIn);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync($"api/systems/{System}/games")).StatusCode);
    }

    [Fact]
    public async Task TheAssistant_RecommendsModels_AndAddsOneFromTheBrowser()
    {
        using var factory = Factory();
        using var client = factory.CreateClient();
        var setup = await client.GetFromJsonAsync<ModelSetupDto>("api/local/setup?lang=en");
        Assert.Contains(setup!.Hosted, m => m.Preset == "claude-code");
        Assert.Contains(setup.Hosted, m => m.NeedsKey);
        Assert.NotEmpty(setup.Tiers);
        Assert.All(setup.Tiers.SelectMany(t => t.Models), m => Assert.False(string.IsNullOrEmpty(m.Note)));
        Assert.Equal("https://soroto.example/", LocalSetup.DemoUrl(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Repository"] = "owner/repo", ["Site"] = "https://soroto.example/" }).Build()));

        // A key is required where the service needs one; an unknown type is refused.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("api/local/models", new LocalModelRequest("openrouter", "x"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("api/local/models", new LocalModelRequest("server-test", ""))).StatusCode);

        var added = await client.PostAsJsonAsync("api/local/models", new LocalModelRequest("ollama", "gemma4:12b", ContextTokens: 32768, Name: "Ollama — Gemma"));
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        var option = (await added.Content.ReadFromJsonAsync<ModelOptionDto>())!;
        var models = await client.GetFromJsonAsync<ModelsDto>("api/models");
        Assert.Contains(models!.Options, o => o.Id == option.Id && o.Name == "Ollama — Gemma");
        var saved = factory.Services.GetRequiredService<LocalModules>().Settings.Single(m => m.Id == option.Id);
        Assert.Equal(32768, saved.ContextTokens);
        Assert.Equal("ollama", saved.Preset);
    }

    [Fact]
    public async Task ThePublicServer_HasNoAssistantRoutes()
    {
        TestAccounts.Prepare(Path.Combine(_folder, "public.db"));
        using var factory = Factory(local: false);
        using var client = factory.CreateClient();
        await TestAccounts.SignInAsync(client);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("api/local/setup")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("api/local/models", new LocalModelRequest("ollama", "x"))).StatusCode);
    }

    [Fact]
    public async Task ADiagnostic_ZipsTheGame_WithoutAddressesNorKeys()
    {
        using var factory = Factory();
        using var client = factory.CreateClient();
        var characters = await client.GetFromJsonAsync<List<CharacterSummaryDto>>($"api/systems/{System}/characters");
        var game = await (await client.PostAsJsonAsync($"api/systems/{System}/games", new NewGameRequest(characters!.First().Id))).Content.ReadFromJsonAsync<GameSummaryDto>();
        Directory.CreateDirectory(Path.Combine(_folder, "logs"));
        File.WriteAllText(Path.Combine(_folder, "logs", "soroto-20261205.log"), "Cannot reach the LLM server (http://192.168.1.5:1234/v1) with sk-abcdefghijklmnop1234");

        using var response = await client.GetAsync($"api/admin/systems/{System}/games/{game!.Id}/diagnostic");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/zip", response.Content.Headers.ContentType?.MediaType);
        using var zip = new System.IO.Compression.ZipArchive(await response.Content.ReadAsStreamAsync());
        var names = zip.Entries.Select(e => e.FullName).ToList();
        Assert.Contains("README.txt", names);
        Assert.Contains("about.json", names);
        Assert.Contains("game.json", names);
        Assert.Contains("logs/soroto-20261205.log", names);
        string Read(string name)
        {
            using var reader = new StreamReader(zip.GetEntry(name)!.Open());
            return reader.ReadToEnd();
        }
        var about = Read("about.json");
        Assert.Contains("LM Studio — qwen", about);
        Assert.DoesNotContain("127.0.0.1", about);
        var log = Read("logs/soroto-20261205.log");
        Assert.DoesNotContain("192.168.1.5", log);
        Assert.DoesNotContain("sk-abcdefghijklmnop1234", log);
        Assert.Contains("<url>", log);
        Assert.Contains(game.Id, Read("game.json"));
    }

    [Fact]
    public async Task ADiagnostic_IsNotOfferedElsewhere()
    {
        using var factory = Factory(IPAddress.Parse("192.168.1.20"));
        Assert.Equal(HttpStatusCode.NotFound, (await factory.CreateClient().GetAsync($"api/admin/systems/{System}/games/any/diagnostic")).StatusCode);
    }
}
