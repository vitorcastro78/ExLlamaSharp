using Microsoft.Data.Sqlite;

namespace ExLlamaSharp.Server.Data;

/// <summary>Adds columns that EnsureCreated will not apply to an existing SQLite file.</summary>
public static class SchemaPatcher
{
    public static void Apply(string dataRoot)
    {
        var dbPath = Path.Combine(dataRoot, "app.db");
        if (!File.Exists(dbPath))
        {
            return;
        }

        using var conn = new SqliteConnection($"Data Source={dbPath}");
        conn.Open();
        TryAdd(conn, "Settings", "TlsKeyPath", "TEXT");
        TryAdd(conn, "Settings", "TlsCertPassword", "TEXT");
        TryAdd(conn, "Settings", "SpeculativeNgramMin", "INTEGER NOT NULL DEFAULT 0");
        TryAdd(conn, "LoraAdapters", "Active", "INTEGER NOT NULL DEFAULT 1");
        TryAdd(conn, "ModerationRules", "TenantId", "TEXT NOT NULL DEFAULT 'default'");
    }

    private static void TryAdd(SqliteConnection conn, string table, string column, string typeSql)
    {
        try
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {typeSql}";
            cmd.ExecuteNonQuery();
        }
        catch
        {
            // column already exists or table not created yet
        }
    }
}
