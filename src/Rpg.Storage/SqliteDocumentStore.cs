using Microsoft.Data.Sqlite;
using Rpg.Game.Storage;

namespace Rpg.Storage;

/// <summary>The documents of one space of a <see cref="SavesDatabase"/>. Every write is one transaction.</summary>
public sealed class SqliteDocumentStore(SavesDatabase database, string space) : IDocumentStore
{
    public string Space => space;

    public IReadOnlyList<DocumentInfo> List(string collection)
    {
        if (!database.Exists)
            return [];
        using var connection = database.Open();
        using var command = SavesDatabase.Command(connection,
            "SELECT id, updated, header FROM documents WHERE space = $space AND collection = $collection ORDER BY id;",
            ("$space", space), ("$collection", collection));
        using var reader = command.ExecuteReader();
        var documents = new List<DocumentInfo>();
        while (reader.Read())
            documents.Add(new DocumentInfo(reader.GetString(0), new DateTime(reader.GetInt64(1), DateTimeKind.Utc), reader.IsDBNull(2) ? null : reader.GetString(2)));
        return documents;
    }

    public bool Exists(string collection, string id) => Scalar(collection, id, "SELECT 1 FROM documents WHERE " + Key + ";") is not null;

    public string? Read(string collection, string id) => Scalar(collection, id, "SELECT json FROM documents WHERE " + Key + ";") as string;

    public void Write(string collection, string id, string json, string? header = null)
    {
        DocumentIds.Check(id);
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction();
        Upsert(connection, collection, id, json, header);
        transaction.Commit();
    }

    public void Write(string collection, string id, string json, string? header, int entriesKept, IReadOnlyList<string> appended)
    {
        DocumentIds.Check(id);
        DocumentIds.CheckKept(entriesKept);
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction();
        Upsert(connection, collection, id, json, header);
        using (var truncate = Command(connection, collection, id, "DELETE FROM entries WHERE " + Key + " AND seq >= $kept;"))
        {
            truncate.Parameters.AddWithValue("$kept", entriesKept);
            truncate.ExecuteNonQuery();
        }
        using (var insert = Command(connection, collection, id, "INSERT INTO entries (space, collection, id, seq, json) VALUES ($space, $collection, $id, $seq, $json);"))
        {
            var seq = insert.Parameters.Add("$seq", SqliteType.Integer);
            var entry = insert.Parameters.Add("$json", SqliteType.Text);
            insert.Prepare();
            for (int i = 0; i < appended.Count; i++)
            {
                seq.Value = entriesKept + i;
                entry.Value = appended[i];
                insert.ExecuteNonQuery();
            }
        }
        transaction.Commit();
    }

    public IReadOnlyList<string> ReadEntries(string collection, string id)
    {
        if (!DocumentIds.IsValid(id) || !database.Exists)
            return [];
        using var connection = database.Open();
        using var command = Command(connection, collection, id, "SELECT json FROM entries WHERE " + Key + " ORDER BY seq;");
        using var reader = command.ExecuteReader();
        var entries = new List<string>();
        while (reader.Read())
            entries.Add(reader.GetString(0));
        return entries;
    }

    public int CountEntries(string collection, string id) =>
        Convert.ToInt32(Scalar(collection, id, "SELECT COUNT(*) FROM entries WHERE " + Key + ";") ?? 0L, System.Globalization.CultureInfo.InvariantCulture);

    public void Delete(string collection, string id)
    {
        DocumentIds.Check(id);
        if (!database.Exists)
            return;
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction();
        using var delete = Command(connection, collection, id, $"DELETE FROM documents WHERE {Key}; DELETE FROM entries WHERE {Key};");
        delete.ExecuteNonQuery();
        transaction.Commit();
    }

    public string Describe(string collection) => $"{database.Path} ({space}/{collection})";

    private const string Key = "space = $space AND collection = $collection AND id = $id";

    private SqliteCommand Command(SqliteConnection connection, string collection, string id, string sql) =>
        SavesDatabase.Command(connection, sql, ("$space", space), ("$collection", collection), ("$id", id));

    private object? Scalar(string collection, string id, string sql)
    {
        if (!DocumentIds.IsValid(id) || !database.Exists)
            return null;
        using var connection = database.Open();
        using var command = Command(connection, collection, id, sql);
        return command.ExecuteScalar();
    }

    private void Upsert(SqliteConnection connection, string collection, string id, string json, string? header)
    {
        using var command = Command(connection, collection, id, """
            INSERT INTO documents (space, collection, id, updated, header, json) VALUES ($space, $collection, $id, $updated, $header, $json)
            ON CONFLICT (space, collection, id) DO UPDATE SET updated = excluded.updated, header = excluded.header, json = excluded.json;
            """);
        command.Parameters.AddWithValue("$updated", DateTime.UtcNow.Ticks);
        command.Parameters.AddWithValue("$header", (object?)header ?? DBNull.Value);
        command.Parameters.AddWithValue("$json", json);
        command.ExecuteNonQuery();
    }
}
