using System.IO.Pipelines;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using Rpg.Game.Adventures;
using Rpg.Game.Settings;
using Rpg.Game.Tests;

namespace Rpg.Mcp.Tests;

/// <summary>The content creation MCP server, through the real protocol (JSON-RPC lines over pipes) and its tools directly.</summary>
public sealed class ContentMcpServerTests : IDisposable
{
    private static readonly WorldDefinition Vale = JsonSerializer.Deserialize<WorldDefinition>("""
        {
          "id": "vale", "title": { "fr": "Le Val", "en": "The Vale" }, "summary": { "fr": "Une vallée.", "en": "A valley." },
          "description": { "fr": "Paisible.", "en": "Quiet." },
          "locations": [ { "id": "inn", "name": { "fr": "L'auberge", "en": "The inn" }, "description": { "fr": "Bruyante.", "en": "Noisy." } } ]
        }
        """, Adventure.JsonOptions)!;

    private static readonly FakeRules Rules = new() { Worlds = [Vale] };

    private const string Isle = """
        { "id": "isle", "language": "fr", "title": "L'île", "summary": "Une île.", "description": "Brumeuse.",
          "locations": [ { "id": "port", "name": "Le port", "description": "Des barques." } ],
          "npcs": [ { "id": "keeper", "name": "Maëlle", "description": "La gardienne.", "location": "port", "creature": "wolf" } ] }
        """;

    private readonly string _saves = Path.Combine(Path.GetTempPath(), "rpg-mcp-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_saves))
            Directory.Delete(_saves, recursive: true);
    }

    [Fact]
    public async Task Protocol_ListsTheTools_ThenValidatesAndSaves()
    {
        await using var client = await Client.StartAsync(Rules, _saves);

        var initialize = await client.RequestAsync("initialize", new JsonObject
        {
            ["protocolVersion"] = "2025-06-18",
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "test", ["version"] = "1" },
        });
        Assert.Equal(ContentMcpServer.Name, initialize["serverInfo"]!["name"]!.GetValue<string>());
        Assert.Contains("call content_guide first", initialize["instructions"]!.GetValue<string>());
        await client.NotifyAsync("notifications/initialized");

        var tools = (await client.RequestAsync("tools/list"))["tools"]!.AsArray();
        Assert.Equal(["chronicle_adventure", "chronicle_games", "chronicle_person", "chronicle_place", "chronicle_search", "chronicle_worlds",
                "content_guide", "get_content", "list_content", "save_content", "validate_content"],
            tools.Select(t => t!["name"]!.GetValue<string>()).Order());
        var save = tools.Single(t => t!["name"]!.GetValue<string>() == "save_content")!;
        Assert.True(save["annotations"]!["destructiveHint"]!.GetValue<bool>());
        Assert.Contains("content", save["inputSchema"]!["required"]!.AsArray().Select(r => r!.GetValue<string>()));

        var invalid = await client.CallAsync("validate_content", new JsonObject { ["content"] = Isle.Replace("\"wolf\"", "\"kraken\""), ["language"] = "fr" });
        Assert.False(invalid["valid"]!.GetValue<bool>());
        Assert.Contains("unknown creature kraken", invalid["errors"]![0]!.GetValue<string>());

        var saved = await client.CallAsync("save_content", new JsonObject { ["content"] = Isle, ["language"] = "fr" });
        Assert.True(saved["saved"]!.GetValue<bool>());
        Assert.Equal(("world", "isle"), (saved["kind"]!.GetValue<string>(), saved["id"]!.GetValue<string>()));

        var listed = (await client.CallAsync("list_content", new JsonObject { ["kind"] = "world" })).AsArray();
        Assert.Equal(["vale:game:fr+en", "isle:user:fr"],
            listed.Select(w => $"{w!["id"]}:{w["owner"]}:{w["languages"]}"));

