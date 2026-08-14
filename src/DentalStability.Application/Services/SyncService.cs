using DentalStability.Application.Abstractions;
using DentalStability.Device;
using DentalStability.Domain;
using DentalStability.Protocol;

namespace DentalStability.Application.Services;

public enum SyncResultKind
{
    /// <summary>New record durably inserted and ACKed.</summary>
    Inserted = 0,
    /// <summary>Record with the same (device_uid, record_seq) already exists; re-ACKed.</summary>
    Duplicate = 1,
    /// <summary>Record rejected by validation; rejected-ACK sent if possible.</summary>
    Rejected = 2,
}

public sealed record SyncOutcome(
    RecordKey Key,
    SyncResultKind Kind,
    long? ReadingId = null,
    string? Reason = null,
    bool AckSent = false);

public sealed record SyncProgress(string DeviceUid, int Completed, int? Total);

public sealed record SyncSummary(string DeviceUid, int Inserted, int Duplicates, int Rejected, int AckFailures);

public sealed record TrendPoint(
    long ReadingId,
    DateTime TimeUtc,
    bool TimeFromDevice,
    double FrequencyHz,
    double? StabilityIndex,
    Domain.MeasurementOrientation Orientation,
    Domain.QualityGrade Quality,
    string DeviceUid,
    string FirmwareVersion,
    string AlgorithmVersion,
    string CalibrationVersion);

public interface ISyncService
{
    Task<SyncOutcome> ProcessMeasureResultAsync(MeasureResultPayload payload, DateTime receivedAtUtc,
        DeviceClient client, CancellationToken ct = default);
    Task<SyncOutcome> ProcessHistoryRecordAsync(HistoryRecordPayload payload, DateTime receivedAtUtc,
        DeviceClient client, CancellationToken ct = default);
    Task<SyncSummary> SyncHistoryAsync(DeviceClient client, int? expectedTotal = null,
        IProgress<SyncProgress>? progress = null, CancellationToken ct = default);
    Task<MeasurementReading> AssignPendingAsync(long readingId, long siteId, long operatorId, CancellationToken ct = default);
    Task VoidReadingAsync(long readingId, string reason, CancellationToken ct = default);
    Task<List<MeasurementReading>> GetPendingAsync(CancellationToken ct = default);
    Task<List<MeasurementReading>> GetReadingsBySessionAsync(long sessionId, CancellationToken ct = default);
    Task<List<MeasurementReading>> GetHistoryAsync(HistoryFilter filter, CancellationToken ct = default);
    Task<List<TrendPoint>> GetTrendAsync(long siteId, CancellationToken ct = default);
}

/// <summary>
/// Sync engine implementing at-least-once delivery + idempotent consumption
/// (PRD §12). Invariant: the SYNC_ACK is sent ONLY AFTER the database transaction
/// has committed. A duplicate delivery is detected via UNIQUE(device_uid, record_seq),
/// never re-inserted, and re-ACKed.
/// </summary>
public sealed class SyncService : ISyncService
{
    private const ushort HistoryBatchSize = 50;
    private static readonly TimeSpan BatchTimeout = TimeSpan.FromSeconds(3);

    private readonly ITransactionFactory _txFactory;
    private readonly IReadingRepository _readings;
    private readonly ISessionRepository _sessions;
    private readonly ISessionService _sessionService;
    private readonly IDeviceSyncStateRepository _syncStates;
    private readonly IAuditService _audit;
    private readonly IClock _clock;

    public SyncService(
        ITransactionFactory txFactory,
        IReadingRepository readings,
        ISessionRepository sessions,
        ISessionService sessionService,
        IDeviceSyncStateRepository syncStates,
        IAuditService audit,
        IClock clock)
    {
        _txFactory = txFactory;
        _readings = readings;
        _sessions = sessions;
        _sessionService = sessionService;
        _syncStates = syncStates;
        _audit = audit;
        _clock = clock;
    }

    public Task<SyncOutcome> ProcessMeasureResultAsync(MeasureResultPayload payload, DateTime receivedAtUtc,
        DeviceClient client, CancellationToken ct = default) =>
        ProcessAsync(payload, receivedAtUtc, client, ct);

    public Task<SyncOutcome> ProcessHistoryRecordAsync(HistoryRecordPayload payload, DateTime receivedAtUtc,
        DeviceClient client, CancellationToken ct = default) =>
        ProcessAsync(payload.Record, receivedAtUtc, client, ct);

