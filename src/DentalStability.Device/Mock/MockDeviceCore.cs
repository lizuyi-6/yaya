using DentalStability.Protocol;

namespace DentalStability.Device.Mock;

/// <summary>
/// Device-side protocol simulator (PRD §20). It behaves like a real handheld device
/// at the APPLICATION PROTOCOL level: handshake, session arm, measurement result
/// generation, record_seq management, history store, SYNC_ACK handling and fault
/// injection. It speaks the same FrameCodec/payload codecs a real device would
/// (SC-07) and stores no patient PII (SC-09).
/// </summary>
public sealed class MockDeviceCore : IDisposable
{
    private readonly MockDeviceConfig _cfg;
    private readonly FrameCodec _codec = new();
    private readonly object _gate = new();
    private readonly List<DeviceRecord> _records = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Random _rng = Random.Shared;
    private ulong _nextSeq;
    private byte[] _armedToken = Array.Empty<byte>();
    private bool _sentUnknownType;
    private bool _disposed;

    public MockDeviceCore(MockDeviceConfig? config = null)
    {
        _cfg = config ?? new MockDeviceConfig();
        _nextSeq = _cfg.InitialRecordSeq;
        PreloadHistory();
    }

    public MockDeviceConfig Config => _cfg;

    public string DeviceUid => _cfg.DeviceUid;

    /// <summary>Raised for every raw outbound frame (device → PC).</summary>
    public event EventHandler<byte[]>? FrameToPc;

    /// <summary>Number of records still not acknowledged by the PC.</summary>
    public int UnsyncedCount
    {
        get { lock (_gate) return _records.Count(r => !r.Synced); }
    }

    /// <summary>Total records stored in the simulated flash.</summary>
    public int StoredCount
    {
        get { lock (_gate) return _records.Count; }
    }

    public IReadOnlyList<DeviceRecord> SnapshotRecords()
    {
        lock (_gate) return _records.ToList();
    }

    private void PreloadHistory()
    {
        for (int i = 0; i < _cfg.InitialUnsyncedHistory; i++)
        {
            var rec = GenerateRecord(Array.Empty<byte>(), DateTimeOffset.UtcNow.AddMinutes(-(_cfg.InitialUnsyncedHistory - i)));
            _records.Add(rec);
        }
    }

    // ---------------------------------------------------------------- PC → device

    /// <summary>Feed a raw transport chunk arriving from the PC.</summary>
    public void Feed(ReadOnlyMemory<byte> chunk)
    {
        ThrowIfDisposed();
        var result = _codec.Feed(chunk.Span);
        foreach (var decoded in result.Frames)
        {
            try
            {
                HandleFrame(decoded.Frame);
            }
            catch (PayloadCodecException ex)
            {
                Send(MessageType.Error, new ErrorPayload(400, $"Payload error: {ex.Message}"));
            }
        }
    }

