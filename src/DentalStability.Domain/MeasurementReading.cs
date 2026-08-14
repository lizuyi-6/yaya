namespace DentalStability.Domain;

/// <summary>
/// One device-produced clinical measurement result (PRD §03.4).
/// Uniqueness is enforced at persistence level via UNIQUE(device_uid, record_seq).
///
/// Time model (PRD §13): <see cref="MeasuredAtDevice"/> is the device clock value and
/// is only trustworthy when <see cref="DeviceTimeValid"/> is true; the PC receive time
/// is stored separately in <see cref="ReceivedAtPc"/> and is never presented as the
/// clinical measurement time.
/// </summary>
public sealed class MeasurementReading
{
    public long Id { get; set; }

    public required string DeviceUid { get; set; }
    /// <summary>Device record sequence — monotonically increasing 64-bit counter.</summary>
    public required long RecordSeq { get; set; }

    /// <summary>Null for offline records (session_token = NONE) until assigned by the user.</summary>
    public long? SessionId { get; set; }

    public MeasurementOrientation Orientation { get; set; } = MeasurementOrientation.Unspecified;

    /// <summary>Resonance frequency in Hz — always stored together with the stability index.</summary>
    public required double FrequencyHz { get; set; }
    /// <summary>Nullable while the device algorithm has no validated value yet (PRD §15.1).</summary>
    public double? StabilityIndex { get; set; }

    public QualityGrade QualityGrade { get; set; } = QualityGrade.Unknown;
    public uint QualityFlags { get; set; }
    public ResultStatus ResultStatus { get; set; } = ResultStatus.Valid;

    public DateTime MeasuredAtDevice { get; set; }
    public bool DeviceTimeValid { get; set; }

    /// <summary>PC-side receive time (UTC). Never the clinical measurement time.</summary>
    public DateTime ReceivedAtPc { get; set; } = DateTime.UtcNow;
    public DateTime? SyncedAt { get; set; }

    // Version context (PRD §21.4) — every reading must be traceable to these.
    public required string FirmwareVersion { get; set; }
    public required string AlgorithmVersion { get; set; }
    public required string CalibrationVersion { get; set; }
    public ushort? ProbeProfileId { get; set; }
    public int? SampleCount { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? VoidedAt { get; set; }
    public string? VoidReason { get; set; }

    public RecordKey Key => new(DeviceUid, RecordSeq);

    public bool IsOffline => SessionId is null;
    public bool IsVoided => VoidedAt.HasValue;

    /// <summary>
    /// The time to plot on trend axes: device time when trustworthy, otherwise the
    /// PC receive time — with the flag preserved so the UI can label the source.
    /// </summary>
    public DateTime EffectiveTime => DeviceTimeValid ? MeasuredAtDevice : ReceivedAtPc;

    public void MarkSynced(DateTime at) => SyncedAt = at;

    /// <summary>Void instead of physical delete (PRD §15.2).</summary>
    public void Void(DateTime at, string reason)
    {
        if (IsVoided) return; // idempotent
        VoidedAt = at;
        VoidReason = reason;
    }
}