    private async Task<SyncOutcome> ProcessAsync(MeasureResultPayload p, DateTime receivedAtUtc,
        DeviceClient client, CancellationToken ct)
    {
        var key = new RecordKey(p.DeviceUid, (long)p.RecordSeq);

        // 1. Validate before touching the database.
        var error = Validate(p);
        if (error is not null)
        {
            bool rejectedAckSent = await TrySendAckAsync(client, p.DeviceUid, p.RecordSeq, SyncAckStatus.InvalidPayload, ct);
            return new SyncOutcome(key, SyncResultKind.Rejected, Reason: error, AckSent: rejectedAckSent);
        }

        // 2. Resolve the session from the opaque token (empty token → offline / pending).
        var reading = MapToReading(p, receivedAtUtc);
        if (p.SessionToken.Length > 0)
            reading.SessionId = await ResolveSessionAsync(p.SessionToken, ct);

        // 3. One transaction: duplicate detection + insert. COMMIT before anything else.
        ReadingInsertOutcome insertOutcome;
        await using (var tx = await _txFactory.BeginAsync(ct))
        {
            var existing = await _readings.FindByKeyAsync(p.DeviceUid, (long)p.RecordSeq, tx.Connection, ct);
            if (existing is not null)
            {
                insertOutcome = ReadingInsertOutcome.Duplicate;
                reading.Id = existing.Id;
            }
            else
            {
                insertOutcome = await _readings.InsertOrIgnoreAsync(reading, tx.Connection, ct);
            }
            await tx.CommitAsync(ct);
        }

        // 4. Only now — after COMMIT — send the SYNC_ACK.
        bool ackSent = await TrySendAckAsync(client, p.DeviceUid, p.RecordSeq, SyncAckStatus.Ok, ct);

        if (insertOutcome == ReadingInsertOutcome.Inserted)
        {
            await _audit.LogAsync("measurement_save", "measurement_reading", reading.Id.ToString(),
                AuditResult.Success,
                $"key={key} session={(reading.SessionId?.ToString() ?? "pending")} status={reading.ResultStatus}", ct);
            return new SyncOutcome(key, SyncResultKind.Inserted, reading.Id, AckSent: ackSent);
        }

        return new SyncOutcome(key, SyncResultKind.Duplicate, reading.Id,
            Reason: "Already present — no duplicate insert (PRD §12).", AckSent: ackSent);
    }

    private static string? Validate(MeasureResultPayload p)
    {
        if (string.IsNullOrEmpty(p.DeviceUid) || p.DeviceUid.Length != ProtocolConstants.DeviceUidLength * 2)
            return "Device UID is not 32 hex chars.";
        if (p.RecordSeq == 0)
            return "record_seq must be >= 1.";
        if (double.IsNaN(p.FrequencyHz) || double.IsInfinity(p.FrequencyHz) || p.FrequencyHz < 0)
            return "frequency_hz is not a valid non-negative number.";
        if (p.StabilityIndex is { } si && (double.IsNaN(si) || double.IsInfinity(si)))
            return "stability_index is not a finite number.";
        if (string.IsNullOrEmpty(p.FirmwareVersion) || string.IsNullOrEmpty(p.AlgorithmVersion) || string.IsNullOrEmpty(p.CalibrationVersion))
            return "Version context (firmware/algorithm/calibration) is missing.";
        if (p.DeviceTimeValid && p.MeasuredAtEpochMs <= 0)
            return "Device claims valid time but measured_at is non-positive.";
        if (!Enum.IsDefined(p.ResultStatus))
            return $"Unknown result_status {(byte)p.ResultStatus}.";
        return null;
    }

    private MeasurementReading MapToReading(MeasureResultPayload p, DateTime receivedAtUtc)
    {
        DateTime measuredAt;
        try
        {
            measuredAt = DateTimeOffset.FromUnixTimeMilliseconds(p.MeasuredAtEpochMs).UtcDateTime;
        }
        catch (ArgumentOutOfRangeException)
        {
            measuredAt = receivedAtUtc; // never throw on bogus device time — keep it flagged invalid
        }

        return new MeasurementReading
        {
            DeviceUid = p.DeviceUid,
            RecordSeq = (long)p.RecordSeq,
            Orientation = MapOrientation(p.Orientation),
            FrequencyHz = p.FrequencyHz,
            StabilityIndex = p.StabilityIndex,
            QualityGrade = MapQuality(p.QualityGrade),
            QualityFlags = p.QualityFlags,
            ResultStatus = MapResultStatus(p.ResultStatus),
            MeasuredAtDevice = measuredAt,
            DeviceTimeValid = p.DeviceTimeValid,
            ReceivedAtPc = receivedAtUtc,
            FirmwareVersion = p.FirmwareVersion,
            AlgorithmVersion = p.AlgorithmVersion,
            CalibrationVersion = p.CalibrationVersion,
            ProbeProfileId = p.ProbeProfileId == 0 ? null : p.ProbeProfileId,
            SampleCount = p.SampleCount == 0 ? null : p.SampleCount,
        };
    }

