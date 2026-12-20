using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Rpg.AI.Tests;

/// <summary>The Anthropic Messages API provider, through the official SDK, over a fake HTTP transport (no key, no network).</summary>
public class AnthropicProviderTests
{
    /// <summary>Records the requests and answers each one with the next canned response.</summary>
    private sealed class FakeHandler(params Func<HttpResponseMessage>[] responses) : HttpMessageHandler
    {
        private int _next;

        public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request, body));
            return responses[Math.Min(_next++, responses.Length - 1)]();
        }
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static string Message(string text, string stopReason = "end_turn", string? refusalCategory = null) => JsonSerializer.Serialize(new
    {
        id = "msg_1",
        type = "message",
        role = "assistant",
        model = "claude-opus-5-5",
        content = new object[] { new { type = "text", text } },
        stop_reason = stopReason,
        stop_sequence = (string?)null,
        stop_details = stopReason != "refusal" ? null
            : new { type = "refusal", category = refusalCategory, explanation = "This request was declined." },
        usage = new { input_tokens = 10, cache_creation_input_tokens = 100, cache_read_input_tokens = 5, output_tokens = 7 },
    });

    private static AnthropicProvider Create(FakeHandler handler, string model = "") =>
        new(new LlmProviderOptions { Kind = LlmProviderKind.Anthropic, BaseUrl = "https://api.anthropic.test", ApiKey = "test-key", Model = model }, new HttpClient(handler));

    private static readonly LlmJsonSchema Schema = new("gm", JsonDocument.Parse("""
        { "type": "object", "additionalProperties": false, "required": ["narration", "dc"],
          "properties": { "narration": { "type": "string", "minLength": 1 }, "dc": { "type": "integer", "minimum": 1, "maximum": 30 },
                          "maximum": { "type": "string" } } }
        """).RootElement);

    [Fact]
    public async Task CompleteAsync_SendsTheCachedPrefix_TheSchema_AndTheFallback()
    {
        var handler = new FakeHandler(() => Json(Message("""{"narration":"Bonjour","dc":12}""")));
        var system = "Règles stables du MJ. ## Personnage du joueur\nThorin, 12 PV.";
        var request = new LlmRequest([LlmMessage.System(system), LlmMessage.User("J'entre."), LlmMessage.User("Je regarde."), LlmMessage.Assistant("Vous voyez une porte.")])
        {
            JsonSchema = Schema,
            MaxTokens = 2048,
            Temperature = 0.8,
            StableSystemPrefix = system.IndexOf("## Personnage", StringComparison.Ordinal),
        };

        var response = await Create(handler).CompleteAsync(request);

        Assert.Equal("""{"narration":"Bonjour","dc":12}""", response.Content);
        Assert.Equal(new LlmUsage(115, 7), response.Usage);
        var (sent, body) = Assert.Single(handler.Requests);
        Assert.Equal("https://api.anthropic.test/v1/messages", sent.RequestUri!.GetLeftPart(UriPartial.Path));
        // The key goes in the header the SDK uses for its API version (x-api-key, or Authorization: Bearer).
        Assert.Contains(sent.Headers, h => h.Key is "x-api-key" or "Authorization" && h.Value.Any(v => v.EndsWith("test-key", StringComparison.Ordinal)));
        Assert.Contains("server-side-fallback-2026-07-01", string.Join(",", sent.Headers.GetValues("anthropic-beta")));
        var json = JsonNode.Parse(body)!;
        Assert.Equal(AnthropicProvider.DefaultModel, json["model"]!.GetValue<string>());
        Assert.Equal(2048 + AnthropicProvider.ThinkingHeadroom, json["max_tokens"]!.GetValue<int>());
        Assert.Null(json["temperature"]); // refused by the current models
        Assert.Equal("default", json["fallbacks"]!.GetValue<string>());
        var blocks = json["system"]!.AsArray();
        Assert.Equal("Règles stables du MJ. ", blocks[0]!["text"]!.GetValue<string>());
        Assert.Equal("ephemeral", blocks[0]!["cache_control"]!["type"]!.GetValue<string>());
        Assert.Equal("## Personnage du joueur\nThorin, 12 PV.", blocks[1]!["text"]!.GetValue<string>());
        Assert.Null(blocks[1]!["cache_control"]);
        // Same-role messages merged; the last one is the user's (no prefill).
        var messages = json["messages"]!.AsArray();
        Assert.Equal(["user", "assistant", "user"], messages.Select(m => m!["role"]!.GetValue<string>()));
        Assert.Equal("J'entre.\n\nJe regarde.", messages[0]!["content"]!.GetValue<string>());
        Assert.Equal("Continue.", messages[2]!["content"]!.GetValue<string>());
        // The schema without the constraints structured outputs reject; a field named like a keyword is kept.
        var schema = json["output_config"]!["format"]!["schema"]!;
        Assert.Equal("json_schema", json["output_config"]!["format"]!["type"]!.GetValue<string>());
        Assert.Null(schema["properties"]!["dc"]!["minimum"]);
        Assert.Null(schema["properties"]!["narration"]!["minLength"]);
        Assert.NotNull(schema["properties"]!["maximum"]);
    }

    [Fact]
    public async Task StreamAsync_YieldsTheTextDeltas()
    {
        string Event(string type, object data) => $"event: {type}\ndata: {JsonSerializer.Serialize(data)}\n\n";
        var sse = string.Concat(
            Event("message_start", new { type = "message_start", message = new { id = "msg_1", type = "message", role = "assistant", model = "claude-opus-5-5", content = Array.Empty<object>(), stop_reason = (string?)null, stop_sequence = (string?)null, usage = new { input_tokens = 3, output_tokens = 1 } } }),
            Event("content_block_start", new { type = "content_block_start", index = 0, content_block = new { type = "text", text = "" } }),
            Event("content_block_delta", new { type = "content_block_delta", index = 0, delta = new { type = "text_delta", text = "{\"narration\":" } }),
            Event("content_block_delta", new { type = "content_block_delta", index = 0, delta = new { type = "text_delta", text = "\"Bonjour\"}" } }),
            Event("content_block_stop", new { type = "content_block_stop", index = 0 }),
            Event("message_delta", new { type = "message_delta", delta = new { stop_reason = "end_turn", stop_sequence = (string?)null }, usage = new { output_tokens = 5 } }),
            Event("message_stop", new { type = "message_stop" }));
        var handler = new FakeHandler(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(sse, Encoding.UTF8, "text/event-stream") });

        var chunks = new List<string>();
        await foreach (var chunk in Create(handler).StreamAsync(new LlmRequest([LlmMessage.User("Bonjour")])))
            chunks.Add(chunk);

        Assert.Equal("{\"narration\":\"Bonjour\"}", string.Concat(chunks));
        Assert.True(JsonNode.Parse(handler.Requests[0].Body)!["stream"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Errors_AndRefusals_BecomeLlmExceptions()
    {
        var unauthorized = new FakeHandler(() => Json("""{"type":"error","error":{"type":"authentication_error","message":"invalid x-api-key"}}""", HttpStatusCode.Unauthorized));
        var error = await Assert.ThrowsAsync<LlmException>(() => Create(unauthorized).CompleteAsync(new LlmRequest([LlmMessage.User("x")])));
        Assert.Equal("Anthropic API key rejected: check it in the settings.", error.Text.English);

        // A refusal is a normal answer (HTTP 200, stop_reason "refusal"): told apart by its own failure, with its policy category.
        var refused = new FakeHandler(() => Json(Message("", stopReason: "refusal", refusalCategory: "bio")));
        var refusal = await Assert.ThrowsAsync<LlmException>(() => Create(refused).CompleteAsync(new LlmRequest([LlmMessage.User("x")])));
        Assert.Equal("The model declined to answer this request (bio).", refusal.Text.English);
        Assert.Equal(LlmFailure.Refused, refusal.Failure);

        // A refusal that maps to no named category names none.
        var plain = new FakeHandler(() => Json(Message("", stopReason: "refusal")));
        var without = await Assert.ThrowsAsync<LlmException>(() => Create(plain).CompleteAsync(new LlmRequest([LlmMessage.User("x")])));
        Assert.Equal("The model declined to answer this request.", without.Text.English);
        Assert.Equal(LlmFailure.Refused, without.Failure);
    }

    /// <summary>A free-form object (a planned roll) cannot be constrained: the request goes without a schema.</summary>
    [Fact]
    public void Constrainable_ClosesObjects_OrGivesUpOnFreeForms()
    {
        var closed = StructuredOutputSchema.Constrainable(JsonDocument.Parse("""{ "type": "object", "properties": { "a": { "type": "object", "properties": {} } } }""").RootElement)!;
        Assert.False(closed["additionalProperties"]!.GetValue<bool>());
        Assert.False(closed["properties"]!["a"]!["additionalProperties"]!.GetValue<bool>());
        Assert.Null(StructuredOutputSchema.Constrainable(JsonDocument.Parse("""{ "type": "object", "properties": { "roll": { "type": ["object", "null"] } } }""").RootElement));
    }

    [Fact]
    public async Task ListModels_ReturnsTheIds()
    {
        var handler = new FakeHandler(() => Json("""{ "data": [ { "type": "model", "id": "claude-opus-5-5", "display_name": "Claude Opus 5.5", "created_at": "2026-10-01T00:00:00Z" } ], "has_more": false, "first_id": "claude-opus-5-5", "last_id": "claude-opus-5-5" }"""));

        Assert.Equal(["claude-opus-5-5"], await Create(handler).ListModelsAsync());
        Assert.EndsWith("/v1/models", handler.Requests[0].Request.RequestUri!.AbsolutePath);
    }
}
