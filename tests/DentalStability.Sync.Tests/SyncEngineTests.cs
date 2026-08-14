using DentalStability.Application.Abstractions;
using DentalStability.Application.Services;
using DentalStability.Device;
using DentalStability.Device.Mock;
using DentalStability.Domain;
using DentalStability.Protocol;
using Xunit;

namespace DentalStability.Sync.Tests;

public class SyncEngineTests : IAsyncLifetime
{
    private readonly SyncTestEnvironment _env = new();

    public Task InitializeAsync() => _env.InitializeAsync();
    public Task DisposeAsync() => _env.DisposeAsync();

    private static MeasureResultPayload MakePayload(string uid, ulong seq, byte[]? token = null) => new(
        token ?? Array.Empty<byte>(), uid, seq, 1_700_000_000_000, true,
        Protocol.MeasurementOrientation.Unspecified, 7830, 72, Protocol.QualityGrade.Good, 0,
        Protocol.ResultStatus.Valid,
        "0.1.0", "A-1", "C-1", 1, 4096, 16);

    [Fact]
    public async Task NormalSync_InsertsAndAcks()
    {
        await _env.ConnectDeviceAsync();
        var session = await _env.CreateSessionAsync();
        var payload = await _env.ArmAndWaitForRecordAsync(session);

        var outcome = await _env.Sync.ProcessMeasureResultAsync(payload, DateTime.UtcNow, _env.Client);

        Assert.Equal(SyncResultKind.Inserted, outcome.Kind);
        Assert.True(outcome.AckSent);
        Assert.Equal(1, await _env.Readings.CountAsync());
        Assert.Equal(0, _env.Core.UnsyncedCount); // device got the ACK
    }

    [Fact]
    public async Task DuplicateDelivery_NoDuplicateInsert_ReAcked()
    {
        await _env.ConnectDeviceAsync();
        var session = await _env.CreateSessionAsync();
        var payload = await _env.ArmAndWaitForRecordAsync(session);

        var first = await _env.Sync.ProcessMeasureResultAsync(payload, DateTime.UtcNow, _env.Client);
        var second = await _env.Sync.ProcessMeasureResultAsync(payload, DateTime.UtcNow, _env.Client);

        Assert.Equal(SyncResultKind.Inserted, first.Kind);
        Assert.Equal(SyncResultKind.Duplicate, second.Kind);
        Assert.True(second.AckSent); // re-ACK on duplicate (PRD §12)
        Assert.Equal(1, await _env.Readings.CountAsync());
    }

    [Fact]
    public async Task CommitThenDisconnectBeforeAck_ResendIsIdempotent_ReAcked()
    {
        // SC-05 / AC-03: DB COMMIT succeeds → ACK send fails → device resends →
        // duplicate detected → no duplicate row → ACK succeeds.
        await _env.ConnectDeviceAsync();
        var session = await _env.CreateSessionAsync();
        var payload = await _env.ArmAndWaitForRecordAsync(session);

        _env.Transport.FailNextAckSend(); // link drops right when the ACK is written
        var first = await _env.Sync.ProcessMeasureResultAsync(payload, DateTime.UtcNow, _env.Client);

        Assert.Equal(SyncResultKind.Inserted, first.Kind);
        Assert.False(first.AckSent);                       // ACK never reached the device
        Assert.Equal(1, await _env.Readings.CountAsync()); // but the row IS durable
        Assert.Equal(1, _env.Core.UnsyncedCount);          // device still considers it unsynced

        // Device resends the same record (at-least-once delivery).
        var second = await _env.Sync.ProcessMeasureResultAsync(payload, DateTime.UtcNow, _env.Client);

        Assert.Equal(SyncResultKind.Duplicate, second.Kind);
        Assert.True(second.AckSent);
        Assert.Equal(1, await _env.Readings.CountAsync()); // no duplicate row
        Assert.Equal(0, _env.Core.UnsyncedCount);          // device finally acked
    }

    [Fact]
    public async Task StorageFailure_NoAckSent()
    {
        // AC-04: database write failure must NOT produce a SYNC_ACK.
        await _env.ConnectDeviceAsync();
        var session = await _env.CreateSessionAsync();
        var payload = await _env.ArmAndWaitForRecordAsync(session);

        var failing = new ThrowingReadingRepository(_env.Readings);
        var failingSync = new SyncService(_env.Tx, failing, _env.Sessions, _env.SessionService,
            _env.SyncStates, _env.Audit, new SystemClock());

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            failingSync.ProcessMeasureResultAsync(payload, DateTime.UtcNow, _env.Client));

