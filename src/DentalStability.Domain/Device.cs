namespace DentalStability.Domain;

/// <summary>
/// A device known to this PC. The device UID is the immutable technical identity
/// used for record uniqueness; the SN is only a human-readable label.
/// NOTE: this model never contains patient PII (PRD §19.1 / SC-09).
/// </summary>
public sealed class Device
{
    public long Id { get; set; }
    public required string DeviceUid { get; set; }
    public string? DeviceSn { get; set; }
    public string? DeviceName { get; set; }
    public string? HardwareVersion { get; set; }
    public string? FirmwareVersion { get; set; }
    public string? AlgorithmVersion { get; set; }
    public string? CalibrationVersion { get; set; }
    public byte? ProtocolVersion { get; set; }
    public uint? CapabilityFlags { get; set; }
    public DateTime? LastSeenAt { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
