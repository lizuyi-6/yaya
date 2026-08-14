using DentalStability.Application.Abstractions;
using DentalStability.Domain;
using DentalStability.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace DentalStability.Infrastructure.Backup;

/// <summary>
/// SQLite backup / restore with verification (PRD §18 P0).
/// Backups use the SQLite online backup API so they are consistent even while the
/// app is running; restore verifies the backup first and re-verifies after copying.
/// </summary>
public sealed class BackupService : IBackupService
{
    private readonly SqliteConnectionFactory _factory;
    private readonly IAuditService _audit;
    private readonly string _backupDir;

    public BackupService(SqliteConnectionFactory factory, IAuditService audit, string backupDir)
    {
        _factory = factory;
        _audit = audit;
        _backupDir = backupDir;
    }

    public async Task<string> CreateBackupAsync(CancellationToken ct = default)
    {
        Directory.CreateDirectory(_backupDir);
        string target = Path.Combine(_backupDir, $"dentalstability_{DateTime.Now:yyyyMMdd_HHmmss}.db");

        await using var source = await _factory.OpenAsync(ct);
        await using (var dest = new SqliteConnection($"Data Source={target}"))
        {
            await dest.OpenAsync(ct);
            source.BackupDatabase(dest);
        }

        bool ok = await VerifyBackupAsync(target, ct);
        if (!ok)
            throw new InvalidOperationException("Backup verification failed — the backup file is not usable.");

        await _audit.LogAsync("backup", "database", target, AuditResult.Success, null, ct);
        return target;
    }

    public async Task<bool> VerifyBackupAsync(string path, CancellationToken ct = default)
    {
        if (!File.Exists(path)) return false;
        try
        {
            await using var conn = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadOnly,
            }.ToString());
            await conn.OpenAsync(ct);

            await using var check = conn.CreateCommand();
            check.CommandText = "PRAGMA integrity_check;";
            var result = (string?)await check.ExecuteScalarAsync(ct);
            if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase)) return false;

            await using var tables = conn.CreateCommand();
            tables.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='measurement_readings';";
            return Convert.ToInt32(await tables.ExecuteScalarAsync(ct)) == 1;
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    public async Task RestoreAsync(string path, CancellationToken ct = default)
    {
        if (!await VerifyBackupAsync(path, ct))
            throw new InvalidOperationException("The selected backup file is not a valid database.");

        // Safety: create a rollback copy of the current database first.
        Directory.CreateDirectory(_backupDir);
        string preRestore = Path.Combine(_backupDir, $"pre_restore_{DateTime.Now:yyyyMMdd_HHmmss}.db");
        if (File.Exists(_factory.DatabasePath))
            File.Copy(_factory.DatabasePath, preRestore, overwrite: true);

        SqliteConnection.ClearAllPools();
        File.Copy(path, _factory.DatabasePath, overwrite: true);

        // Re-verify the live database after the swap.
        await using var conn = await _factory.OpenAsync(ct);
        await using var check = conn.CreateCommand();
        check.CommandText = "PRAGMA integrity_check;";
        var result = (string?)await check.ExecuteScalarAsync(ct);
        if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Restore failed integrity check; the previous database was kept at " + preRestore);

        await _audit.LogAsync("restore", "database", path, AuditResult.Success, $"pre_restore={preRestore}", ct);
    }
}
