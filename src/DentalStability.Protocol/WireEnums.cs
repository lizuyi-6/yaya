namespace DentalStability.Protocol;

/// <summary>Application-layer message types (P0 set from PRD §10.2, P1 set appended).</summary>
public enum MessageType : byte
{
    HelloReq = 0x01,
    HelloRsp = 0x02,
    DeviceInfo = 0x03,
    DeviceStatus = 0x04,
    TimeSync = 0x05,
    SessionArm = 0x06,
    SessionClear = 0x07,
    MeasureEvent = 0x08,
    MeasureResult = 0x09,
    HistoryQuery = 0x0A,
    HistoryRecord = 0x0B,
    SyncAck = 0x0C,
    Error = 0x0D,

    // P1 messages
    WaveformRequest = 0x0E,
    WaveformChunk = 0x0F,
    DiagnosticInfo = 0x10,
    ConfigGet = 0x11,
}

[Flags]
public enum FrameFlags : byte
{
    None = 0x00,
    /// <summary>Sender expects a response frame.</summary>
    Request = 0x01,
    /// <summary>This frame is a response to a previous frame.</summary>
    Response = 0x02,
    /// <summary>More chunks of the same logical transfer follow (waveform / history batch).</summary>
    MoreChunks = 0x04,
    /// <summary>Last chunk of a logical transfer.</summary>
    LastChunk = 0x08,
    /// <summary>Frame is a retransmission of a previously sent frame.</summary>
    Retransmit = 0x10,
}

/// <summary>Wire encoding of the device working state (PROVISIONAL).</summary>
public enum DeviceWorkingState : byte
{
    Idle = 0,
    Measuring = 1,
    Processing = 2,
    Error = 3,
    Charging = 4,
}

/// <summary>Wire encoding of the device storage state (PROVISIONAL).</summary>
public enum StorageState : byte
{
    Ok = 0,
    NearFull = 1,
    Full = 2,
    Error = 3,
}

/// <summary>Wire encoding of device time validity (PROVISIONAL).</summary>
public enum DeviceTimeStatus : byte
{
    Valid = 0,
    Invalid = 1,
    Unknown = 2,
}

public enum TimeSyncDirection : byte
{
    /// <summary>PC to device: carries PC time.</summary>
    PcToDevice = 0,
    /// <summary>Device to PC: carries device time.</summary>
    DeviceToPc = 1,
}

public enum MeasureEventType : byte
{
    Started = 1,
    SampleCompleted = 2,
    Completed = 3,
    Failed = 4,
    Aborted = 5,
}

/// <summary>Wire encoding of measurement orientation (PROVISIONAL, V1 not enforcing dual orientation).</summary>
public enum MeasurementOrientation : byte
{
    Unspecified = 0,
    BuccalLingual = 1,
    MesialDistal = 2,
}

/// <summary>Wire encoding of signal quality grade (PROVISIONAL; no clinical threshold mapping).</summary>
public enum QualityGrade : byte
{
    Unknown = 0,
    Poor = 1,
    Fair = 2,
    Good = 3,
}

/// <summary>Wire encoding of a measurement result status (PROVISIONAL).</summary>
public enum ResultStatus : byte
{
    Valid = 0,
    Failed = 1,
    LowQuality = 2,
    Aborted = 3,
    InvalidTime = 4,
}

public enum SyncAckStatus : byte
{
    /// <summary>Record durably stored (or already present).</summary>
    Ok = 0,
    /// <summary>PC rejected the record payload as invalid.</summary>
    InvalidPayload = 1,
    /// <summary>PC storage failure; record NOT durable.</summary>
    StorageError = 2,
}
