using Microsoft.Data.Sqlite;

namespace DentalStability.Infrastructure.Persistence;

/// <summary>
/// Applies versioned migrations idempotently and is safe to call on every startup
/// and from tests against fresh or existing databases.
/// </summary>
public sealed class DatabaseInitializer
{
    private readonly SqliteConnectionFactory _factory;

    public DatabaseInitializer(SqliteConnectionFactory factory) => _factory = factory;

    public async Task MigrateAsync(CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "CREATE TABLE IF NOT EXISTS schema_migrations (version INTEGER NOT NULL PRIMARY KEY, applied_at TEXT NOT NULL);";
        await cmd.ExecuteNonQueryAsync(ct);

        var applied = new HashSet<int>();
        await using (var q = conn.CreateCommand())
        {
            q.CommandText = "SELECT version FROM schema_migrations;";
            await using var reader = await q.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                applied.Add(reader.GetInt32(0));
        }

        foreach (var (version, sql) in Schema.Migrations.OrderBy(kv => kv.Key))
        {
            if (applied.Contains(version)) continue;

            await using var tx = await conn.BeginTransactionAsync(ct);
            await using (var m = conn.CreateCommand())
            {
                m.Transaction = (SqliteTransaction)tx;
                m.CommandText = sql;
                await m.ExecuteNonQueryAsync(ct);
            }
            await using (var rec = conn.CreateCommand())
            {
                rec.Transaction = (SqliteTransaction)tx;
                rec.CommandText = "INSERT INTO schema_migrations (version, applied_at) VALUES ($v, $t);";
                rec.Parameters.AddWithValue("$v", version);
                rec.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("o"));
                await rec.ExecuteNonQueryAsync(ct);
            }
            await tx.CommitAsync(ct);
        }
    }
}
