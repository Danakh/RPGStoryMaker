using Microsoft.Data.Sqlite;

namespace Rpg.Storage;

/// <summary>A consistent copy of a SQLite database, even while it is used (SQLite backup API).</summary>
public static class SqliteCopy
{
    /// <summary>Copies the database of an open connection into the file <paramref name="destination"/>.</summary>
    public static void To(SqliteConnection source, string destination)
    {
        using var target = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = destination, Pooling = false }.ToString());
        target.Open();
        // The last connection to close locks the database for an instant: the copy waits for it instead of failing at once.
        using (var wait = source.CreateCommand())
        {
            wait.CommandText = "PRAGMA busy_timeout = 5000;";
            wait.ExecuteNonQuery();
        }
        source.BackupDatabase(target);
    }
}
