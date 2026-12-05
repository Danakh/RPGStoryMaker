using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Rpg.Contracts;
using Rpg.Hosting;
using Rpg.Server.Data;

namespace Rpg.Server;

/// <summary>
/// "Export a diagnostic" for a tester (play page, server's own machine only — local Soroto): a zip the player opens and checks
/// before attaching it to a GitHub issue; nothing is sent anywhere. It holds the versions and the platform, the models of each
/// role (name, type, model: never a URL or a key), the game's save, its recorded model calls when the trace is on, the server's
/// recent errors and its latest log files. Addresses and anything looking like an API key are blanked out of the texts that
/// are not the game itself (<see cref="Redact"/>).
/// </summary>
public static partial class Diagnostics
{
    /// <summary>Log files kept (the latest), and their size at most (their end).</summary>
    public const int LogFiles = 2;
    public const int MaxLogBytes = 1_000_000;

    /// <summary>Readable by the player: accents and dashes as they are (the zip is a file, never HTML).</summary>
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static async Task<IResult> ExportAsync(string system, string id, HttpContext context, GameHost host, AccountModels models,
        AccountService accounts, ServerSettingsService serverSettings, IHttpClientFactory httpClients, IConfiguration configuration,
        RecentErrors errors, CancellationToken ct)
    {
        var language = Endpoints.LanguageOf(context);
        var accountId = Accounts.AccountIdOf(context.User)!.Value;
        string game;
        try
        {
            game = host.ExportGame(system, id);
        }
        catch (Rpg.Localization.LocalizedException ex)
        {
            return Results.BadRequest(new ErrorResponse(ex.Text[language]));
        }
        var described = await PlayerModels.DescribeAsync(accountId, models, accounts, serverSettings, httpClients, configuration, ct);

        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(archive, "README.txt", Readme);
            Add(archive, "about.json", JsonSerializer.Serialize(new
            {
                soroto = SorotoVersion.Current,
                mode = LocalMode.IsOn(configuration) ? "local" : "server",
                os = RuntimeInformation.OSDescription,
                architecture = RuntimeInformation.OSArchitecture.ToString(),
                runtime = RuntimeInformation.FrameworkDescription,
                system,
                game = id,
                quality = configuration["Game:Quality"],
                models = new
                {
                    roles = described.Effective.ToDictionary(r => r.Key, r => described.Options.FirstOrDefault(o => o.Id == r.Value)?.Name),
                    available = described.Options.Select(o => new { o.Name, o.Kind, o.Model, o.Ready, problem = o.Problem is null ? null : Redact(o.Problem) }),
                },
                exported = DateTimeOffset.Now,
            }, Json));
            Add(archive, "game.json", game);
            if (host.LlmTrace(system, id, language) is { Count: > 0 } trace)
                Add(archive, "llm-trace.json", JsonSerializer.Serialize(trace, Json));
            if (errors.All.Where(e => e.AccountId == accountId).ToList() is { Count: > 0 } recent)
                Add(archive, "errors.json", Redact(JsonSerializer.Serialize(recent, Json)));
            foreach (var log in LatestLogs(configuration))
                Add(archive, $"logs/{Path.GetFileName(log)}", Redact(ReadEnd(log)));
        }
        var name = $"soroto-diagnostic-{id}-{DateTimeOffset.Now:yyyyMMdd-HHmm}.zip";
        return Results.File(zip.ToArray(), "application/zip", name);
    }

    /// <summary>The log folder: configuration "LogFolder", else "logs" in the local mode's data folder; none for the public server.</summary>
    private static IEnumerable<string> LatestLogs(IConfiguration configuration)
    {
        var folder = configuration["LogFolder"] is { Length: > 0 } set ? set
            : LocalMode.IsOn(configuration) ? Path.Combine(LocalMode.DataFolder(configuration), "logs") : null;
        if (folder is null || !Directory.Exists(folder))
            return [];
        return Directory.GetFiles(folder, "*.log").OrderByDescending(File.GetLastWriteTimeUtc).Take(LogFiles);
    }

    private static string ReadEnd(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > MaxLogBytes)
            stream.Seek(-MaxLogBytes, SeekOrigin.End);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// <summary>Blanks out web addresses (a model server's, a bridge's) and what looks like an API key or a bearer token.</summary>
    public static string Redact(string text) => Key().Replace(Address().Replace(text, "<url>"), "<key>");

    // A URL, else a bare IPv4 address or "localhost" with its port (connection errors name the host without the scheme).
    [GeneratedRegex(@"\b(?:https?|wss?)://[^\s""'<>)]+|\b(?:\d{1,3}\.){3}\d{1,3}(?::\d+)?\b|\blocalhost(?::\d+)?\b", RegexOptions.IgnoreCase)]
    private static partial Regex Address();

    [GeneratedRegex(@"\b(?:sk|pk|rk|key|sess)-[A-Za-z0-9_\-]{12,}|\bBearer\s+[A-Za-z0-9._\-]{12,}", RegexOptions.IgnoreCase)]
    private static partial Regex Key();

    private static void Add(ZipArchive archive, string name, string text)
    {
        using var writer = new StreamWriter(archive.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
        writer.Write(text);
    }

    private const string Readme = """
        Soroto diagnostic
        =================
        Open and check these files before attaching the zip to a GitHub issue: nothing was sent anywhere.
        - about.json: versions, platform, the models of each role (names only: no address, no key).
        - game.json: the whole game (character, world, story, event log). It holds what you wrote in the game.
        - llm-trace.json: the model calls of the last turns (prompts and raw answers), when the trace is on (Admin page).
        - errors.json: the server's recent errors for your account.
        - logs/: the end of the latest log files, addresses and keys blanked out.

        Diagnostic Soroto
        =================
        Ouvrez et vérifiez ces fichiers avant de joindre le zip à un ticket GitHub : rien n'a été envoyé.
        - about.json : versions, plateforme, les modèles de chaque rôle (noms seulement : ni adresse ni clé).
        - game.json : toute la partie (personnage, monde, histoire, journal des événements). Elle contient ce que vous avez écrit.
        - llm-trace.json : les appels aux modèles des derniers tours (prompts et réponses brutes), si la trace est active (page Admin).
        - errors.json : les erreurs récentes du serveur pour votre compte.
        - logs/ : la fin des derniers journaux, adresses et clés masquées.
        """;
}
