using System.Net;
using System.Text;
using System.Text.Json;

namespace Rpg.AI.Tests;

public class OpenAiCompatibleProviderTests
{
    /// <summary>Captures the outgoing request and returns a canned response.</summary>
    private sealed class FakeHandler(HttpStatusCode status, string body, string mediaType = "application/json") : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public string? RequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            RequestBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, mediaType) };
        }
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("Connection refused");
    }

    private static OpenAiCompatibleProvider CreateProvider(HttpMessageHandler handler, string model = "test-model", string? apiKey = null) =>
        new(new HttpClient(handler), new LlmProviderOptions { BaseUrl = "http://llm.local/v1/", Model = model, ApiKey = apiKey });

    private const string CompletionBody = """
        {
          "choices": [ { "message": { "role": "assistant", "content": "Bienvenue, aventurier." }, "finish_reason": "stop" } ],
          "usage": { "prompt_tokens": 12, "completion_tokens": 5 }
        }
        """;

    [Fact]
    public async Task CompleteAsync_SendsOpenAiPayload()
    {
        var handler = new FakeHandler(HttpStatusCode.OK, CompletionBody);
        var provider = CreateProvider(handler);

        await provider.CompleteAsync(new LlmRequest([LlmMessage.System("Tu es le MJ."), LlmMessage.User("Bonjour")])
        {
            Temperature = 0.7,
            MaxTokens = 200,
        });

        Assert.Equal(HttpMethod.Post, handler.Request!.Method);
        Assert.Equal("http://llm.local/v1/chat/completions", handler.Request.RequestUri!.ToString());
        Assert.Null(handler.Request.Headers.Authorization);

        using var json = JsonDocument.Parse(handler.RequestBody!);
        var root = json.RootElement;
        Assert.Equal("test-model", root.GetProperty("model").GetString());
        Assert.False(root.GetProperty("stream").GetBoolean());
        Assert.Equal(0.7, root.GetProperty("temperature").GetDouble());
        Assert.Equal(200, root.GetProperty("max_tokens").GetInt32());
        Assert.False(root.TryGetProperty("response_format", out _));
        var messages = root.GetProperty("messages");
        Assert.Equal("system", messages[0].GetProperty("role").GetString());
        Assert.Equal("Tu es le MJ.", messages[0].GetProperty("content").GetString());
        Assert.Equal("user", messages[1].GetProperty("role").GetString());
    }

    [Fact]
    public async Task CompleteAsync_ParsesContentAndUsage()
    {
        var provider = CreateProvider(new FakeHandler(HttpStatusCode.OK, CompletionBody));

        var response = await provider.CompleteAsync(new LlmRequest([LlmMessage.User("Bonjour")]));

        Assert.Equal("Bienvenue, aventurier.", response.Content);
        Assert.Equal("stop", response.FinishReason);
        Assert.Equal(new LlmUsage(12, 5), response.Usage);
    }

    [Fact]
    public async Task CompleteAsync_WithApiKey_SendsBearerToken()
    {
        var handler = new FakeHandler(HttpStatusCode.OK, CompletionBody);
        var provider = CreateProvider(handler, apiKey: "sk-test");

        await provider.CompleteAsync(new LlmRequest([LlmMessage.User("Bonjour")]));

        Assert.Equal("Bearer", handler.Request!.Headers.Authorization!.Scheme);
        Assert.Equal("sk-test", handler.Request.Headers.Authorization.Parameter);
    }

    [Fact]
    public async Task CompleteAsync_WithJsonSchema_SendsResponseFormat()
    {
        var handler = new FakeHandler(HttpStatusCode.OK, CompletionBody);
        var provider = CreateProvider(handler);
        using var schema = JsonDocument.Parse("""{ "type": "object", "properties": { "narration": { "type": "string" } } }""");

        await provider.CompleteAsync(new LlmRequest([LlmMessage.User("Bonjour")])
        {
            JsonSchema = new LlmJsonSchema("gm_turn", schema.RootElement),
        });

        using var json = JsonDocument.Parse(handler.RequestBody!);
        var format = json.RootElement.GetProperty("response_format");
        Assert.Equal("json_schema", format.GetProperty("type").GetString());
        Assert.Equal("gm_turn", format.GetProperty("json_schema").GetProperty("name").GetString());
        Assert.Equal("object", format.GetProperty("json_schema").GetProperty("schema").GetProperty("type").GetString());
    }

    [Fact]
    public async Task CompleteAsync_ErrorStatus_ThrowsLlmExceptionWithBody()
    {
        var provider = CreateProvider(new FakeHandler(HttpStatusCode.NotFound, """{"error":"model 'x' not found"}"""));

        var ex = await Assert.ThrowsAsync<LlmException>(() => provider.CompleteAsync(new LlmRequest([LlmMessage.User("?")])));

        Assert.Contains("404", ex.Message);
        Assert.Contains("model 'x' not found", ex.Message);
    }

    [Fact]
    public async Task CompleteAsync_Unreachable_ThrowsLlmException()
    {
        var provider = CreateProvider(new ThrowingHandler());

        var ex = await Assert.ThrowsAsync<LlmException>(() => provider.CompleteAsync(new LlmRequest([LlmMessage.User("?")])));

        Assert.Contains("http://llm.local/v1", ex.Message);
    }

    [Fact]
    public async Task CompleteAsync_WithoutModel_Throws()
    {
        var provider = CreateProvider(new FakeHandler(HttpStatusCode.OK, CompletionBody), model: "");

        await Assert.ThrowsAsync<LlmException>(() => provider.CompleteAsync(new LlmRequest([LlmMessage.User("?")])));
    }

    [Fact]
    public async Task Usage_IsReported_ForAStreamToo()
    {
        const string sse = """
            data: {"choices":[{"delta":{"content":"Oui."}}]}

            data: {"choices":[],"usage":{"prompt_tokens":321,"completion_tokens":2}}

            data: [DONE]
            """;
        var handler = new FakeHandler(HttpStatusCode.OK, sse, "text/event-stream");
        LlmUsage? usage = null;
        await foreach (var _ in CreateProvider(handler).StreamAsync(new LlmRequest([LlmMessage.User("?")]) { OnUsage = u => usage = u }))
        {
        }

        Assert.Equal(321, usage?.PromptTokens);
        using var json = JsonDocument.Parse(handler.RequestBody!);
        Assert.True(json.RootElement.GetProperty("stream_options").GetProperty("include_usage").GetBoolean());

        LlmUsage? completed = null;
        await CreateProvider(new FakeHandler(HttpStatusCode.OK, CompletionBody)).CompleteAsync(new LlmRequest([LlmMessage.User("?")]) { OnUsage = u => completed = u });
        Assert.Equal(12, completed?.PromptTokens);
    }

    [Fact]
    public async Task ContextTokens_FromTheOptions_ElseFromLmStudio()
    {
        var set = new OpenAiCompatibleProvider(new HttpClient(new ThrowingHandler()), new LlmProviderOptions { BaseUrl = "http://llm.local/v1", Model = "m", ContextTokens = 8192 });
        Assert.Equal(8192, await set.ContextTokensAsync());

        // Not LM Studio's port: unknown, nothing asked.
        Assert.Null(await CreateProvider(new ThrowingHandler()).ContextTokensAsync());

        var lmStudio = new FakeHandler(HttpStatusCode.OK, """
            { "data": [ { "id": "qwen3-14b", "type": "llm", "state": "loaded", "loaded_context_length": 24576 },
                        { "id": "other", "type": "llm", "state": "not-loaded" } ] }
            """);
        var provider = new OpenAiCompatibleProvider(new HttpClient(lmStudio), new LlmProviderOptions { BaseUrl = "http://127.0.0.1:1234/v1", Model = "qwen3-14b" });
        Assert.Equal(24576, await provider.ContextTokensAsync());
        Assert.EndsWith("/api/v0/models", lmStudio.Request!.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task StreamAsync_ParsesServerSentEvents()
    {
        const string sse = """
            data: {"choices":[{"delta":{"role":"assistant"}}]}

            data: {"choices":[{"delta":{"content":"La porte "}}]}

            : keep-alive comment

            data: {"choices":[{"delta":{"content":"grince."}}]}

            data: {"choices":[{"delta":{},"finish_reason":"stop"}]}

            data: [DONE]

            data: {"choices":[{"delta":{"content":"ignored"}}]}
            """;
        var handler = new FakeHandler(HttpStatusCode.OK, sse, "text/event-stream");
        var provider = CreateProvider(handler);

        var chunks = new List<string>();
        await foreach (var chunk in provider.StreamAsync(new LlmRequest([LlmMessage.User("Ouvre la porte")])))
            chunks.Add(chunk);

        Assert.Equal(["La porte ", "grince."], chunks);
        using var json = JsonDocument.Parse(handler.RequestBody!);
        Assert.True(json.RootElement.GetProperty("stream").GetBoolean());
    }

    /// <summary>Gives its text, then fails as a connection the server closes.</summary>
    private sealed class CutStream(string text) : MemoryStream(Encoding.UTF8.GetBytes(text))
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            await base.ReadAsync(buffer, cancellationToken) is > 0 and var read ? read : throw new IOException("The response ended prematurely.");
    }

    private sealed class CutHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(new CutStream("data: {\"choices\":[{\"delta\":{\"content\":\"La porte \"}}]}\n\n")),
            });
    }

    /// <summary>A model unloaded or a server stopped in the middle of an answer: a model failure the player can read.</summary>
    [Fact]
    public async Task StreamAsync_CutByTheServer_IsAModelFailure()
    {
        var chunks = new List<string>();
        var error = await Assert.ThrowsAsync<LlmException>(async () =>
        {
            await foreach (var chunk in CreateProvider(new CutHandler()).StreamAsync(new LlmRequest([LlmMessage.User("?")])))
                chunks.Add(chunk);
        });

        Assert.Equal(["La porte "], chunks);
        Assert.Equal(LlmFailure.Unreachable, error.Failure);
    }

    [Fact]
    public async Task ListModelsAsync_ReturnsModelIds()
    {
        var handler = new FakeHandler(HttpStatusCode.OK, """{ "object": "list", "data": [ { "id": "qwen3:14b" }, { "id": "gemma3:4b" } ] }""");
        var provider = CreateProvider(handler);

        var models = await provider.ListModelsAsync();

        Assert.Equal(["qwen3:14b", "gemma3:4b"], models);
        Assert.Equal(HttpMethod.Get, handler.Request!.Method);
        Assert.Equal("http://llm.local/v1/models", handler.Request.RequestUri!.ToString());
    }
}
