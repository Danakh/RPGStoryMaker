using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Rpg.Server.Data;

public enum DatabaseState
{
    /// <summary>No file at the path.</summary>
    Missing,
    /// <summary>The file exists but some migrations are not applied yet.</summary>
    Outdated,
    Ready,
}

/// <summary>The database is missing or not up to date: the server does not start.</summary>
public sealed class DatabaseNotReadyException(string message) : Exception(message);

/// <summary>The SQLite file of the server (one file, outside the repository): creation, migrations, contexts.</summary>
public sealed class SorotoDatabase(string path)
{
    /// <summary>The file's name in a data folder.</summary>
    public const string FileName = "soroto.db";

    public string Path { get; } = System.IO.Path.GetFullPath(path);

    private string ConnectionString => new SqliteConnectionStringBuilder { DataSource = Path, ForeignKeys = true }.ToString();

    public SorotoDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<SorotoDbContext>().UseSqlite(ConnectionString).Options);

    public DatabaseState State
    {
        get
        {
            // Checked first: opening a connection would create an empty file.
            if (!File.Exists(Path))
                return DatabaseState.Missing;
            return PendingMigrations().Count > 0 ? DatabaseState.Outdated : DatabaseState.Ready;
        }
    }

    /// <summary>Migrations not applied yet, oldest first.</summary>
    public IReadOnlyList<string> PendingMigrations()
    {
        using var context = CreateContext();
        return [.. context.Database.GetPendingMigrations()];
    }

    /// <summary>Creates the file if needed and applies every pending migration.</summary>
    public void Migrate()
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        using var context = CreateContext();
        context.Database.Migrate();
    }

    /// <summary>Throws <see cref="DatabaseNotReadyException"/> unless the database exists and is up to date.</summary>
    public void EnsureReady(string howToFix)
    {
        var state = State;
        if (state == DatabaseState.Missing)
            throw new DatabaseNotReadyException($"The Soroto database does not exist: {Path}. {howToFix}");
        if (state == DatabaseState.Outdated)
            throw new DatabaseNotReadyException(
                $"The Soroto database is not up to date ({string.Join(", ", PendingMigrations())} to apply): {Path}. {howToFix}");
    }
}
