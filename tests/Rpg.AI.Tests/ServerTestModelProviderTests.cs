using System.Net;
using System.Text;
using System.Text.Json;

namespace Rpg.AI.Tests;

public class ServerTestModelProviderTests
{
    /// <summary>Answers LM Studio's model list and chat completions; records the chat requests.</summary>
    private sealed class LmStudioHandler(string modelsBody) : HttpMessageHandler
    {
        public List<string> ChatBodies { get; } = [];
        public List<string> Urls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();
            Urls.Add(url);
            if (url.EndsWith("/api/v0/models", StringComparison.Ordinal))
                return Json(modelsBody);
            ChatBodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            return Json("""{ "choices": [ { "message": { "role": "assistant", "content": "Salut." }, "finish_reason": "stop" } ] }""");
        }

        private static HttpResponseMessage Json(string body) =>
            new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    private const string Models = """
        { "data": [
          { "id": "embed", "type": "embeddings", "state": "loaded" },
          { "id": "big-model", "type": "llm", "state": "not-loaded" },
          { "id": "qwen3-14b", "type": "llm", "state": "loaded" },
          { "id": "small", "type": "vlm", "state": "loaded" }
        ], "object": "list" }
        """;

    private static ILlmProvider Create(LmStudioHandler handler, string model = "") => LlmProviderFactory.Create(
        new LlmProviderOptions { Kind = LlmProviderKind.ServerTestModel, BaseUrl = "http://localhost:1234/v1/", Model = model }, new HttpClient(handler));

    [Fact]
    public async Task ListsOnlyLoadedChatModels()
    {
        var handler = new LmStudioHandler(Models);

        Assert.Equal(["qwen3-14b", "small"], await Create(handler).ListModelsAsync());
        Assert.Equal("http://127.0.0.1:1234/api/v0/models", handler.Urls.Single()); // localhost → IPv4
    }

    [Fact]
    public async Task ChatsWithTheLoadedModel()
    {
        var handler = new LmStudioHandler(Models);

        var answer = await Create(handler).CompleteAsync(new LlmRequest([LlmMessage.User("Bonjour")]));
        // A model set in the options is used only when it is loaded.
        await Create(handler, "small").CompleteAsync(new LlmRequest([LlmMessage.User("Bonjour")]));
        await Create(handler, "big-model").CompleteAsync(new LlmRequest([LlmMessage.User("Bonjour")]));

        Assert.Equal("Salut.", answer.Content);
        Assert.Contains("http://127.0.0.1:1234/v1/chat/completions", handler.Urls);
        Assert.Equal(["qwen3-14b", "small", "qwen3-14b"],
            handler.ChatBodies.Select(b => JsonDocument.Parse(b).RootElement.GetProperty("model").GetString()));
    }

    [Fact]
    public async Task NoLoadedModel_FailsAsNotFound()
    {
        var handler = new LmStudioHandler("""{ "data": [ { "id": "qwen3-14b", "type": "llm", "state": "not-loaded" } ] }""");

        var error = await Assert.ThrowsAsync<LlmException>(() => Create(handler).CompleteAsync(new LlmRequest([LlmMessage.User("Bonjour")])));

        Assert.Equal(LlmFailure.NotFound, error.Failure);
        Assert.Empty(handler.ChatBodies);
    }
}

public class PreferIpv4Tests
{
    [Theory]
    [InlineData("http://localhost:1234/v1", "http://127.0.0.1:1234/v1")]
    [InlineData("http://LOCALHOST:1234/v1/", "http://127.0.0.1:1234/v1/")]
    [InlineData("http://localhost:1234", "http://127.0.0.1:1234")]
    [InlineData("http://localhost:11434/v1", "http://localhost:11434/v1")] // Ollama: unchanged
    [InlineData("http://192.168.1.5:1234/v1", "http://192.168.1.5:1234/v1")]
    [InlineData("pas une url", "pas une url")]
    public void LmStudioOnLocalhost_GoesToIpv4(string url, string expected) => Assert.Equal(expected, LlmPresets.PreferIpv4(url));

    [Fact]
    public void ClaudeCodeCommand_IsLeftAlone()
    {
        var options = new LlmProviderOptions { Kind = LlmProviderKind.ClaudeCode, BaseUrl = "claude" };
        Assert.Same(options, LlmPresets.PreferIpv4(options));
    }
}
