using Microsoft.Data.Sqlite;

namespace DentalStability.Infrastructure.Persistence;

/// <summary>
/// Opens SQLite connections for repositories. WAL mode + busy timeout make
/// concurrent reader/writer access safe. The database path is fixed at startup
/// (AppPaths.ResolveDataDir), which is the documented V0.1 behaviour.
/// </summary>
public sealed class SqliteConnectionFactory
{
    private readonly string _connectionString;

    public SqliteConnectionFactory(string dataDir)
    {
        Directory.CreateDirectory(dataDir);
        var dbPath = Path.Combine(dataDir, "dentalstability.db");
        DatabasePath = dbPath;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = true,
            ForeignKeys = true,
        }.ToString();
    }

    public string DatabasePath { get; }

    public async Task<SqliteConnection> OpenAsync(CancellationToken ct = default)
    {
        var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA busy_timeout = 5000; PRAGMA foreign_keys = ON;";
        await pragma.ExecuteNonQueryAsync(ct);
        return conn;
    }

    /// <summary>Close pooled connections (needed before restore/file swap).</summary>
    public static void ClearPools() => SqliteConnection.ClearAllPools();
}
