using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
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
}
