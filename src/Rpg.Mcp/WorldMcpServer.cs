using System.Reflection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Rpg.Game;

namespace Rpg.Mcp;

/// <summary>
/// The read-only MCP server over the world of one game (<see cref="WorldTools"/>), started by the CLI (<c>rpg mcp world &lt;game&gt;</c>)
/// for a game master model that can call tools: <c>ClaudeCodeProvider</c> passes it with <c>--mcp-config</c>.
/// </summary>
public static class WorldMcpServer
{
    public const string Name = "rpg-world";

    /// <param name="load">Reads the game's save (on every call: the world of the last saved turn).</param>
    /// <param name="store">The player's space: when given, the world chronicle's tools are offered too (<see cref="ChronicleTools"/>,
    /// the game's world by default).</param>
    public static McpServerOptions Options(Func<GameSession> load, Rpg.Game.Storage.IDocumentStore? store = null)
    {
        var tools = new WorldTools(load);
        var options = new McpServerOptions
        {
            ServerInfo = new Implementation { Name = Name, Title = "Soroto — world of the game", Version = "1.0.0" },
            ServerInstructions =
                "Read-only lookups in the world of the solo game you are running as game master: NPCs, places, ways and facts that " +
                "the prompt only names, and the past chapters and scenes it only shows condensed. Use them when you need details; change the world only through the actions of your answer." +
                (store is null ? "" : " The chronicle_* tools show what every game played in this world left there (this one included): " +
                    "another game's story is not true in this one, only its own entries are."),
            ToolCollection = [],
        };
        foreach (var method in typeof(WorldTools).GetMethods(BindingFlags.Public | BindingFlags.Instance)
                     .Where(m => m.GetCustomAttribute<McpServerToolAttribute>() is not null))
            options.ToolCollection.Add(McpServerTool.Create(method, tools));
        if (store is not null)
            ContentMcpServer.AddChronicleTools(options, new ChronicleTools(store, () => Rpg.Game.Chronicle.GameChronicle.WorldKey(load())));
        return options;
    }

    /// <summary>Serves over standard input and output until the client disconnects. Nothing else may be written to standard output.</summary>
    public static async Task RunStdioAsync(Func<GameSession> load, Rpg.Game.Storage.IDocumentStore? store = null, CancellationToken cancellationToken = default)
    {
        var options = Options(load, store);
        await using var server = McpServer.Create(new StdioServerTransport(options), options);
        await server.RunAsync(cancellationToken);
    }

    /// <summary>Serves over the given streams (tests, other hosts).</summary>
    public static async Task RunAsync(Func<GameSession> load, Stream input, Stream output, CancellationToken cancellationToken = default,
        Rpg.Game.Storage.IDocumentStore? store = null)
    {
        var options = Options(load, store);
        await using var server = McpServer.Create(new StreamServerTransport(input, output, Name), options);
        await server.RunAsync(cancellationToken);
    }
}
