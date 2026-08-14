namespace DentalStability.Protocol;

/// <summary>PC → device handshake request.</summary>
public sealed record HelloReqPayload(ushort PcProtocolVersion, uint PcEpochSeconds, string ClientName);

/// <summary>Device → PC handshake response.</summary>
public sealed record HelloRspPayload(byte DeviceProtocolVersion, uint DeviceEpochSeconds, string DeviceName);

/// <summary>
/// Device identity and version context (PRD §08.2). Version fields are PROVISIONAL
/// strings until firmware defines their format.
/// </summary>
public sealed record DeviceInfoPayload(
    string DeviceUid,
    string DeviceSn,
    string HardwareVersion,
    string FirmwareVersion,
    string AlgorithmVersion,
    string CalibrationVersion,
    byte ProtocolVersion,
    uint CapabilityFlags);

/// <summary>Device status snapshot (PRD §08.3).</summary>
public sealed record DeviceStatusPayload(
    byte BatteryPercent,
    DeviceWorkingState WorkingState,
    uint UnsyncedRecordCount,
    ushort CurrentError,
    StorageState Storage,
    DeviceTimeStatus TimeStatus);

/// <summary>
/// TIME_SYNC message (PRD §13). PC → device carries PC time;
/// device → PC carries device time and whether it is trustworthy.
/// </summary>
public sealed record TimeSyncPayload(TimeSyncDirection Direction, long EpochMs, bool TimeValid);

/// <summary>PC arms a session on the device. Only the opaque token is sent — never patient PII.</summary>
public sealed record SessionArmPayload(byte[] SessionToken, byte Flags);

/// <summary>PC clears the armed session on the device.</summary>
public sealed record SessionClearPayload(byte[] SessionToken);

/// <summary>Measurement lifecycle event pushed by the device (started / completed / failed ...).</summary>
public sealed record MeasureEventPayload(MeasureEventType EventType, byte[] SessionToken, string Details);

/// <summary>
/// A single clinical measurement result produced by the device.
/// Byte-level field order is PROVISIONAL (docs/PROTOCOL-V0.1.md); the decoder is
/// forward-compatible: unknown trailing fields are ignored.
/// </summary>
public sealed record MeasureResultPayload(
    byte[] SessionToken,
    string DeviceUid,
    ulong RecordSeq,
    long MeasuredAtEpochMs,
    bool DeviceTimeValid,
    MeasurementOrientation Orientation,
    double FrequencyHz,
    double? StabilityIndex,
    QualityGrade QualityGrade,
    uint QualityFlags,
    ResultStatus ResultStatus,
    string FirmwareVersion,
    string AlgorithmVersion,
    string CalibrationVersion,
    ushort ProbeProfileId,
    ushort SampleCount,
    ushort WaveformChunkCount);

/// <summary>PC requests device history records starting at a record_seq (inclusive).</summary>
public sealed record HistoryQueryPayload(ulong FromSeq, ushort MaxCount, byte Flags);

/// <summary>Device sends one history record; MoreRecordsFollow drives batch continuation.</summary>
public sealed record HistoryRecordPayload(MeasureResultPayload Record, bool MoreRecordsFollow);

/// <summary>PC acknowledges durable storage of a record (sent only AFTER DB COMMIT).</summary>
public sealed record SyncAckPayload(string DeviceUid, ulong RecordSeq, SyncAckStatus Status);

/// <summary>Protocol-level error response.</summary>
public sealed record ErrorPayload(ushort ErrorCode, string Message);

/// <summary>P1: request the raw waveform of a stored record (research mode).</summary>
public sealed record WaveformRequestPayload(string DeviceUid, ulong RecordSeq);

/// <summary>P1: one chunk of a raw waveform transfer.</summary>
public sealed record WaveformChunkPayload(
    string DeviceUid,
    ulong RecordSeq,
    ushort ChunkIndex,
    ushort TotalChunks,
    uint SampleRateHz,
    ushort BitDepth,
    byte[] Samples);
