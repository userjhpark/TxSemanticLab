using Microsoft.Data.Sqlite;

namespace TxSemanticLab.App.Base.Search;

internal static class SqliteSearchBackend
{
    private static SqliteConnection Connect(string directory, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, "sqlite.db"), Mode = mode, Pooling = false
        }.ToString());
        try { connection.Open(); return connection; }
        catch { connection.Dispose(); throw; }
    }

    internal static string Build(string directory, IReadOnlyList<IndexRecord> records, string fingerprint, CancellationToken token)
    {
        using var connection = Connect(directory, SqliteOpenMode.ReadWriteCreate);
        using var transaction = connection.BeginTransaction();
        using var schema = connection.CreateCommand();
        schema.Transaction = transaction;
        schema.CommandText = "CREATE VIRTUAL TABLE chunks USING fts5(record_id UNINDEXED, searchable UNINDEXED, tokens, tokenize='unicode61'); CREATE TABLE metadata(fingerprint TEXT NOT NULL);";
        schema.ExecuteNonQuery();
        using var metadata = connection.CreateCommand();
        metadata.Transaction = transaction;
        metadata.CommandText = "INSERT INTO metadata VALUES ($fingerprint);";
        metadata.Parameters.AddWithValue("$fingerprint", fingerprint);
        metadata.ExecuteNonQuery();
        using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = "INSERT INTO chunks(record_id, searchable, tokens) VALUES ($id, $searchable, $tokens);";
        var id = insert.Parameters.Add("$id", SqliteType.Text);
        var searchable = insert.Parameters.Add("$searchable", SqliteType.Integer);
        var tokens = insert.Parameters.Add("$tokens", SqliteType.Text);
        insert.Prepare();
        foreach (var record in records)
        {
            token.ThrowIfCancellationRequested();
            id.Value = record.Id;
            searchable.Value = record.Searchable ? 1 : 0;
            tokens.Value = record.Tokens;
            insert.ExecuteNonQuery();
        }
        transaction.Commit();
        using var version = connection.CreateCommand();
        version.CommandText = "SELECT sqlite_version();";
        return (string)version.ExecuteScalar()!;
    }

    internal static void Validate(string directory, string fingerprint, int count)
    {
        using var connection = Connect(directory, SqliteOpenMode.ReadOnly);
        CheckFingerprint(connection, fingerprint);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM chunks;";
        if ((long)command.ExecuteScalar()! != count) throw new InvalidDataException("SQLite index count mismatch.");
    }

    internal static IReadOnlyList<NativeMatch> Search(IndexGeneration generation, IReadOnlyList<string> tokens, CancellationToken token)
    {
        using var connection = Connect(generation.Directory, SqliteOpenMode.ReadOnly);
        CheckFingerprint(connection, generation.Manifest.CorpusFingerprint);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT record_id, bm25(chunks) FROM chunks WHERE chunks MATCH $match AND searchable = 1 ORDER BY bm25(chunks), record_id LIMIT 5;";
        command.Parameters.AddWithValue("$match", string.Join(" AND ", tokens.Select(term => "\"" + term + "\"")));
        var result = new List<NativeMatch>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            token.ThrowIfCancellationRequested();
            result.Add(new NativeMatch(reader.GetString(0), -reader.GetDouble(1)));
        }
        return result;
    }

    private static void CheckFingerprint(SqliteConnection connection, string fingerprint)
    {
        using var metadata = connection.CreateCommand();
        metadata.CommandText = "SELECT fingerprint FROM metadata;";
        if ((string?)metadata.ExecuteScalar() != fingerprint) throw new InvalidDataException("SQLite corpus fingerprint mismatch.");
    }
}
