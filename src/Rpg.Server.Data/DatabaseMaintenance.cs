using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Rpg.Server.Data;

/// <summary>What Soroto Server checks when it opens the database.</summary>
/// <param name="Integrity">"ok", or what SQLite's integrity check found.</param>
public sealed record DatabaseReport(DatabaseState State, IReadOnlyList<string> PendingMigrations, string? Integrity, string? Error)
{
    public bool IsHealthy => State == DatabaseState.Ready && Integrity == "ok" && Error is null;
}

/// <summary>Checks, dated backup copies and migrations of the server's database (Soroto Server).</summary>
public static class DatabaseMaintenance
{
    /// <summary>State, pending migrations and integrity check; a damaged or unreadable file gives an error instead of throwing.</summary>
    public static DatabaseReport Check(SorotoDatabase database)
    {
        try
        {
            var state = database.State;
            if (state == DatabaseState.Missing)
                return new DatabaseReport(state, [], null, null);
            return new DatabaseReport(state, database.PendingMigrations(), IntegrityCheck(database), null);
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return new DatabaseReport(DatabaseState.Missing, [], null, ex.Message);
        }
    }

    /// <summary>SQLite's <c>PRAGMA integrity_check</c>: "ok", or the problems found.</summary>
    public static string IntegrityCheck(SorotoDatabase database)
    {
        using var context = database.CreateContext();
        var connection = context.Database.GetDbConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA integrity_check";
        var lines = new List<string>();
        using (var reader = command.ExecuteReader())
            while (reader.Read())
                lines.Add(reader.GetString(0));
        return string.Join("; ", lines);
    }

    /// <summary>
    /// A consistent copy of the database next to it: "soroto.db" → "backups/soroto-2026-11-08-093000.db" (SQLite backup API, safe
    /// while the server runs). Returns the copy's path.
    /// </summary>
    public static string Backup(SorotoDatabase database, DateTime? now = null)
    {
        var folder = Path.Combine(Path.GetDirectoryName(database.Path)!, "backups");
        Directory.CreateDirectory(folder);
        var stamp = (now ?? DateTime.Now).ToString("yyyy-MM-dd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        var target = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(database.Path)}-{stamp}{Path.GetExtension(database.Path)}");
        using (var source = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database.Path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
        using (var destination = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = target, Pooling = false }.ToString()))
        {
            source.Open();
            destination.Open();
            source.BackupDatabase(destination);
        }
        return target;
    }

    /// <summary>Applies the pending migrations after a dated backup copy (none for a new database). Returns the copy's path, if any.</summary>
    public static string? MigrateWithBackup(SorotoDatabase database)
    {
        string? backup = database.State == DatabaseState.Outdated ? Backup(database) : null;
        database.Migrate();
        return backup;
    }
}