    private void HandleFrame(Frame frame)
    {
        switch (frame.Type)
        {
            case MessageType.HelloReq:
            {
                var p = (HelloReqPayload)PayloadCodec.Decode(MessageType.HelloReq, frame.Payload.Span)!;
                Send(MessageType.HelloRsp, new HelloRspPayload(ProtocolConstants.CurrentProtocolVersion,
                    (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds(), _cfg.DeviceName), FrameFlags.Response);
                Send(MessageType.DeviceInfo, BuildDeviceInfo());
                Send(MessageType.DeviceStatus, BuildDeviceStatus());
                if (_cfg.SendUnknownMessageTypeOnce && !_sentUnknownType)
                {
                    _sentUnknownType = true;
                    SendRaw((MessageType)0x7F, FrameFlags.None, new byte[] { 0xDE, 0xAD, 0xBE, 0xEF });
                }
                break;
            }

            case MessageType.TimeSync:
            {
                var p = (TimeSyncPayload)PayloadCodec.Decode(MessageType.TimeSync, frame.Payload.Span)!;
                if (p.Direction == TimeSyncDirection.PcToDevice)
                    Send(MessageType.TimeSync, new TimeSyncPayload(TimeSyncDirection.DeviceToPc,
                        _cfg.DeviceTimeValid ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : 1000,
                        _cfg.DeviceTimeValid), FrameFlags.Response);
                break;
            }

            case MessageType.SessionArm:
            {
                var p = (SessionArmPayload)PayloadCodec.Decode(MessageType.SessionArm, frame.Payload.Span)!;
                if (p.SessionToken.Length == 0)
                {
                    Send(MessageType.Error, new ErrorPayload(401, "Empty session token in SESSION_ARM."));
                    break;
                }
                lock (_gate) _armedToken = p.SessionToken.ToArray();
                Send(MessageType.MeasureEvent, new MeasureEventPayload(MeasureEventType.Started, _armedToken, "session armed"));
                _ = RunMeasurementsAsync(_armedToken);
                break;
            }

            case MessageType.SessionClear:
                lock (_gate) _armedToken = Array.Empty<byte>();
                Send(MessageType.MeasureEvent, new MeasureEventPayload(MeasureEventType.Aborted, Array.Empty<byte>(), "session cleared"));
                break;

            case MessageType.HistoryQuery:
            {
                var p = (HistoryQueryPayload)PayloadCodec.Decode(MessageType.HistoryQuery, frame.Payload.Span)!;
                List<DeviceRecord> batch;
                lock (_gate)
                {
                    batch = _records
                        .Where(r => !r.Synced && r.Seq >= p.FromSeq)
                        .OrderBy(r => r.Seq)
                        .Take(Math.Clamp(p.MaxCount, (ushort)1, (ushort)200))
                        .ToList();
                    bool more;
                    lock (_gate)
                    {
                        more = _records.Any(r => !r.Synced && r.Seq > (batch.Count > 0 ? batch[^1].Seq : p.FromSeq));
                    }
                    foreach (var rec in batch)
                    {
                        bool isLast = rec == batch[^1];
                        Send(MessageType.HistoryRecord,
                            new HistoryRecordPayload(rec.ToPayload(), more && isLast),
                            more && isLast ? FrameFlags.MoreChunks : FrameFlags.None);
                    }
                }
                break;
            }

            case MessageType.SyncAck:
            {
                var p = (SyncAckPayload)PayloadCodec.Decode(MessageType.SyncAck, frame.Payload.Span)!;
                if (p.Status != SyncAckStatus.Ok)
                    break; // PC rejected: record stays unsynced
                lock (_gate)
                {
                    if (_rng.NextDouble() < _cfg.DropAckProbability)
                        break; // scenario 11: ACK lost, device will resend
                    var rec = _records.FirstOrDefault(r => r.Seq == p.RecordSeq);
                    if (rec != null) rec.Synced = true;
                }
                break;
            }

            case MessageType.WaveformRequest:
            {
                var p = (WaveformRequestPayload)PayloadCodec.Decode(MessageType.WaveformRequest, frame.Payload.Span)!;
                _ = SendWaveformAsync(p.DeviceUid, p.RecordSeq);
                break;
            }

            default:
                // Unknown / future message type from the PC: reply with a protocol ERROR, never crash.
                Send(MessageType.Error, new ErrorPayload(404, $"Unknown message type 0x{(byte)frame.Type:X2}."));
                break;
        }
    }

    // ---------------------------------------------------------------- measurement

    private async Task RunMeasurementsAsync(byte[] token)
    {
        for (int i = 0; i < _cfg.MeasurementsPerArm; i++)
        {
            if (_disposed) return;
            try { await Task.Delay(_cfg.MeasurementDelay, _cts.Token); }
            catch (OperationCanceledException) { return; }

            var record = GenerateRecord(token, DateTimeOffset.UtcNow);
            lock (_gate) _records.Add(record);

            Send(MessageType.MeasureResult, record.ToPayload(), FrameFlags.None);

            if (_rng.NextDouble() < _cfg.DuplicateSendProbability)
            {
                // Scenario 6: the device resends the same record (e.g. lost ACK at link level).
                try { await Task.Delay(TimeSpan.FromMilliseconds(80), _cts.Token); }
                catch (OperationCanceledException) { return; }
                Send(MessageType.MeasureResult, record.ToPayload(), FrameFlags.Retransmit);
            }

            Send(MessageType.MeasureEvent, new MeasureEventPayload(MeasureEventType.Completed, token, "measurement finished"));
            Send(MessageType.DeviceStatus, BuildDeviceStatus());
        }
    }

    /// <summary>Manually trigger an offline measurement (no session token) — used by the console UI.</summary>
    public void TriggerOfflineMeasurement()
    {
        var record = GenerateRecord(Array.Empty<byte>(), DateTimeOffset.UtcNow);
        lock (_gate) _records.Add(record);
        Send(MessageType.MeasureResult, record.ToPayload());
        Send(MessageType.DeviceStatus, BuildDeviceStatus());
    }

    private DeviceRecord GenerateRecord(byte[] sessionToken, DateTimeOffset measuredAt)
    {
        ulong seq;
        lock (_gate) seq = _nextSeq++;

        double noise() => (_rng.NextDouble() * 2 - 1);

        bool failed = _rng.NextDouble() < _cfg.MeasurementFailureProbability;
        bool lowQuality = !failed && _rng.NextDouble() < _cfg.LowQualityProbability;

        double freq = _cfg.BaseFrequencyHz + noise() * 40;
        double? stability = _cfg.BaseStabilityIndex + noise() * 5;

        var status = failed ? ResultStatus.Failed
            : lowQuality ? ResultStatus.LowQuality
            : ResultStatus.Valid;
        var quality = lowQuality ? QualityGrade.Poor : QualityGrade.Good;
        if (failed) quality = QualityGrade.Unknown;

        return new DeviceRecord
        {
            Seq = seq,
            DeviceUid = _cfg.DeviceUid,
            SessionToken = sessionToken.ToArray(),
            MeasuredAtEpochMs = measuredAt.ToUnixTimeMilliseconds(),
            TimeValid = _cfg.DeviceTimeValid,
            Orientation = MeasurementOrientation.Unspecified,
            FrequencyHz = failed ? 0 : Math.Round(freq, 2),
            StabilityIndex = failed ? null : Math.Round(stability!.Value, 2),
            QualityGrade = quality,
            QualityFlags = lowQuality ? 0x1u : 0u,
            ResultStatus = status,
            FirmwareVersion = _cfg.FirmwareVersion,
            AlgorithmVersion = _cfg.AlgorithmVersion,
            CalibrationVersion = _cfg.CalibrationVersion,
            SampleCount = 4096,
            WaveformChunkCount = 16,
            Waveform = BuildWaveform(),
            Synced = false,
        };
    }

    private static byte[] BuildWaveform()
    {
        // 4096 samples, 16-bit LE, synthetic damped sine — pure test data, not clinical.
        var buf = new byte[4096 * 2];
        for (int i = 0; i < 4096; i++)
        {
            double t = i / 100_000.0;
            double v = Math.Sin(2 * Math.PI * 7830 * t) * Math.Exp(-t * 30) * 12000;
            short s = (short)Math.Clamp((int)v, short.MinValue, short.MaxValue);
            buf[i * 2] = (byte)(s & 0xFF);
            buf[i * 2 + 1] = (byte)((s >> 8) & 0xFF);
        }
        return buf;
    }

    private async Task SendWaveformAsync(string deviceUid, ulong recordSeq)
    {
        const int chunkSize = 512;
        const int totalChunks = 16;
        var waveform = BuildWaveform();
        for (int i = 0; i < totalChunks; i++)
        {
            if (_disposed) return;
            if (_cfg.WaveformTransferAbort && i == totalChunks / 2)
                return; // scenario 19: transfer interrupted without LastChunk
            var samples = waveform.Skip(i * chunkSize).Take(chunkSize).ToArray();
            bool last = i == totalChunks - 1;
            Send(MessageType.WaveformChunk,
                new WaveformChunkPayload(deviceUid, recordSeq, (ushort)i, (ushort)totalChunks, 100_000u, 16, samples),
                last ? FrameFlags.LastChunk : FrameFlags.MoreChunks);
            try { await Task.Delay(TimeSpan.FromMilliseconds(10), _cts.Token); }
            catch (OperationCanceledException) { return; }
        }
    }

    // ---------------------------------------------------------------- status / info

    private DeviceInfoPayload BuildDeviceInfo() => new(
        _cfg.DeviceUid, _cfg.DeviceSn, _cfg.HardwareVersion, _cfg.FirmwareVersion,
        _cfg.AlgorithmVersion, _cfg.CalibrationVersion, ProtocolConstants.CurrentProtocolVersion, 0x1);

    private DeviceStatusPayload BuildDeviceStatus() => new(
        _cfg.BatteryPercent,
        DeviceWorkingState.Idle,
        (uint)UnsyncedCount,
        0,
        _cfg.ReportStorageNearFull ? StorageState.NearFull : StorageState.Ok,
        _cfg.DeviceTimeValid ? DeviceTimeStatus.Valid : DeviceTimeStatus.Invalid);

    // ---------------------------------------------------------------- sending

    private ushort _outSeq = 1;

    private void Send(MessageType type, object payload, FrameFlags flags = FrameFlags.None) =>
        SendRaw(type, flags, PayloadCodec.Encode(type, payload));

    private void SendRaw(MessageType type, FrameFlags flags, byte[] payloadBytes)
    {
        if (_cfg.AppendFutureFields && type is MessageType.MeasureResult or MessageType.HistoryRecord)
        {
            // Scenario 18: future protocol fields — the PC decoder must ignore them.
            var extended = new byte[payloadBytes.Length + 6];
            payloadBytes.CopyTo(extended, 0);
            extended[payloadBytes.Length] = 0x01;
            extended[^2] = 0xAA;
            extended[^1] = 0xBB;
            payloadBytes = extended;
        }

        var frame = new Frame(ProtocolConstants.CurrentProtocolVersion, type, flags, _outSeq++, payloadBytes);
        FrameToPc?.Invoke(this, FrameCodec.Encode(frame));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        _cts.Dispose();
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(MockDeviceCore));
    }
}

