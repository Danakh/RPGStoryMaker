using System.Net;
using System.Text;

namespace Rpg.AI.Tests;

public class LmStudioApiTests
{
    /// <summary>A fake LM Studio (REST v1): models on disk and loaded, load, unload, download; records what it was asked.</summary>
    internal sealed class FakeLmStudio(params (string Key, bool Loaded)[] models) : HttpMessageHandler
    {
        private readonly Dictionary<string, bool> _models = models.ToDictionary(m => m.Key, m => m.Loaded);

        public List<string> Calls { get; } = [];
        public string DownloadAnswer { get; set; } = """{ "job_id": "job_1", "status": "downloading", "total_size_bytes": 100 }""";
        public string StatusAnswer { get; set; } = """{ "job_id": "job_1", "status": "downloading", "total_size_bytes": 100, "downloaded_bytes": 40 }""";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Calls.Add($"{request.Method} {path} {body}".Trim());
            switch (path)
            {
                case "/api/v1/models":
                    var entries = _models.Select(m => $$"""{ "type": "llm", "key": "{{m.Key}}", "max_context_length": 131072, "loaded_instances": [{{(m.Value ? $$"""{ "id": "{{m.Key}}" }""" : "")}}] }""");
                    return Json($$"""{ "models": [ { "type": "embedding", "key": "embed", "loaded_instances": [] }, {{string.Join(", ", entries)}} ] }""");
                case "/api/v1/models/load":
                    var key = System.Text.Json.JsonDocument.Parse(body).RootElement.GetProperty("model").GetString()!;
                    _models[key] = true;
                    return Json($$"""{ "type": "llm", "instance_id": "{{key}}", "status": "loaded" }""");
                case "/api/v1/models/unload":
                    _models[System.Text.Json.JsonDocument.Parse(body).RootElement.GetProperty("instance_id").GetString()!] = false;
                    return Json("{}");
                case "/api/v1/models/download":
                    return Json(DownloadAnswer);
                case "/v1/chat/completions" when body.Contains("\"stream\":true", StringComparison.Ordinal):
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("data: {\"choices\":[{\"delta\":{\"content\":\"Salut.\"}}]}\n\ndata: [DONE]\n\n", Encoding.UTF8, "text/event-stream"),
                    };
                case "/v1/chat/completions":
                    return Json("""{ "choices": [ { "message": { "role": "assistant", "content": "Salut." }, "finish_reason": "stop" } ] }""");
                case "/api/v1/models/download/status/missing":
                    return new HttpResponseMessage(HttpStatusCode.NotFound)
                    {
                        Content = new StringContent("""{ "error": { "type": "job_not_found", "message": "Download job with id 'missing' not found" } }"""),
                    };
                default:
                    return path.StartsWith("/api/v1/models/download/status/", StringComparison.Ordinal)
                        ? Json(StatusAnswer)
                        : new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("""{ "error": "Unexpected endpoint" }""") };
            }
        }

        public bool IsLoaded(string key) => _models[key];

        private static HttpResponseMessage Json(string body) =>
            new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    private const string Url = "http://localhost:1234/v1";

    [Fact]
    public async Task Models_AreTheChatModelsWithWhetherTheyAreLoaded()
    {
        var models = await LmStudioApi.ModelsAsync(new HttpClient(new FakeLmStudio(("a", true), ("b", false))), Url);
        Assert.Equal([new LocalRuntimeModel("a", true, 131072), new LocalRuntimeModel("b", false, 131072)], models);
    }

    [Fact]
    public async Task Load_UnloadsTheOtherModels_ThenLoadsWithTheContext()
    {
        var lmStudio = new FakeLmStudio(("a", true), ("b", false));
        await LmStudioApi.LoadAsync(new HttpClient(lmStudio), Url, "b", 32768);

        Assert.False(lmStudio.IsLoaded("a"));
        Assert.True(lmStudio.IsLoaded("b"));
        Assert.Contains(lmStudio.Calls, c => c.StartsWith("POST /api/v1/models/load", StringComparison.Ordinal) && c.Contains("\"context_length\":32768", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Load_DoesNothing_WhenTheModelIsLoaded()
    {
        var lmStudio = new FakeLmStudio(("a", true), ("b", true));
        await LmStudioApi.LoadAsync(new HttpClient(lmStudio), Url, "A", null);

        Assert.Equal(["GET /api/v1/models"], lmStudio.Calls);
        Assert.True(lmStudio.IsLoaded("b"));
    }

    [Fact]
    public async Task Download_GivesTheJob_OrNullWhenAlreadyThere()
    {
        var lmStudio = new FakeLmStudio();
        var http = new HttpClient(lmStudio);
        Assert.Equal("job_1", await LmStudioApi.DownloadAsync(http, Url, "https://huggingface.co/x/y-GGUF", "IQ3_XXS"));
        Assert.Contains(lmStudio.Calls, c => c.Contains("\"quantization\":\"IQ3_XXS\"", StringComparison.Ordinal));
        Assert.Equal(new LocalDownload(40, 100, false, null), await LmStudioApi.DownloadStatusAsync(http, Url, "job_1"));

        lmStudio.StatusAnswer = """{ "job_id": "job_1", "status": "completed", "total_size_bytes": 100, "downloaded_bytes": 100 }""";
        Assert.True((await LmStudioApi.DownloadStatusAsync(http, Url, "job_1")).Done);

        lmStudio.DownloadAnswer = """{ "status": "already_downloaded" }""";
        Assert.Null(await LmStudioApi.DownloadAsync(http, Url, "google/gemma-4-12b", null));
    }

    [Fact]
    public async Task Refusals_AreLlmExceptionsWithLmStudiosMessage()
    {
        var error = await Assert.ThrowsAsync<LlmException>(() => LmStudioApi.DownloadStatusAsync(new HttpClient(new FakeLmStudio()), Url, "missing"));
        Assert.Contains("Download job with id 'missing' not found", error.Text.English, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheSwitchingProvider_LoadsItsModelBeforeEachCall()
    {
        var lmStudio = new FakeLmStudio(("gm", true), ("summarizer", false));
        var http = new HttpClient(lmStudio);
        ILlmProvider Provider(string model) => new LmStudioSwitchingProvider(
            LlmProviderFactory.Create(new LlmProviderOptions { BaseUrl = Url, Model = model }, new HttpClient(lmStudio)), http, Url, model, 16384);

        var answer = await Provider("summarizer").CompleteAsync(new LlmRequest([LlmMessage.User("Résume.")]));
        Assert.Equal("Salut.", answer.Content);
        Assert.True(lmStudio.IsLoaded("summarizer"));
        Assert.False(lmStudio.IsLoaded("gm"));
        Assert.Equal(16384, await Provider("summarizer").ContextTokensAsync());

        await foreach (var _ in Provider("gm").StreamAsync(new LlmRequest([LlmMessage.User("Raconte.")])))
        {
        }
        Assert.True(lmStudio.IsLoaded("gm"));
        Assert.False(lmStudio.IsLoaded("summarizer"));
    }
}
