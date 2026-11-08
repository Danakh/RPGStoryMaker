using System.Globalization;

namespace Rpg.Server.Data;

/// <summary>
/// Where the server keeps an account's games, characters and content: <c>&lt;saves&gt;/&lt;system id&gt;/accounts/&lt;account id&gt;/</c>,
/// laid out like a system's saves directory of the CLI (games/, characters/, worlds/, campaigns/, adventures/). The CLI keeps
/// using <c>&lt;saves&gt;/&lt;system id&gt;/</c> directly, without accounts.
/// </summary>
public static class AccountSaves
{
    public const string AccountsFolder = "accounts";

    /// <summary>The folders of a system's saves directory that belong to a player (moved by <see cref="AttachLegacy"/>).</summary>
    public static readonly IReadOnlyList<string> PlayerFolders = ["games", "characters", "worlds", "campaigns", "adventures"];

    public static string Directory(string savesDirectory, string systemId, int accountId) =>
        Path.Combine(savesDirectory, systemId, AccountsFolder, accountId.ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// Attaches the saves written before accounts (<c>&lt;saves&gt;/&lt;system&gt;/games</c>…) to an account: every file is moved into the
    /// account's folder; a file already there is kept and the old one left in place (listed in the result). Returns what was moved.
    /// </summary>
    public static LegacyAttachment AttachLegacy(string savesDirectory, int accountId)
    {
        var moved = new List<string>();
        var skipped = new List<string>();
        if (!System.IO.Directory.Exists(savesDirectory))
            return new LegacyAttachment(moved, skipped);
        foreach (var systemDirectory in System.IO.Directory.GetDirectories(savesDirectory))
        {
            var systemId = Path.GetFileName(systemDirectory);
            var target = Directory(savesDirectory, systemId, accountId);
            foreach (var folder in PlayerFolders)
            {
                var source = Path.Combine(systemDirectory, folder);
                if (!System.IO.Directory.Exists(source))
                    continue;
                foreach (var file in System.IO.Directory.GetFiles(source, "*", SearchOption.AllDirectories))
                {
                    var relative = Path.GetRelativePath(systemDirectory, file);
                    var destination = Path.Combine(target, relative);
                    if (File.Exists(destination))
                    {
                        skipped.Add(Path.Combine(systemId, relative));
                        continue;
                    }
                    System.IO.Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Move(file, destination);
                    moved.Add(Path.Combine(systemId, relative));
                }
                if (System.IO.Directory.GetFiles(source, "*", SearchOption.AllDirectories).Length == 0)
                    System.IO.Directory.Delete(source, recursive: true);
            }
        }
        return new LegacyAttachment(moved, skipped);
    }

    /// <summary>Saves written before accounts that are still waiting to be attached (relative paths).</summary>
    public static IReadOnlyList<string> Legacy(string savesDirectory)
    {
        if (!System.IO.Directory.Exists(savesDirectory))
            return [];
        return [.. System.IO.Directory.GetDirectories(savesDirectory)
            .SelectMany(system => PlayerFolders
                .Select(folder => Path.Combine(system, folder))
                .Where(System.IO.Directory.Exists)
                .SelectMany(folder => System.IO.Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
                .Select(file => Path.GetRelativePath(savesDirectory, file)))];
    }

    /// <summary>Deletes every save of the account, in every system.</summary>
    public static void DeleteAccount(string savesDirectory, int accountId)
    {
        if (!System.IO.Directory.Exists(savesDirectory))
            return;
        foreach (var systemDirectory in System.IO.Directory.GetDirectories(savesDirectory))
        {
            var folder = Directory(savesDirectory, Path.GetFileName(systemDirectory), accountId);
            if (System.IO.Directory.Exists(folder))
                System.IO.Directory.Delete(folder, recursive: true);
        }
    }
}

public sealed record LegacyAttachment(IReadOnlyList<string> Moved, IReadOnlyList<string> Skipped);