        var error = await client.RequestAsync("tools/call", new JsonObject { ["name"] = "content_guide", ["arguments"] = new JsonObject { ["kind"] = "dragon", ["language"] = "fr" } });
        Assert.True(error["isError"]!.GetValue<bool>());
        Assert.Contains("Unknown kind \"dragon\"", error["content"]![0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public void Tools_GuideAndRead()
    {
        var tools = new ContentTools(Rules, new Rpg.Storage.SavesDatabase(_saves).Space("test"));

        Assert.Contains("## The campaign's world (\"world\": \"vale\")", tools.ContentGuide("campaign", "en", "Smugglers", world: "vale"));
        Assert.Equal("A campaign is played in a world: choose it.",
            Assert.Throws<McpException>(() => tools.ContentGuide("campaign", "en")).Message);

        var vale = JsonNode.Parse(tools.GetContent("world", "vale", "fr"))!;
        Assert.Equal(("Le Val", "fr"), (vale["title"]!.GetValue<string>(), vale["language"]!.GetValue<string>()));

        tools.SaveContent(Isle, "fr");
        Assert.Equal("\"isle\" exists only in \"fr\".", Assert.Throws<McpException>(() => tools.GetContent("world", "isle", "en")).Message);
        // Saving the game's own content under its id is refused.
        var clash = JsonNode.Parse(tools.SaveContent(Isle.Replace("\"isle\"", "\"vale\""), "fr"))!;
        Assert.False(clash["saved"]!.GetValue<bool>());
    }

    /// <summary>A minimal MCP client: JSON-RPC requests as lines on a pipe to the server, answers read back by id.</summary>
    internal sealed class Client : IAsyncDisposable
    {
        private readonly Pipe _toServer = new();
        private readonly Pipe _toClient = new();
        private readonly CancellationTokenSource _stop = new();
        private StreamWriter _writer = null!;
        private StreamReader _reader = null!;
        private Task _server = Task.CompletedTask;
        private int _id;

        public static Task<Client> StartAsync(FakeRules rules, string saves) =>
            StartAsync((input, output, token) => ContentMcpServer.RunAsync(rules, new Rpg.Storage.SavesDatabase(saves).Space("test"), input, output, token));

        /// <param name="serve">Runs a server over (input, output) until cancelled.</param>
        public static Task<Client> StartAsync(Func<Stream, Stream, CancellationToken, Task> serve)
        {
            var client = new Client();
            client._server = serve(client._toServer.Reader.AsStream(), client._toClient.Writer.AsStream(), client._stop.Token);
            client._writer = new StreamWriter(client._toServer.Writer.AsStream()) { AutoFlush = true };
            client._reader = new StreamReader(client._toClient.Reader.AsStream());
            return Task.FromResult(client);
        }

        public async Task<JsonNode> RequestAsync(string method, JsonObject? parameters = null)
        {
            var id = ++_id;
            await SendAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters ?? new JsonObject() });
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (await _reader.ReadLineAsync(timeout.Token) is { } line)
            {
                var message = JsonNode.Parse(line)!;
                if (message["id"]?.GetValue<int>() != id)
                    continue;
                if (message["error"] is { } error)
                    throw new InvalidOperationException(error.ToJsonString());
                return message["result"]!;
            }
            throw new EndOfStreamException();
        }

        public Task NotifyAsync(string method) => SendAsync(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method });

        /// <summary>Calls a tool and parses its text answer as JSON.</summary>
        public async Task<JsonNode> CallAsync(string tool, JsonObject arguments)
        {
            var result = await RequestAsync("tools/call", new JsonObject { ["name"] = tool, ["arguments"] = arguments });
            Assert.NotEqual(true, result["isError"]?.GetValue<bool>());
            return JsonNode.Parse(result["content"]![0]!["text"]!.GetValue<string>())!;
        }

        private Task SendAsync(JsonObject message) => _writer.WriteLineAsync(message.ToJsonString());

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            await _toServer.Writer.CompleteAsync();
            try
            {
                await _server.WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch (OperationCanceledException)
            {
            }
            _stop.Dispose();
        }
    }
}