/// <summary>
/// A record in the simulated device flash. NOTE: contains NO patient data —
/// only an opaque session token and measurement values (SC-09).
/// </summary>
public sealed class DeviceRecord
{
    public ulong Seq { get; init; }
    public string DeviceUid { get; init; } = string.Empty;
    public byte[] SessionToken { get; init; } = Array.Empty<byte>();
    public long MeasuredAtEpochMs { get; init; }
    public bool TimeValid { get; init; }
    public MeasurementOrientation Orientation { get; init; }
    public double FrequencyHz { get; init; }
    public double? StabilityIndex { get; init; }
    public QualityGrade QualityGrade { get; init; }
    public uint QualityFlags { get; init; }
    public ResultStatus ResultStatus { get; init; }
    public string FirmwareVersion { get; init; } = string.Empty;
    public string AlgorithmVersion { get; init; } = string.Empty;
    public string CalibrationVersion { get; init; } = string.Empty;
    public ushort SampleCount { get; init; }
    public ushort WaveformChunkCount { get; init; }
    public byte[] Waveform { get; init; } = Array.Empty<byte>();
    public bool Synced { get; set; }

    public MeasureResultPayload ToPayload() => new(
        SessionToken, DeviceUid, Seq, MeasuredAtEpochMs, TimeValid, Orientation,
        FrequencyHz, StabilityIndex, QualityGrade, QualityFlags, ResultStatus,
        FirmwareVersion, AlgorithmVersion, CalibrationVersion,
        1, SampleCount, WaveformChunkCount);
}
