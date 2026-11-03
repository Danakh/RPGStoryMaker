using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.AI;
using Rpg.Game;
using Rpg.Cli.Abstractions;
using Rpg.Localization;
using Rpg.Mcp;

namespace Rpg.Cli.Commands;

/// <summary>
/// rpg mcp [config]: the content creation MCP server, for a chatbot that can call tools (Claude Desktop, Claude Code…);
/// rpg mcp world &lt;game&gt;: the read-only server over a game's world, started for a GM that can call tools.
/// </summary>
public static class McpCommands
{
    public static async Task<int> RunAsync(CliContext context, ICliModule module)
    {
        var l = context.Language;
        var rules = module.GameRules ?? throw new LocalizedException(LocalizedText.Create(language => language.Pick(
            $"Le système {context.System.Name[language]} ne peut pas encore être joué.",
            $"The {context.System.Name[language]} system cannot be played yet.")));

        if (context.Args.Positional.ElementAtOrDefault(1)?.ToLowerInvariant() == "config")
            return Config(context, l);
        Func<CancellationToken, Task> serve;
        if (context.Args.Positional.ElementAtOrDefault(1)?.ToLowerInvariant() == "world")
        {
            var game = context.Args.Positional.ElementAtOrDefault(2) ?? throw new LocalizedException(
                "Usage : rpg mcp world <partie>", "Usage: rpg mcp world <game>");
            var repository = new GameRepository(context.SavesDirectory);
            serve = token => WorldMcpServer.RunStdioAsync(() => repository.Find(game), token);
        }
        else
            serve = token => ContentMcpServer.RunStdioAsync(rules, context.SavesDirectory, token);

        // Standard output belongs to the protocol from here on.
        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancellation.Cancel();
        };
        try
        {
            await serve(cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            // Ctrl+C.
        }
        return 0;
    }

    /// <summary>How to start this program again: its executable, or "dotnet &lt;dll&gt;" when run through the dotnet host.</summary>
    public static (string Command, IReadOnlyList<string> Prefix) Self()
    {
        var process = Environment.ProcessPath ?? "rpg";
        return Path.GetFileNameWithoutExtension(process).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            ? (process, [typeof(McpCommands).Assembly.Location])
            : (process, []);
    }

    /// <summary>The read-only world server of a game (<c>rpg mcp world &lt;game&gt;</c>) with the same saves directory and system.</summary>
    public static McpServerSpec WorldServer(string gameId, string systemId, CliArgs cli)
    {
        var (command, prefix) = Self();
        return new McpServerSpec(WorldMcpServer.Name, command,
            [.. prefix, "mcp", "world", gameId, "--saves", Path.GetFullPath(CliOptions.SavesDirectory(cli)), "--system", systemId]);
    }

    /// <summary>The configuration to give the chatbot application: this executable, the saves directory and the system.</summary>
    private static int Config(CliContext context, Language l)
    {
        var (executable, prefix) = Self();
        var saves = Path.GetFullPath(CliOptions.SavesDirectory(context.Args));
        string[] arguments = [.. prefix, "mcp", "--saves", saves, "--system", context.System.Id];
        var desktop = new JsonObject
        {
            ["mcpServers"] = new JsonObject
            {
                ["rpg"] = new JsonObject
                {
                    ["command"] = executable,
                    ["args"] = new JsonArray([.. arguments.Select(a => (JsonNode)JsonValue.Create(a))]),
                },
            },
        };
        Console.WriteLine(l.Pick(
            "Claude Desktop : Réglages > Développeur > Modifier la configuration (claude_desktop_config.json), ajoutez :",
            "Claude Desktop: Settings > Developer > Edit Config (claude_desktop_config.json), add:"));
        Console.WriteLine(desktop.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        Console.WriteLine();
        Console.WriteLine(l.Pick("Claude Code :", "Claude Code:"));
        Console.WriteLine($"claude mcp add rpg -- \"{executable}\" {string.Join(' ', arguments.Select(a => a.Contains(' ') ? $"\"{a}\"" : a))}");
        Console.WriteLine();
        Console.WriteLine(l.Pick(
            "Puis demandez par exemple : « Écris-moi un monde nordique pour le jeu de rôle, en français, et enregistre-le. » Le chatbot lit la consigne, vérifie son fichier et l'enregistre dans vos contenus.",
            "Then ask for instance: \"Write me a northern world for the roleplaying game, in English, and save it.\" The chatbot reads the guide, checks its file and saves it into your content."));
        Console.WriteLine(l.Pick(
            "Compilez le jeu avant (dotnet build) : l'application lance cet exécutable directement ; quittez-la pour recompiler (l'exécutable est alors verrouillé).",
            "Build the game first (dotnet build): the application starts this executable directly; quit it to rebuild (the executable is locked meanwhile)."));
        return 0;
    }
}
