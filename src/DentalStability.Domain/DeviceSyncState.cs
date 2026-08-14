namespace DentalStability.Domain;

/// <summary>Per-device sync progress marker (one row per device_uid).</summary>
public sealed class DeviceSyncState
{
    public long Id { get; set; }
    public required string DeviceUid { get; set; }
    public long? LastSyncedSeq { get; set; }
    public DateTime? LastSyncAt { get; set; }
    public long? UnsyncedCount { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
