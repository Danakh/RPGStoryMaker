using System.Globalization;
using System.IO.Compression;
using Rpg.Storage;

namespace Rpg.Server.Data;

/// <summary>A backup archive: when, why, its file and size.</summary>
public sealed record BackupInfo(string Path, DateTime CreatedAt, string Reason, long Size)
{
    public string FileName => System.IO.Path.GetFileName(Path);
}

/// <summary>
/// Full backups of a server: one dated zip holding a consistent copy of the database (SQLite backup API) and the saves folder
/// (its saves database copied the same way: games, characters, content of every account). Made by Soroto Server before each
/// update and on demand, restored from it. Automatic backups beyond <see cref="KeptAutomatic"/> are deleted, oldest first.
/// </summary>
public static class ServerBackups
{
    public const int KeptAutomatic = 10;
    private const string DatabaseEntry = "database/" + SorotoDatabase.FileName;
    private const string Prefix = "soroto-backup-";
    private const string SavesPrefix = "saves/";

    /// <summary>"soroto-backup-2026-11-08-093000-update.zip": reason "update" (automatic), "manual", "before-restore"…</summary>
    public static BackupInfo Create(SorotoDatabase database, string savesFolder, string backupFolder, string reason, DateTime? now = null)
    {
        Directory.CreateDirectory(backupFolder);
        var time = now ?? DateTime.Now;
        var path = Path.Combine(backupFolder, $"{Prefix}{time.ToString("yyyy-MM-dd-HHmmss", CultureInfo.InvariantCulture)}-{reason}.zip");
        var temporaryDatabase = Path.Combine(backupFolder, $"soroto-{Guid.NewGuid():N}.db.tmp");
        var temporarySaves = Path.Combine(backupFolder, $"saves-{Guid.NewGuid():N}.db.tmp");
        try
        {
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            if (File.Exists(database.Path))
            {
                var copy = DatabaseMaintenance.Backup(database, time);
                File.Move(copy, temporaryDatabase);
                zip.CreateEntryFromFile(temporaryDatabase, DatabaseEntry);
            }
            if (Directory.Exists(savesFolder))
            {
                var saves = new SavesDatabase(savesFolder);
                foreach (var file in Directory.GetFiles(savesFolder, "*", SearchOption.AllDirectories))
                {
                    var entry = SavesPrefix + Path.GetRelativePath(savesFolder, file).Replace('\\', '/');
                    if (Path.GetFullPath(file).Equals(saves.Path, StringComparison.OrdinalIgnoreCase))
                    {
                        // The saves database through the SQLite backup API: a consistent copy even while the server writes.
                        saves.Backup(temporarySaves);
                        zip.CreateEntryFromFile(temporarySaves, entry);
                    }
                    else if (!file.EndsWith(SavesDatabase.FileName + "-wal", StringComparison.OrdinalIgnoreCase)
                        && !file.EndsWith(SavesDatabase.FileName + "-shm", StringComparison.OrdinalIgnoreCase))
                        zip.CreateEntryFromFile(file, entry);
                }
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            foreach (var temporary in new[] { temporaryDatabase, temporarySaves })
                if (File.Exists(temporary))
                    File.Delete(temporary);
        }
        if (reason == "update")
            Prune(backupFolder);
        return Read(path)!;
    }

    public static IReadOnlyList<BackupInfo> List(string backupFolder) => Directory.Exists(backupFolder)
        ? [.. Directory.GetFiles(backupFolder, Prefix + "*.zip").Select(Read).OfType<BackupInfo>().OrderByDescending(b => b.CreatedAt)]
        : [];

    private static BackupInfo? Read(string path)
    {
        // soroto-backup-yyyy-MM-dd-HHmmss-<reason>.zip
        var name = Path.GetFileNameWithoutExtension(path)[Prefix.Length..];
        if (name.Length < 18 || !DateTime.TryParseExact(name[..17], "yyyy-MM-dd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            return null;
        return new BackupInfo(path, time, name.Length > 18 ? name[18..] : "", new FileInfo(path).Length);
    }

    private static void Prune(string backupFolder)
    {
        foreach (var old in List(backupFolder).Where(b => b.Reason == "update").Skip(KeptAutomatic))
            File.Delete(old.Path);
    }

    /// <summary>
    /// Restores a backup (the server must be stopped): a "before-restore" backup of the current state is made first, then the
    /// database file and the saves folder are replaced by the archive's. Returns the safety backup.
    /// </summary>
    public static BackupInfo Restore(BackupInfo backup, SorotoDatabase database, string savesFolder, string backupFolder)
    {
        var safety = Create(database, savesFolder, backupFolder, "before-restore");
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        using var zip = ZipFile.OpenRead(backup.Path);
        if (zip.GetEntry(DatabaseEntry) is { } entry)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(database.Path)!);
            // The journal of the replaced database goes first: a server stopped by force leaves one, which SQLite would play again
            // over the restored database.
            foreach (var journal in new[] { "-wal", "-shm" })
                Retry(() => File.Delete(database.Path + journal));
            Retry(() => entry.ExtractToFile(database.Path, overwrite: true));
        }
        if (Directory.Exists(savesFolder))
            Retry(() => Directory.Delete(savesFolder, recursive: true));
        Directory.CreateDirectory(savesFolder);
        var root = Path.GetFullPath(savesFolder) + Path.DirectorySeparatorChar;
        foreach (var file in zip.Entries.Where(e => e.FullName.StartsWith(SavesPrefix, StringComparison.Ordinal) && e.Name.Length > 0))
        {
            var target = Path.GetFullPath(Path.Combine(savesFolder, file.FullName[SavesPrefix.Length..]));
            // Never outside the saves folder, whatever the archive says.
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            Retry(() => file.ExtractToFile(target, overwrite: true));
        }
        return safety;
    }

    /// <summary>A file briefly locked (antivirus, indexer, a closing connection): tried again a few times before giving up.</summary>
    private static void Retry(Action action)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (IOException) when (attempt < 5)
            {
                Thread.Sleep(200 * attempt);
            }
        }
    }
}
