using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Rpg.AI;
using Rpg.Contracts;
using Rpg.Core.Systems;
using Rpg.Localization;
using Rpg.Hosting;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>
/// The models of Soroto in the browser (<see cref="PageModels"/>), set up through the page's API: an OpenAI-compatible server
/// and the Soroto bridge, both answered by a fake network (nothing leaves the test), the choice per role, what the browser keeps.
/// </summary>
public class PageModelsTests
{
    private const string System = "srd-5.2.1";

    /// <summary>The network the page sees: an OpenAI-compatible server and a bridge, both recording what they are sent.</summary>
    private sealed class FakeNetwork : HttpMessageHandler
    {
        public List<(string Url, string? Authorization, string Body)> Requests { get; } = [];

        /// <summary>The bridge has the streamed route (else it is an older one: 404).</summary>
        public bool StreamingBridge { get; init; }

        /// <summary>Streamed requests that asked the browser to hand the body over as it arrives.</summary>
        public int StreamedResponsesAsked { get; private set; }

        public Queue<string> Answers { get; } = new();

        /// <summary>The next answer; once they are spent, an answer no schema accepts (a writer's corrections ask again).</summary>
        private string Next() => Answers.TryDequeue(out var answer) ? answer : "not an answer";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((url, request.Headers.Authorization?.ToString(), body));
            if (request.AsksStreamedResponse())
                StreamedResponsesAsked++;
            if (url.EndsWith("/chat/completions", StringComparison.Ordinal) && body.Contains("\"stream\":true", StringComparison.Ordinal))
                return Streamed("text/event-stream", Pieces(Next())
                    .Select(piece => "data: " + JsonSerializer.Serialize(new { choices = new[] { new { delta = new { content = piece } } } }) + "\n\n")
                    .Append("data: [DONE]\n\n"));
            if (url.EndsWith(BridgePageProtocol.Stream, StringComparison.Ordinal))
            {
                if (!StreamingBridge)
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
                var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
                var answerText = Next();
                return Streamed(BridgePageProtocol.NdJson, Pieces(answerText)
                    .Select(piece => JsonSerializer.Serialize(new BridgePageStreamLineDto(Chunk: piece), web) + "\n")
                    .Append(JsonSerializer.Serialize(new BridgePageStreamLineDto(Result: new BridgeResultDto(answerText, "stop")), web) + "\n"));
            }
            object answer = url switch
            {
                _ when url.EndsWith("/models", StringComparison.Ordinal) => new { data = new[] { new { id = "vendor/model:free" } } },
                _ when url.EndsWith("/chat/completions", StringComparison.Ordinal) => new
                {
                    choices = new[] { new { message = new { role = "assistant", content = Next() }, finish_reason = "stop" } },
                },
                _ when url.EndsWith(BridgePageProtocol.Modules, StringComparison.Ordinal) => request.Headers.Authorization?.Parameter == "the-key"
                    ? new BridgePageInfoDto(1, "test", "PC-de-test", [new BridgeModuleDto("cc", "Claude Code", "claude-code", "sonnet")])
                    : null!,
                _ when url.EndsWith(BridgePageProtocol.Complete, StringComparison.Ordinal) => new BridgeResultDto(Next(), "stop"),
                _ => null!,
            };
            if (answer is null)
                return new HttpResponseMessage(url.Contains("/soroto/", StringComparison.Ordinal) ? HttpStatusCode.Unauthorized : HttpStatusCode.NotFound);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(answer, new JsonSerializerOptions(JsonSerializerDefaults.Web)), Encoding.UTF8, "application/json"),
            };
        }
    }

    /// <summary>An answer cut in pieces of 12 characters, as a model streams it.</summary>
    private static IEnumerable<string> Pieces(string text) =>
        Enumerable.Range(0, (text.Length + 11) / 12).Select(i => text.Substring(i * 12, Math.Min(12, text.Length - i * 12)));

    private static HttpResponseMessage Streamed(string contentType, IEnumerable<string> lines) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(string.Concat(lines), Encoding.UTF8, contentType),
    };

    /// <summary>What a turn played in the page sends the play page, in order.</summary>
    private sealed class TurnEvents : IGameTurnEvents
    {
        public List<string> Events { get; } = [];

        public string Streamed { get; private set; } = "";

        public void NarrationDelta(string text)
        {
            Streamed += text;
            Events.Add("delta");
        }

        public void NarrationDiscarded() => Events.Add("discarded");

        public void NarrationRetried() => Events.Add("retried");

        public void NarrationWithheld() => Events.Add("withheld");

        public void EncounterUpdated(EncounterUpdateDto update) => Events.Add("encounter");

        public void Output(GameOutputDto output) => Events.Add("output:" + output.Kind);
    }

    private sealed record Page(DemoBackend Backend, HttpClient Client, FakeNetwork Network, Func<string?> Saved);

    private static Page Open(string? saved = null, FakeNetwork? network = null)
    {
        network ??= new FakeNetwork();
        var browser = saved;
        var systems = new RuleSystemRegistry().Register(Srd521System.Instance);
        var backend = new DemoBackend([Srd521GameRules.Instance], systems,
            models: new PageModels(() => browser, json => browser = json, new HttpClient(network)));
        var client = new HttpClient(backend.Api) { BaseAddress = new Uri("https://example.github.io/soroto/") };
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");
        return new Page(backend, client, network, () => browser);
    }

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static readonly PageModelRequest OpenRouter = new(null, "", "openrouter", "", "vendor/model:free", "sk-secret");

    [Fact]
    public async Task WithoutAModel_NothingPlays_AndThePlayerIsSentToTheTools()
    {
        var page = Open();
        var models = (await page.Client.GetFromJsonAsync<ModelsDto>("api/models"))!;
        Assert.False(models.Available);
        Assert.Null(models.Effective["gm"]);
        Assert.Empty(models.Options);

        var games = $"api/systems/{System}/games";
        var state = await Read<GameStateDto>(await page.Client.PostAsJsonAsync(games, new NewGameRequest("pregen-thorin", Premise: "A stone bridge.")));
        var start = await page.Client.PostAsync($"{games}/{state.Id}/start", null);
        Assert.False(start.IsSuccessStatusCode);
        Assert.Contains("Tools", (await start.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);
    }

    [Fact]
    public async Task AModelAdded_PlaysTheGame_AndItsKeyStaysInTheBrowser()
    {
        var page = Open();
        var settings = await Read<PageModelsDto>(await page.Client.PostAsJsonAsync("api/page/models", OpenRouter));
        var model = Assert.Single(settings.Models);
        Assert.True(model.HasKey);
        Assert.Equal("https://openrouter.ai/api/v1", model.BaseUrl);
        Assert.DoesNotContain("sk-secret", JsonSerializer.Serialize(settings));

        // Tested, ready, and the game master by default.
        var models = (await page.Client.GetFromJsonAsync<ModelsDto>("api/models"))!;
        Assert.Equal("page-1", models.Effective["gm"]);
        Assert.True(models.Options.Single(o => o.Id == "page-1").Ready);

        var games = $"api/systems/{System}/games";
        var state = await Read<GameStateDto>(await page.Client.PostAsJsonAsync(games, new NewGameRequest("pregen-thorin", Premise: "A stone bridge.")));
        page.Network.Answers.Enqueue("""{ "narration": "A stone bridge over a dark river.", "actions": [] }""");
        var turn = await Read<GameTurnResponse>(await page.Client.PostAsync($"{games}/{state.Id}/start", null));
        Assert.Contains(turn.Outputs, o => o.Text.Contains("A stone bridge over a dark river.", StringComparison.Ordinal));
        var call = page.Network.Requests.Last(r => r.Url.EndsWith("/chat/completions", StringComparison.Ordinal));
        Assert.Equal("Bearer sk-secret", call.Authorization);
        Assert.Contains("vendor/model:free", call.Body);

        // The browser keeps the settings, key included; a new page finds them.
        Assert.Contains("sk-secret", page.Saved());
        var reopened = Open(page.Saved());
        Assert.True(Assert.Single((await reopened.Client.GetFromJsonAsync<PageModelsDto>("api/page/models"))!.Models).HasKey);

        // Changing it without a key keeps the key; removing it leaves no model.
        await Read<PageModelsDto>(await page.Client.PostAsJsonAsync("api/page/models", OpenRouter with { Id = "1", ApiKey = null, Name = "Free" }));
        Assert.Contains("sk-secret", page.Saved());
        await page.Client.DeleteAsync("api/page/models/1");
        Assert.Null((await page.Client.GetFromJsonAsync<ModelsDto>("api/models"))!.Effective["gm"]);
    }

    [Fact]
    public async Task TheBridge_LendsItsModules_WithItsKey()
    {
        var page = Open();
        var refused = await Read<PageModelsDto>(await page.Client.PostAsJsonAsync("api/page/bridge", new PageBridgeRequest("localhost:5056", "wrong")));
        Assert.False(refused.Bridge!.Connected);
        Assert.Contains("key", refused.Bridge.Problem);

        var settings = await Read<PageModelsDto>(await page.Client.PostAsJsonAsync("api/page/bridge", new PageBridgeRequest("", "the-key")));
        Assert.True(settings.Bridge!.Connected);
        Assert.Equal("PC-de-test", settings.Bridge.Machine);
        Assert.Equal(BridgePageProtocol.DefaultUrl, settings.Bridge.Url);

        var models = await Read<ModelsDto>(await page.Client.PostAsJsonAsync("api/models/choice", new ModelChoiceRequest("author", "bridge-cc")));
        Assert.True(models.BridgeConnected);
        Assert.Equal("bridge-cc", models.Effective["author"]);
        Assert.Equal("bridge-cc", models.Effective["gm"]);

        // A content written by the bridge's module.
        page.Network.Answers.Enqueue("not a world");
        await page.Client.PostAsJsonAsync($"api/systems/{System}/content/generate", new AuthoringPromptRequest("world", "en", "An archipelago"));
        var call = page.Network.Requests.Last();
        Assert.EndsWith(BridgePageProtocol.Complete, call.Url);
        Assert.Equal("Bearer the-key", call.Authorization);
        Assert.Contains("\"module\":\"cc\"", call.Body);

        // Forgotten: its choices go back to the default.
        var forgotten = await page.Client.DeleteAsync("api/page/bridge");
        Assert.True(forgotten.IsSuccessStatusCode);
        Assert.Null((await page.Client.GetFromJsonAsync<ModelsDto>("api/models"))!.Effective["author"]);
    }

    [Fact]
    public async Task ChoosingAType_ScansTheServerModels_WithTheTypedOrSavedKey()
    {
        var page = Open();

        var scan = await Read<PageModelScanDto>(await page.Client.PostAsJsonAsync("api/page/models/scan",
            new PageModelScanRequest("openrouter", "https://openrouter.ai/api/v1/", "sk-typed")));
        Assert.Equal(["vendor/model:free"], scan.Models);
        Assert.Null(scan.Problem);
        Assert.Equal(("https://openrouter.ai/api/v1/models", "Bearer sk-typed"), (page.Network.Requests[^1].Url, page.Network.Requests[^1].Authorization));

        // Editing a saved model: an empty key field uses its saved key.
        await Read<PageModelsDto>(await page.Client.PostAsJsonAsync("api/page/models", OpenRouter));
        await Read<PageModelScanDto>(await page.Client.PostAsJsonAsync("api/page/models/scan", new PageModelScanRequest("openrouter", "", "", "1")));
        Assert.Equal("Bearer sk-secret", page.Network.Requests[^1].Authorization);

        // Nothing is saved by a scan, and a bad address is a problem to show, not an error.
        var count = page.Network.Requests.Count;
        var bad = await Read<PageModelScanDto>(await page.Client.PostAsJsonAsync("api/page/models/scan", new PageModelScanRequest("openai-compatible", "localhost:1234")));
        Assert.Empty(bad.Models);
        Assert.Contains("Invalid server address", bad.Problem);
        Assert.Equal(count, page.Network.Requests.Count);
        Assert.Single((await Read<PageModelsDto>(await page.Client.GetAsync("api/page/models"))).Models);
    }

    [Fact]
    public async Task ATurnPlayedInThePage_StreamsTheNarration_AsTheModelWritesIt()
    {
        var page = Open();
        await Read<PageModelsDto>(await page.Client.PostAsJsonAsync("api/page/models", OpenRouter));
        var games = $"api/systems/{System}/games";
        var state = await Read<GameStateDto>(await page.Client.PostAsJsonAsync(games, new NewGameRequest("pregen-thorin", Premise: "A stone bridge.")));

        const string narration = "A stone bridge over a dark river, and a lantern swinging on the far side.";
        page.Network.Answers.Enqueue($$"""{ "narration": "{{narration}}", "actions": [] }""");
        var events = new TurnEvents();
        var turn = await page.Backend.PlayAsync(GameTurnKind.Start, System, state.Id, null, Language.English, events);

        // The narration came piece by piece, then as the turn's narration output; the result holds it too.
        Assert.True(events.Events.Count(e => e == "delta") > 3, string.Join(", ", events.Events));
        Assert.Equal(narration, events.Streamed);
        Assert.True(events.Events.IndexOf("output:narration") > events.Events.LastIndexOf("delta"));
        Assert.Contains(turn.Outputs, o => o.Kind == "narration" && o.Text.Contains(narration, StringComparison.Ordinal));
        Assert.True(turn.State.IsStarted);
        Assert.Contains("\"stream\":true", page.Network.Requests.Last(r => r.Url.EndsWith("/chat/completions", StringComparison.Ordinal)).Body);
        Assert.True(page.Network.StreamedResponsesAsked > 0);

        // The player's text is checked as by the API, and a model failure is explained (the game did not change).
        var empty = await Assert.ThrowsAsync<LocalizedException>(() => page.Backend.PlayAsync(GameTurnKind.Input, System, state.Id, " ", Language.English, events));
        Assert.Contains("Empty text", empty.Text.English);
        await page.Client.DeleteAsync("api/page/models/1");
        var failed = await Assert.ThrowsAsync<LocalizedException>(() => page.Backend.PlayAsync(GameTurnKind.Input, System, state.Id, "I cross.", Language.English, events));
        Assert.Contains("No AI model is plugged in", failed.Text.English);
        Assert.Contains("did not change", failed.Text.English);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheBridge_StreamsTheNarration_OrAnOlderOneAnswersWhole(bool streamingBridge)
    {
        var page = Open(network: new FakeNetwork { StreamingBridge = streamingBridge });
        await Read<PageModelsDto>(await page.Client.PostAsJsonAsync("api/page/bridge", new PageBridgeRequest("", "the-key")));
        var games = $"api/systems/{System}/games";
        var state = await Read<GameStateDto>(await page.Client.PostAsJsonAsync(games, new NewGameRequest("pregen-thorin", Premise: "A stone bridge.")));

        const string narration = "The bridge creaks under your boots while the river roars below.";
        page.Network.Answers.Enqueue($$"""{ "narration": "{{narration}}", "actions": [] }""");
        var events = new TurnEvents();
        var turn = await page.Backend.PlayAsync(GameTurnKind.Start, System, state.Id, null, Language.English, events);

        Assert.Contains(turn.Outputs, o => o.Kind == "narration" && o.Text.Contains(narration, StringComparison.Ordinal));
        Assert.Equal(narration, events.Streamed);
        var deltas = events.Events.Count(e => e == "delta");
        if (streamingBridge)
            Assert.True(deltas > 3, string.Join(", ", events.Events));
        else
        {
            // An older bridge: the streamed route answers 404 once, then the calls go whole.
            Assert.Equal(1, page.Network.Requests.Count(r => r.Url.EndsWith(BridgePageProtocol.Stream, StringComparison.Ordinal)));
            Assert.Contains(page.Network.Requests, r => r.Url.EndsWith(BridgePageProtocol.Complete, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task WrongSettings_AreRefusedWithAMessage()
    {
        var page = Open();
        var noKey = await page.Client.PostAsJsonAsync("api/page/models", OpenRouter with { ApiKey = "" });
        Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);
        Assert.Contains("API key", (await noKey.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);
        var badUrl = await page.Client.PostAsJsonAsync("api/page/models", new PageModelRequest(null, "", "openai-compatible", "ftp://x", "m"));
        Assert.Equal(HttpStatusCode.BadRequest, badUrl.StatusCode);
        var unknownRole = await page.Client.PostAsJsonAsync("api/models/choice", new ModelChoiceRequest("judge", null));
        Assert.Equal(HttpStatusCode.BadRequest, unknownRole.StatusCode);

        // A model the server does not offer is set up but marked, with what to check.
        await Read<PageModelsDto>(await page.Client.PostAsJsonAsync("api/page/models", OpenRouter with { Model = "typo" }));
        var option = (await page.Client.GetFromJsonAsync<ModelsDto>("api/models"))!.Options.Single(o => o.Id == "page-1");
        Assert.False(option.Ready);
        Assert.Contains("typo", option.Problem);
    }
}
