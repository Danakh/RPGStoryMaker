using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;
using Rpg.Game.Storage;

namespace Rpg.Storage;

/// <summary>A document of the database: its space, collection and id.</summary>
public sealed record StoredDocument(string Space, string Collection, string Id);

/// <summary>What <see cref="SavesDatabase.Move"/> did: the documents moved, and those left in place because the target space already had one with the same id.</summary>
public sealed record SpaceMove(IReadOnlyList<StoredDocument> Moved, IReadOnlyList<StoredDocument> Skipped);

/// <summary>
/// The SQLite database of the saves (<see cref="FileName"/> in the saves directory): games, characters and content of every
/// space — a space being one player's documents for one rule system (the CLI: the system id; the server: an account's, see
/// Rpg.Server.Data's <c>AccountSaves</c>). Separate from the accounts' database: backed up and restored on its own, and the
/// same for the CLI and the local installation, which need no account.
/// <para>
/// Tables: <c>documents(space, collection, id, updated, header, json)</c>, and <c>entries(space, collection, id, seq, json)</c>
/// for what is appended to a document (a game's log). Connections are not pooled: nothing keeps the file open between two
/// operations, so it can be copied, restored or deleted whenever no operation is running.
/// </para>
/// </summary>
public sealed class SavesDatabase
{
    public const string FileName = "saves.db";

    /// <summary>Version of the tables (<c>PRAGMA user_version</c>); a database of a newer version is refused.</summary>
    private const int SchemaVersion = 1;

    /// <summary>Databases whose tables were checked by this process.</summary>
    private static readonly ConcurrentDictionary<string, bool> Ready = new(StringComparer.OrdinalIgnoreCase);

    private readonly string _connectionString;

    /// <param name="savesDirectory">The saves directory; the database is <see cref="FileName"/> in it.</param>
    public SavesDatabase(string savesDirectory)
    {
        Path = System.IO.Path.GetFullPath(System.IO.Path.Combine(savesDirectory, FileName));
        _connectionString = new SqliteConnectionStringBuilder { DataSource = Path, Pooling = false }.ToString();
    }

    public string Path { get; }

    /// <summary>The database file exists (nothing was ever saved otherwise).</summary>
    public bool Exists => File.Exists(Path);

    /// <summary>The documents of a space.</summary>
    public IDocumentStore Space(string space) => new SqliteDocumentStore(this, space);

    /// <summary>Opens a connection, creating the database and its tables when needed.</summary>
    internal SqliteConnection Open()
    {
        if (!File.Exists(Path))
        {
            Ready.TryRemove(Path, out _);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        }
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        if (!Ready.ContainsKey(Path))
        {
            Prepare(connection);
            Ready[Path] = true;
        }
        return connection;
    }

    private void Prepare(SqliteConnection connection)
    {
        int version = Convert.ToInt32(Scalar(connection, "PRAGMA user_version;"), System.Globalization.CultureInfo.InvariantCulture);
        if (version > SchemaVersion)
            throw new InvalidOperationException($"The saves database {Path} has version {version}; this version reads version {SchemaVersion}. Update the application.");
        Scalar(connection, "PRAGMA journal_mode = WAL;");
        if (version == SchemaVersion)
            return;
        Execute(connection, $"""
            CREATE TABLE IF NOT EXISTS documents (
                space TEXT NOT NULL,
                collection TEXT NOT NULL,
                id TEXT NOT NULL,
                updated INTEGER NOT NULL,
                header TEXT,
                json TEXT NOT NULL,
                PRIMARY KEY (space, collection, id));
            CREATE TABLE IF NOT EXISTS entries (
                space TEXT NOT NULL,
                collection TEXT NOT NULL,
                id TEXT NOT NULL,
                seq INTEGER NOT NULL,
                json TEXT NOT NULL,
                PRIMARY KEY (space, collection, id, seq));
            PRAGMA user_version = {SchemaVersion};
            """);
    }

    /// <summary>Every document of the spaces <paramref name="spaceFilter"/> accepts (all of them without one).</summary>
    public IReadOnlyList<StoredDocument> Documents(Func<string, bool>? spaceFilter = null)
    {
        if (!Exists)
            return [];
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT space, collection, id FROM documents ORDER BY space, collection, id;";
        using var reader = command.ExecuteReader();
        var documents = new List<StoredDocument>();
        while (reader.Read())
            if (spaceFilter is null || spaceFilter(reader.GetString(0)))
                documents.Add(new StoredDocument(reader.GetString(0), reader.GetString(1), reader.GetString(2)));
        return documents;
    }

    /// <summary>
    /// Moves every document of a space (with its entries) to another; a document the target already has is left in place.
    /// </summary>
    public SpaceMove Move(string from, string to)
    {
        if (!Exists || from == to)
            return new SpaceMove([], []);
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        var documents = new List<StoredDocument>();
        using (var list = Command(connection, "SELECT collection, id FROM documents WHERE space = $space ORDER BY collection, id;", ("$space", from)))
        using (var reader = list.ExecuteReader())
            while (reader.Read())
                documents.Add(new StoredDocument(from, reader.GetString(0), reader.GetString(1)));
        var moved = new List<StoredDocument>();
        var skipped = new List<StoredDocument>();
        foreach (var document in documents)
        {
            var key = new (string, object?)[] { ("$from", from), ("$to", to), ("$collection", document.Collection), ("$id", document.Id) };
            using var exists = Command(connection, "SELECT 1 FROM documents WHERE space = $to AND collection = $collection AND id = $id;", key);
            if (exists.ExecuteScalar() is not null)
            {
                skipped.Add(document);
                continue;
            }
            using var move = Command(connection, """
                UPDATE documents SET space = $to WHERE space = $from AND collection = $collection AND id = $id;
                DELETE FROM entries WHERE space = $to AND collection = $collection AND id = $id;
                UPDATE entries SET space = $to WHERE space = $from AND collection = $collection AND id = $id;
                """, key);
            move.ExecuteNonQuery();
            moved.Add(document with { Space = to });
        }
        transaction.Commit();
        return new SpaceMove(moved, skipped);
    }

    /// <summary>Deletes every document of the spaces <paramref name="spaceFilter"/> accepts.</summary>
    public void Delete(Func<string, bool> spaceFilter)
    {
        if (!Exists)
            return;
        var spaces = Documents(spaceFilter).Select(d => d.Space).Distinct().ToList();
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        foreach (var space in spaces)
        {
            using var delete = Command(connection, "DELETE FROM documents WHERE space = $space; DELETE FROM entries WHERE space = $space;", ("$space", space));
            delete.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    /// <summary>A consistent copy of the database into <paramref name="destination"/> (SQLite backup API), even while it is used.</summary>
    public void Backup(string destination)
    {
        using var source = Open();
        using var target = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = destination, Pooling = false }.ToString());
        target.Open();
        source.BackupDatabase(target);
    }

    internal static SqliteCommand Command(SqliteConnection connection, string sql, params (string Name, object? Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }

    private static object? Scalar(SqliteConnection connection, string sql)
    {
        using var command = Command(connection, sql);
        return command.ExecuteScalar();
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = Command(connection, sql);
        command.ExecuteNonQuery();
    }
}