        Assert.Equal(1, _env.Core.UnsyncedCount); // device never received an ACK
        Assert.Equal(0, await _env.Readings.CountAsync());
    }

    [Fact]
    public async Task OfflineRecord_NoToken_BecomesPending_ThenAssignable()
    {
        await _env.ConnectDeviceAsync();
        var payload = MakePayload(_env.Core.DeviceUid, 500, token: null);

        var outcome = await _env.Sync.ProcessMeasureResultAsync(payload, DateTime.UtcNow, _env.Client);
        Assert.Equal(SyncResultKind.Inserted, outcome.Kind);

        var pending = await _env.Sync.GetPendingAsync();
        var reading = Assert.Single(pending);
        Assert.True(reading.IsOffline);

        var assigned = await _env.Sync.AssignPendingAsync(reading.Id, _env.SiteId, 1);
        Assert.Equal(_env.SiteId, (await _env.Sessions.GetByIdAsync(assigned.SessionId!.Value))!.SiteId);
        Assert.Empty(await _env.Sync.GetPendingAsync());
    }

    [Fact]
    public async Task InvalidPayload_Rejected_NoRow_RejectAck()
    {
        await _env.ConnectDeviceAsync();
        var bad = MakePayload(_env.Core.DeviceUid, 501) with { FirmwareVersion = "" };

        var outcome = await _env.Sync.ProcessMeasureResultAsync(bad, DateTime.UtcNow, _env.Client);

        Assert.Equal(SyncResultKind.Rejected, outcome.Kind);
        Assert.Equal(0, await _env.Readings.CountAsync());
    }

    [Fact]
    public async Task DeviceTimeInvalid_StoredWithFlag()
    {
        await _env.ConnectDeviceAsync();
        var payload = MakePayload(_env.Core.DeviceUid, 502) with { DeviceTimeValid = false };

        var outcome = await _env.Sync.ProcessMeasureResultAsync(payload, DateTime.UtcNow, _env.Client);
        var reading = await _env.Readings.GetByIdAsync(outcome.ReadingId!.Value);

        Assert.False(reading!.DeviceTimeValid);
        Assert.Equal(reading.ReceivedAtPc, reading.EffectiveTime);
    }

    private sealed class ThrowingReadingRepository : IReadingRepository
    {
        private readonly IReadingRepository _inner;
        public ThrowingReadingRepository(IReadingRepository inner) => _inner = inner;

        public Task<MeasurementReading?> GetByIdAsync(long id, CancellationToken ct = default) => _inner.GetByIdAsync(id, ct);
        public Task<MeasurementReading?> FindByKeyAsync(string deviceUid, long recordSeq, System.Data.Common.DbConnection? conn = null, CancellationToken ct = default) => _inner.FindByKeyAsync(deviceUid, recordSeq, conn, ct);
        public Task<ReadingInsertOutcome> InsertOrIgnoreAsync(MeasurementReading reading, System.Data.Common.DbConnection? conn = null, CancellationToken ct = default) =>
            throw new InvalidOperationException("Simulated storage failure.");
        public Task UpdateAsync(MeasurementReading reading, CancellationToken ct = default) => _inner.UpdateAsync(reading, ct);
        public Task<List<MeasurementReading>> GetBySessionAsync(long sessionId, CancellationToken ct = default) => _inner.GetBySessionAsync(sessionId, ct);
        public Task<List<MeasurementReading>> GetPendingAsync(CancellationToken ct = default) => _inner.GetPendingAsync(ct);
        public Task<List<MeasurementReading>> GetBySiteAsync(long siteId, CancellationToken ct = default) => _inner.GetBySiteAsync(siteId, ct);
        public Task<List<MeasurementReading>> GetHistoryAsync(HistoryFilter filter, CancellationToken ct = default) => _inner.GetHistoryAsync(filter, ct);
        public Task<int> CountAsync(CancellationToken ct = default) => _inner.CountAsync(ct);
        public Task<List<MeasurementReading>> GetAllAsync(CancellationToken ct = default) => _inner.GetAllAsync(ct);
    }
}