    private async Task<long?> ResolveSessionAsync(byte[] token, CancellationToken ct)
    {
        var hex = Convert.ToHexString(token).ToLowerInvariant();
        var session = await _sessions.FindByTokenAsync(hex, ct);
        return session?.Id;
    }

    private async Task<bool> TrySendAckAsync(DeviceClient client, string deviceUid, ulong recordSeq,
        SyncAckStatus status, CancellationToken ct)
    {
        try
        {
            await client.SendAsync(MessageType.SyncAck,
                new SyncAckPayload(deviceUid, recordSeq, status), FrameFlags.Response, ct);
            return true;
        }
        catch (TransportDisconnectedException)
        {
            // Link dropped after commit, before ACK: the device will resend and we
            // will detect the duplicate and re-ACK (PRD §12 / AC-03).
            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    // ---------------------------------------------------------------- history sync

    public async Task<SyncSummary> SyncHistoryAsync(DeviceClient client, int? expectedTotal = null,
        IProgress<SyncProgress>? progress = null, CancellationToken ct = default)
    {
        if (client.State is not (DeviceClientState.Ready or DeviceClientState.Measuring))
            throw new InvalidOperationException("Device is not connected.");

        ulong fromSeq = 1;
        var state = await _syncStates.GetAsync(ClientUid(client), ct);
        if (state?.LastSyncedSeq is { } last)
            fromSeq = (ulong)Math.Max(0, last + 1);

        var summary = new SyncSummary(ClientUid(client), 0, 0, 0, 0);
        int completed = 0;
        ulong? firstUnackedSeq = null;

        while (!ct.IsCancellationRequested)
        {
            var batch = await RequestHistoryBatchAsync(client, fromSeq, HistoryBatchSize, ct);
            if (batch.Count == 0) break;

            foreach (var record in batch)
            {
                ct.ThrowIfCancellationRequested();
                var outcome = await ProcessHistoryRecordAsync(record, _clock.UtcNow, client, ct);
                summary = outcome.Kind switch
                {
                    SyncResultKind.Inserted => summary with { Inserted = summary.Inserted + 1 },
                    SyncResultKind.Duplicate => summary with { Duplicates = summary.Duplicates + 1 },
                    _ => summary with { Rejected = summary.Rejected + 1 },
                };
                if (!outcome.AckSent)
                {
                    summary = summary with { AckFailures = summary.AckFailures + 1 };
                    // The cursor must not pass over a record the device never got
                    // an ACK for — it stays unsynced and will be re-sent.
                    firstUnackedSeq ??= (ulong)record.Record.RecordSeq;
                }
                fromSeq = Math.Max(fromSeq, (ulong)record.Record.RecordSeq + 1);
                completed++;
                progress?.Report(new SyncProgress(ClientUid(client), completed, expectedTotal));
            }

            bool more = batch[^1].MoreRecordsFollow;
            if (!more) break;
        }

        // Persist the sync cursor: back off to the first un-ACKed record so a later
        // re-sync re-fetches everything the device still considers unsynced.
        var syncState = await _syncStates.GetAsync(ClientUid(client), ct) ?? new DeviceSyncState { DeviceUid = ClientUid(client) };
        syncState.LastSyncedSeq = firstUnackedSeq.HasValue
            ? (long)firstUnackedSeq.Value - 1
            : (long)fromSeq - 1;
        syncState.LastSyncAt = _clock.UtcNow;
        syncState.UpdatedAt = _clock.UtcNow;
        await _syncStates.UpsertAsync(syncState, ct);

        return summary;
    }

    private static string ClientUid(DeviceClient client) =>
        // The device UID is learned from DEVICE_INFO; DeviceService always waits for
        // DEVICE_INFO before starting a history sync.
        client.DeviceUid ?? throw new InvalidOperationException("Device UID not received yet (DEVICE_INFO missing).");

    private async Task<List<HistoryRecordPayload>> RequestHistoryBatchAsync(
        DeviceClient client, ulong fromSeq, ushort count, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<List<HistoryRecordPayload>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var list = new List<HistoryRecordPayload>();
        var expectedUid = client.DeviceUid;

        EventHandler<DeviceMessageReceivedEventArgs> handler = (_, e) =>
        {
            if (e.Message.Type == MessageType.HistoryRecord &&
                e.Message.Payload is HistoryRecordPayload hr &&
                (expectedUid is null || hr.Record.DeviceUid == expectedUid))
            {
                lock (list)
                {
                    list.Add(hr);
                    if (!hr.MoreRecordsFollow) tcs.TrySetResult(list);
                }
            }
        };

        client.MessageReceived += handler;
        try
        {
            await client.SendAsync(MessageType.HistoryQuery,
                new HistoryQueryPayload(fromSeq, count, 0), FrameFlags.Request, ct);
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(BatchTimeout);
            try
            {
                return await tcs.Task.WaitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException)
            {
                // Timeout: device stopped sending (or chunks were lost). Return what we
                // have — un-ACKed records stay unsynced on the device and come again.
                lock (list) return list.ToList();
            }
        }
        finally
        {
            client.MessageReceived -= handler;
        }
    }

    // ---------------------------------------------------------------- assignment / voiding

    public async Task<MeasurementReading> AssignPendingAsync(long readingId, long siteId, long operatorId, CancellationToken ct = default)
    {
        var reading = await _readings.GetByIdAsync(readingId, ct)
            ?? throw new InvalidOperationException("Reading not found.");
        if (reading.SessionId is not null)
            throw new InvalidOperationException("Reading is already assigned to a session.");

        var session = await _sessionService.CreateSessionAsync(siteId, operatorId, reading.DeviceUid,
            MeasurementLevel.Implant, ct);
        reading.SessionId = session.Id;
        await _readings.UpdateAsync(reading, ct);

        await _audit.LogAsync("measurement_assign", "measurement_reading", readingId.ToString(),
            AuditResult.Success, $"site={siteId} session={session.Id}", ct);
        return reading;
    }

    public async Task VoidReadingAsync(long readingId, string reason, CancellationToken ct = default)
    {
        var reading = await _readings.GetByIdAsync(readingId, ct)
            ?? throw new InvalidOperationException("Reading not found.");
        reading.Void(_clock.UtcNow, reason);
        await _readings.UpdateAsync(reading, ct);
        await _audit.LogAsync("measurement_void", "measurement_reading", readingId.ToString(),
            AuditResult.Success, reason, ct);
    }

    public Task<List<MeasurementReading>> GetPendingAsync(CancellationToken ct = default) =>
        _readings.GetPendingAsync(ct);

    public Task<List<MeasurementReading>> GetReadingsBySessionAsync(long sessionId, CancellationToken ct = default) =>
        _readings.GetBySessionAsync(sessionId, ct);

    public Task<List<MeasurementReading>> GetHistoryAsync(HistoryFilter filter, CancellationToken ct = default) =>
        _readings.GetHistoryAsync(filter, ct);

    public async Task<List<TrendPoint>> GetTrendAsync(long siteId, CancellationToken ct = default)
    {
        var readings = await _readings.GetBySiteAsync(siteId, ct);
        return readings
            .Where(r => !r.IsVoided && r.ResultStatus == Domain.ResultStatus.Valid)
            .Select(r => new TrendPoint(r.Id, r.EffectiveTime, r.DeviceTimeValid, r.FrequencyHz,
                r.StabilityIndex, r.Orientation, r.QualityGrade, r.DeviceUid,
                r.FirmwareVersion, r.AlgorithmVersion, r.CalibrationVersion))
            .OrderBy(t => t.TimeUtc)
            .ToList();
    }

    // ---------------------------------------------------------------- enum mapping

    private static Domain.MeasurementOrientation MapOrientation(Protocol.MeasurementOrientation o) => o switch
    {
        Protocol.MeasurementOrientation.BuccalLingual => Domain.MeasurementOrientation.BuccalLingual,
        Protocol.MeasurementOrientation.MesialDistal => Domain.MeasurementOrientation.MesialDistal,
        _ => Domain.MeasurementOrientation.Unspecified,
    };

    private static Domain.QualityGrade MapQuality(Protocol.QualityGrade q) => q switch
    {
        Protocol.QualityGrade.Poor => Domain.QualityGrade.Poor,
        Protocol.QualityGrade.Fair => Domain.QualityGrade.Fair,
        Protocol.QualityGrade.Good => Domain.QualityGrade.Good,
        _ => Domain.QualityGrade.Unknown,
    };

    private static Domain.ResultStatus MapResultStatus(Protocol.ResultStatus s) => s switch
    {
        Protocol.ResultStatus.Failed => Domain.ResultStatus.Failed,
        Protocol.ResultStatus.LowQuality => Domain.ResultStatus.LowQuality,
        Protocol.ResultStatus.Aborted => Domain.ResultStatus.Aborted,
        Protocol.ResultStatus.InvalidTime => Domain.ResultStatus.InvalidTime,
        _ => Domain.ResultStatus.Valid,
    };
}
