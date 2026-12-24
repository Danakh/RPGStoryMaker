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
using Rpg.Localization;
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

    private WebApplicationFactory<Program> Factory(IPAddress? client = null, bool local = true, HttpMessageHandler? runtimes = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            if (local)
            {
                builder.UseSetting("Mode", "local");
                builder.UseSetting("DataFolder", _folder);
                // Never the machine's own LM Studio or Ollama.
                builder.UseSetting("LocalRuntimes:LmStudio", "http://127.0.0.1:1/v1");
                builder.UseSetting("LocalRuntimes:Ollama", "http://127.0.0.1:1/v1");
                builder.UseSetting("LocalRuntimes:ImageServer", "http://127.0.0.1:1");
                if (runtimes is not null)
                    builder.ConfigureServices(services => services.AddSingleton(provider => new LocalInstalls(new HttpClient(runtimes),
                        "http://127.0.0.1:1234/v1", "http://127.0.0.1:11434/v1", provider.GetRequiredService<LocalModules>())));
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
    public async Task TheImageAssistant_KeepsTheMachinesImageModel_WithItsKeyProtected()
    {
        using var factory = Factory();
        using var client = factory.CreateClient();
        var empty = await client.GetFromJsonAsync<ImageSetupDto>("api/images/model");
        Assert.Null(empty!.Model);
        Assert.Contains(empty.Recommended, m => m.Id == "soroto-z-image-turbo" && m.Recipe.Contains("diffusion_models/", StringComparison.Ordinal));

        // Nothing answers on port 1: saved all the same, with the reason.
        var scan = await (await client.PostAsJsonAsync("api/images/scan", new ImageModelScanRequest("sd-cpp", "http://127.0.0.1:1"))).Content.ReadFromJsonAsync<ImageModelScanDto>();
        Assert.NotNull(scan!.Problem);
        var saved = await client.PostAsJsonAsync("api/images/model", new ImageModelRequest("openai-images", "http://127.0.0.1:1/v1", ApiKey: "sk-secret-image-key", Width: 768, Height: 960));
        var setup = await saved.Content.ReadFromJsonAsync<ImageSetupDto>();
        Assert.False(setup!.Model!.Ready);
        Assert.True(setup.Model.HasKey);
        Assert.Null(setup.Model.Steps);
        Assert.Equal("openai-images", (await client.GetFromJsonAsync<ModelsDto>("api/models"))!.Images?.Preset);
        var file = await File.ReadAllTextAsync(Path.Combine(_folder, "images.json"));
        Assert.Contains("openai-images", file);
        Assert.DoesNotContain("sk-secret-image-key", file);

        // The games can draw now (the image model is the machine's).
        var game = await (await client.PostAsJsonAsync($"api/systems/{System}/games", new NewGameRequest("pregen-thorin"))).Content.ReadFromJsonAsync<GameStateDto>();
        Assert.True((await client.GetFromJsonAsync<GamePortraitsDto>($"api/systems/{System}/games/{game!.Id}/portraits"))!.CanDraw);

        await client.DeleteAsync("api/images/model");
        Assert.Null((await client.GetFromJsonAsync<ModelsDto>("api/models"))!.Images);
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
        Assert.Null(factory.Services.GetService<LocalImages>());
        Assert.Null(factory.Services.GetService<Rpg.Hosting.IImageModels>());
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
    public async Task TheAssistant_TicksSubscriptionModels_EachSetUpOnce()
    {
        using var factory = Factory();
        using var client = factory.CreateClient();
        var setup = (await client.GetFromJsonAsync<ModelSetupDto>("api/local/setup?lang=en"))!;
        Assert.Equal(["haiku", "sonnet", "opus"], setup.Hosted.Single(m => m.Preset == "claude-code").Variants);
        Assert.Equal("", setup.Hosted.Single(m => m.Preset == "codex").Variants![0]);
        Assert.Null(setup.Hosted.Single(m => m.Preset == "openrouter").Variants);

        // Ticked twice, Claude Code's Haiku is set up once; unticked, it is gone (every copy of it).
        var modules = factory.Services.GetRequiredService<LocalModules>();
        var first = (await (await client.PostAsJsonAsync("api/local/models", new LocalModelRequest("claude-code", "haiku", Name: "Claude Code — Haiku"))).Content.ReadFromJsonAsync<ModelOptionDto>())!;
        var again = (await (await client.PostAsJsonAsync("api/local/models", new LocalModelRequest("claude-code", " Haiku "))).Content.ReadFromJsonAsync<ModelOptionDto>())!;
        Assert.Equal(first.Id, again.Id);
        Assert.Single(modules.Settings, m => m.Preset == "claude-code" && m.Model == "haiku");
        await client.PostAsJsonAsync("api/local/models", new LocalModelRequest("claude-code", "opus"));
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("api/local/models/remove", new LocalModelRemoveRequest("claude-code", "haiku"))).StatusCode);
        Assert.DoesNotContain(modules.Settings, m => m.Model == "haiku");
        Assert.Contains(modules.Settings, m => m.Preset == "claude-code" && m.Model == "opus");
    }

    [Fact]
    public void CodexModels_AreThoseOfItsPicker_ByPriority()
    {
        var folder = Directory.CreateTempSubdirectory("soroto-codex-");
        try
        {
            var cache = Path.Combine(folder.FullName, "models_cache.json");
            File.WriteAllText(cache, """
                { "models": [
                  { "slug": "gpt-mini", "visibility": "list", "priority": 23 },
                  { "slug": "auto-review", "visibility": "hide", "priority": 1 },
                  { "slug": "gpt-big", "visibility": "list", "priority": 9 } ] }
                """);
            Assert.Equal(["gpt-big", "gpt-mini"], CodexModels.Listed(cache));
            Assert.Empty(CodexModels.Listed(Path.Combine(folder.FullName, "missing.json")));
            File.WriteAllText(cache, "not json");
            Assert.Empty(CodexModels.Listed(cache));
            Assert.Equal(["", "gpt-big"], LocalSetup.Describe(null, Language.English, null, ["gpt-big"]).Hosted.Single(m => m.Preset == "codex").Variants);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    /// <summary>A fake LM Studio (REST v1) whose downloads finish when asked again.</summary>
    private sealed class FakeLmStudio : HttpMessageHandler
    {
        public Dictionary<string, bool> Models { get; } = new() { ["other-model"] = true };
        public List<string> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Calls.Add($"{path} {body}".Trim());
            string answer;
            lock (Models)
            {
                switch (path)
                {
                    case "/api/v1/models":
                        answer = $$"""{ "models": [ {{string.Join(", ", Models.Select(m => $$"""{ "type": "llm", "key": "{{m.Key}}", "loaded_instances": [{{(m.Value ? $$"""{ "id": "{{m.Key}}" }""" : "")}}] }"""))}} ] }""";
                        break;
                    case "/api/v1/models/download":
                        answer = """{ "job_id": "job_1", "status": "downloading", "total_size_bytes": 1000 }""";
                        break;
                    case "/api/v1/models/download/status/job_1":
                        answer = """{ "job_id": "job_1", "status": "completed", "total_size_bytes": 1000, "downloaded_bytes": 1000 }""";
                        Models["qwen4-35b-a3b-gguf"] = false;
                        break;
                    case "/api/v1/models/load":
                        var key = global::System.Text.Json.JsonDocument.Parse(body).RootElement.GetProperty("model").GetString()!;
                        Models[key] = true;
                        answer = "{}";
                        break;
                    case "/api/v1/models/unload":
                        Models[global::System.Text.Json.JsonDocument.Parse(body).RootElement.GetProperty("instance_id").GetString()!] = false;
                        answer = "{}";
                        break;
                    default:
                        return new HttpResponseMessage(HttpStatusCode.NotFound);
                }
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer, global::System.Text.Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public async Task TheAssistant_DownloadsThenLoadsTheRecommendedModel_AndAddsIt()
    {
        var lmStudio = new FakeLmStudio();
        using var factory = Factory(runtimes: lmStudio);
        using var client = factory.CreateClient();
        var setup = (await client.GetFromJsonAsync<ModelSetupDto>("api/local/setup?lang=en"))!;
        var first = setup.Tiers.OrderByDescending(t => t.MinVideoMemoryGb).First().Models[0];
        Assert.Equal("Qwen4 35B A3B", first.Name);
        Assert.Equal(29, first.DownloadGb);
        var name = Uri.EscapeDataString(first.Name);

        var state = await client.GetFromJsonAsync<LocalModelStateDto>($"api/local/recommended?name={name}");
        Assert.Equal(("lmstudio", "missing"), (state!.Runtime, state.Status));

        state = await Post("api/local/recommended/download");
        Assert.Contains(lmStudio.Calls, c => c.StartsWith("/api/v1/models/download", StringComparison.Ordinal) && c.Contains("UD-IQ3_XXS", StringComparison.Ordinal));
        // The fake finishes the download when asked how it goes: the model is on disk.
        Assert.Equal("present", state.Status);
        Assert.Equal("qwen4-35b-a3b-gguf", state.ModelId);

        state = await Post("api/local/recommended/load");
        for (int i = 0; i < 50 && state.Status == "loading"; i++)
        {
            await Task.Delay(50);
            state = (await client.GetFromJsonAsync<LocalModelStateDto>($"api/local/recommended?name={name}"))!;
        }
        Assert.Equal("loaded", state.Status);
        Assert.False(lmStudio.Models["other-model"]);
        Assert.Contains(lmStudio.Calls, c => c.StartsWith("/api/v1/models/load", StringComparison.Ordinal) && c.Contains("\"context_length\":32768", StringComparison.Ordinal));
        var added = factory.Services.GetRequiredService<LocalModules>().Settings.Single(m => m.Model == "qwen4-35b-a3b-gguf");
        Assert.Equal(("lmstudio", 32768), (added.Preset, added.ContextTokens));

        // Loading again adds nothing more.
        await Post("api/local/recommended/load");
        Assert.Single(factory.Services.GetRequiredService<LocalModules>().Settings, m => m.Model == "qwen4-35b-a3b-gguf");

        async Task<LocalModelStateDto> Post(string url)
        {
            var response = await client.PostAsJsonAsync(url, new LocalRecommendedRequest(first.Name));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<LocalModelStateDto>())!;
        }
    }

    [Fact]
    public async Task TheAssistant_ListsTheModelsLmStudioHas_LoadedFirst_AndAddsThePickedOne()
    {
        var lmStudio = new FakeLmStudio();
        lmStudio.Models["a-model"] = false;
        lmStudio.Models["other-model"] = true;
        using var factory = Factory(runtimes: lmStudio);
        using var client = factory.CreateClient();

        var present = (await client.GetFromJsonAsync<List<LocalRuntimeModelDto>>("api/local/runtime-models"))!;
        Assert.Equal([new LocalRuntimeModelDto("lmstudio", "other-model", true), new LocalRuntimeModelDto("lmstudio", "a-model", false)], present);

        var response = await client.PostAsJsonAsync("api/local/models", new LocalModelRequest("lmstudio", "a-model", ContextTokens: 32768));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var modules = factory.Services.GetRequiredService<LocalModules>();
        Assert.Equal(32768, modules.Settings.Single(m => m.Model == "a-model").ContextTokens);

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("api/local/models/remove", new LocalModelRemoveRequest("lmstudio", "a-model"))).StatusCode);
        Assert.DoesNotContain(modules.Settings, m => m.Model == "a-model");
    }

    [Fact]
    public async Task TheAssistant_WithoutLmStudioNorOllama_SaysSo()
    {
        using var factory = Factory();
        using var client = factory.CreateClient();
        var state = await client.GetFromJsonAsync<LocalModelStateDto>($"api/local/recommended?name={Uri.EscapeDataString("Gemma 4 12B")}");
        Assert.Equal(("no-runtime", null), (state!.Status, state.Runtime));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("api/local/recommended/load", new LocalRecommendedRequest("nope"))).StatusCode);
    }

    [Fact]
    public async Task SwitchingLmStudioModels_IsKept_AndWrapsTheLmStudioModels()
    {
        using var factory = Factory();
        using var client = factory.CreateClient();
        Assert.False((await client.GetFromJsonAsync<ModelsDto>("api/models"))!.SwitchLmStudio);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("api/local/models/switching", new LocalSwitchingRequest(true))).StatusCode);
        Assert.True((await client.GetFromJsonAsync<ModelsDto>("api/models"))!.SwitchLmStudio);

        var modules = factory.Services.GetRequiredService<LocalModules>();
        // Inside the wait for the graphics card a portrait may hold.
        Assert.IsType<Rpg.AI.LmStudioSwitchingProvider>(Assert.IsType<Rpg.AI.GpuGatedProvider>(modules.Provider(modules.AccountId, "lm")).Inner);
        // Saving the models from the Soroto window keeps the setting.
        await modules.SaveAsync(modules.Settings);
        Assert.True(new JsonFile<LocalModelSettings>(Path.Combine(_folder, "models.json")).Load().SwitchLmStudio);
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
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("api/local/recommended/load", new LocalRecommendedRequest("Gemma 4 12B"))).StatusCode);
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
