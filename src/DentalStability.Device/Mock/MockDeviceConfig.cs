namespace DentalStability.Device.Mock;

/// <summary>How the mock transport delivers device→PC frames.</summary>
public enum MockFrameDelivery
{
    /// <summary>One frame per chunk (default, like a typical BLE notify).</summary>
    WholeFrames = 0,
    /// <summary>Every frame is split into small chunks (half-packet simulation).</summary>
    Fragmented = 1,
    /// <summary>Several frames are coalesced into one chunk (sticky-packet simulation).</summary>
    StickyWindow = 2,
    /// <summary>Fragmentation and coalescing combined.</summary>
    FragmentedAndSticky = 3,
}

/// <summary>
/// Configuration of the protocol-level device simulator (PRD §20).
/// The mock device speaks the EXACT same application protocol as a real device —
/// same FrameCodec, same payload codecs, same message types (SC-07).
///
/// IMPORTANT (SC-09 / AC-09): the mock device model contains NO patient PII.
/// The only thing the PC may send to it is an opaque session token.
/// </summary>
public sealed class MockDeviceConfig
{
    // Identity & versions (all PROVISIONAL strings until firmware defines formats)
    public string DeviceUid { get; set; } = "0102030405060708090a0b0c0d0e0f10";
    public string DeviceSn { get; set; } = "MOCK-0001";
    public string DeviceName { get; set; } = "MockDevice-01";
    public string HardwareVersion { get; set; } = "HW-MOCK-1";
    public string FirmwareVersion { get; set; } = "0.1.0-mock";
    public string AlgorithmVersion { get; set; } = "ALGO-DEV-0.1";
    public string CalibrationVersion { get; set; } = "CAL-NONE";
    public byte BatteryPercent { get; set; } = 85;

    // Measurement behaviour
    public double BaseFrequencyHz { get; set; } = 7830.0;
    public double BaseStabilityIndex { get; set; } = 72.0;
    public TimeSpan MeasurementDelay { get; set; } = TimeSpan.FromMilliseconds(250);
    public int MeasurementsPerArm { get; set; } = 1;

    // Record store
    /// <summary>Starting value of the 64-bit record_seq counter (never resets in the mock).</summary>
    public ulong InitialRecordSeq { get; set; } = 1;
    /// <summary>Pre-loaded offline records with session_token = NONE (unsynced history).</summary>
    public int InitialUnsyncedHistory { get; set; } = 0;

    // Time model
    /// <summary>False = device clock invalid (scenario 14); readings report device_time_valid=false.</summary>
    public bool DeviceTimeValid { get; set; } = true;

    // Fault injection (device side)
    public double MeasurementFailureProbability { get; set; }
    public double LowQualityProbability { get; set; }
    public double DuplicateSendProbability { get; set; }
    /// <summary>Probability that the device ignores a SYNC_ACK (scenario 11) and resends the record.</summary>
    public double DropAckProbability { get; set; }
    public bool SendUnknownMessageTypeOnce { get; set; }
    /// <summary>Append unknown trailing fields to MEASURE_RESULT payloads (scenario 18).</summary>
    public bool AppendFutureFields { get; set; }
    /// <summary>Abort a waveform transfer in the middle (scenario 19).</summary>
    public bool WaveformTransferAbort { get; set; }
    public bool ReportStorageNearFull { get; set; }

    // Fault injection (transport / link side)
    public MockFrameDelivery Delivery { get; set; } = MockFrameDelivery.WholeFrames;
    public int FragmentSize { get; set; } = 7;
    /// <summary>Probability of corrupting a device→PC frame (scenario 7).</summary>
    public double CorruptCrcProbability { get; set; }
    /// <summary>Probability of dropping a device→PC chunk entirely (BLE loss).</summary>
    public double DropChunkProbability { get; set; }
    /// <summary>Probability of an unexpected link drop after delivering a chunk (scenario 9/10).</summary>
    public double RandomDisconnectProbability { get; set; }
}
