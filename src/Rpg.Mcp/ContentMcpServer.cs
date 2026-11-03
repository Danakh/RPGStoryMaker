using System.Reflection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Rpg.Game.Rules;

namespace Rpg.Mcp;

/// <summary>
/// The content creation MCP server of a rule system (<see cref="ContentTools"/>). Local for now: the CLI runs it over stdio
/// (<c>rpg mcp</c>) for a chatbot on the player's machine, writing into the player's saves.
/// </summary>
public static class ContentMcpServer
{
    public const string Name = "rpg-content";

    public static McpServerOptions Options(IGameRules rules, string systemSavesDirectory)
    {
        var tools = new ContentTools(rules, systemSavesDirectory);
        var options = new McpServerOptions
        {
            ServerInfo = new Implementation { Name = Name, Title = $"RPG Solo — {rules.Name.English}", Version = "1.0.0" },
            ServerInstructions =
                $"Tools to write worlds, campaigns and adventures for a solo roleplaying game played with the {rules.Name.English} rules. " +
                "Workflow: call content_guide first and follow it (one language per piece of content); use list_content and get_content " +
                "for context (a campaign is played in an existing world); write the complete JSON; call validate_content and fix every " +
                "error until it is valid; then call save_content once the user agrees. Write original content only.",
            ToolCollection = [],
        };
        foreach (var method in typeof(ContentTools).GetMethods(BindingFlags.Public | BindingFlags.Instance)
                     .Where(m => m.GetCustomAttribute<McpServerToolAttribute>() is not null))
            options.ToolCollection.Add(McpServerTool.Create(method, tools));
        return options;
    }

    /// <summary>Serves over standard input and output until the client disconnects. Nothing else may be written to standard output.</summary>
    public static async Task RunStdioAsync(IGameRules rules, string systemSavesDirectory, CancellationToken cancellationToken = default)
    {
        var options = Options(rules, systemSavesDirectory);
        await using var server = McpServer.Create(new StdioServerTransport(options), options);
        await server.RunAsync(cancellationToken);
    }

    /// <summary>Serves over the given streams (tests, other hosts).</summary>
    public static async Task RunAsync(IGameRules rules, string systemSavesDirectory, Stream input, Stream output, CancellationToken cancellationToken = default)
    {
        var options = Options(rules, systemSavesDirectory);
        await using var server = McpServer.Create(new StreamServerTransport(input, output, Name), options);
        await server.RunAsync(cancellationToken);
    }
}
