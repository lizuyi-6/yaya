using System.Diagnostics;
using DentalStability.Application.Abstractions;
using DentalStability.Domain;
using DentalStability.Infrastructure.Backup;
using DentalStability.Infrastructure.Persistence;
using DentalStability.Infrastructure.Persistence.Repositories;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DentalStability.Sync.Tests;

public class PersistenceTests : IAsyncLifetime
{
    private string _dir = null!;
    private SqliteConnectionFactory _db = null!;
    private ReadingRepository _readings = null!;

    public Task InitializeAsync()
    {
        _dir = Path.Combine(Path.GetTempPath(), "dst-persist-tests", Guid.NewGuid().ToString("N"));
        _db = new SqliteConnectionFactory(_dir);
        _readings = new ReadingRepository(_db);
        return new DatabaseInitializer(_db).MigrateAsync();
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch { }
        return Task.CompletedTask;
    }

    private static MeasurementReading MakeReading(string uid, long seq, long? sessionId = null) => new()
    {
        DeviceUid = uid,
        RecordSeq = seq,
        SessionId = sessionId,
        FrequencyHz = 7830,
        StabilityIndex = 72,
        FirmwareVersion = "0.1.0",
        AlgorithmVersion = "A",
        CalibrationVersion = "C",
        MeasuredAtDevice = DateTime.UtcNow,
        DeviceTimeValid = true,
        ReceivedAtPc = DateTime.UtcNow,
    };

    [Fact]
    public async Task UniqueConstraint_DuplicateInsert_Ignored()
    {
        var first = await _readings.InsertOrIgnoreAsync(MakeReading("uid-1", 100));
        var second = await _readings.InsertOrIgnoreAsync(MakeReading("uid-1", 100));

        Assert.Equal(ReadingInsertOutcome.Inserted, first);
        Assert.Equal(ReadingInsertOutcome.Duplicate, second);
        Assert.Equal(1, await _readings.CountAsync());
    }

    [Fact]
    public async Task UniqueConstraint_AppliesEvenWithDifferentSession()
    {
        await _readings.InsertOrIgnoreAsync(MakeReading("uid-1", 7, sessionId: 1));
        var dup = await _readings.InsertOrIgnoreAsync(MakeReading("uid-1", 7, sessionId: 2));
        Assert.Equal(ReadingInsertOutcome.Duplicate, dup);
        Assert.Equal(1, await _readings.CountAsync());
    }

    [Fact]
    public async Task TransactionRollback_LeavesNoData()
    {
        var factory = new SqliteTransactionFactory(_db);
        await using (var tx = await factory.BeginAsync())
        {
            await _readings.InsertOrIgnoreAsync(MakeReading("uid-rb", 1), tx.Connection);
            await tx.RollbackAsync();
        }
        Assert.Null(await _readings.FindByKeyAsync("uid-rb", 1));
        Assert.Equal(0, await _readings.CountAsync());
    }

    [Fact]
    public async Task TransactionCommit_PersistsData()
    {
        var factory = new SqliteTransactionFactory(_db);
        await using (var tx = await factory.BeginAsync())
        {
            await _readings.InsertOrIgnoreAsync(MakeReading("uid-2", 1), tx.Connection);
            await tx.CommitAsync();
        }
        Assert.Equal(1, await _readings.CountAsync());
    }

    [Fact]
    public async Task RestartPersistence_DataSurvivesReopen()
    {
        await _readings.InsertOrIgnoreAsync(MakeReading("uid-3", 1));
        SqliteConnection.ClearAllPools();

        var reopened = new SqliteConnectionFactory(_dir);
        var readings2 = new ReadingRepository(reopened);
        var found = await readings2.FindByKeyAsync("uid-3", 1);
        Assert.NotNull(found);
        Assert.Equal(7830, found.FrequencyHz);
    }

    [Fact]
    public async Task Migration_IsIdempotent()
    {
        var init = new DatabaseInitializer(_db);
        await init.MigrateAsync(); // second run on the same DB
        await init.MigrateAsync();

        await using var conn = await _db.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT version FROM schema_migrations;";
        var version = Convert.ToInt32(await cmd.ExecuteScalarAsync());
        Assert.Equal(Schema.LatestVersion, version);
    }

    [Fact]
    public async Task Query10000Readings_StaysFast()
    {
        // PRD §21.2: 10000 readings must stay queryable without blocking the UI.
        await using (var tx = await new SqliteTransactionFactory(_db).BeginAsync())
        {
            for (int i = 1; i <= 10_000; i++)
                await _readings.InsertOrIgnoreAsync(MakeReading("uid-bulk", i), tx.Connection);
            await tx.CommitAsync();
        }

        var sw = Stopwatch.StartNew();
        var page = await _readings.GetHistoryAsync(new HistoryFilter(Limit: 500));
        sw.Stop();

        Assert.Equal(500, page.Count);
        Assert.Equal(10_000, await _readings.CountAsync());
        Assert.True(sw.ElapsedMilliseconds < 2000, $"history query took {sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task BackupRestore_Roundtrip()
    {
        await _readings.InsertOrIgnoreAsync(MakeReading("uid-4", 1));
        var backup = new BackupService(_db, new NullAudit(), Path.Combine(_dir, "backups"));

        var backupPath = await backup.CreateBackupAsync();
        Assert.True(await backup.VerifyBackupAsync(backupPath));

        await _readings.InsertOrIgnoreAsync(MakeReading("uid-4", 2)); // extra data after backup
        Assert.Equal(2, await _readings.CountAsync());

        await backup.RestoreAsync(backupPath);
        Assert.Equal(1, await _readings.CountAsync()); // back to pre-backup state
    }

    [Fact]
    public async Task VerifyBackup_RejectsCorruptFile()
    {
        var backup = new BackupService(_db, new NullAudit(), Path.Combine(_dir, "backups"));
        Directory.CreateDirectory(Path.Combine(_dir, "backups"));
        var bad = Path.Combine(_dir, "backups", "bad.db");
        await File.WriteAllTextAsync(bad, "not a sqlite database");
        Assert.False(await backup.VerifyBackupAsync(bad));
    }

    private sealed class NullAudit : IAuditService
    {
        public Task LogAsync(string action, string objectType, string? objectId = null, AuditResult result = AuditResult.Success, string? details = null, CancellationToken ct = default) => Task.CompletedTask;
        public Task<List<AuditLog>> QueryAsync(string? action = null, DateTime? fromUtc = null, int limit = 200, CancellationToken ct = default) => Task.FromResult(new List<AuditLog>());
    }
}
