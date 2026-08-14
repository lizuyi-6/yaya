namespace DentalStability.Domain;

/// <summary>
/// Raw waveform attachment (PRD §14). Waveform samples are NEVER stored inside the
/// core measurement table; they are kept as a separate attachment with integrity
/// metadata, and only in research / fault-tracing mode.
/// </summary>
public sealed class WaveformAttachment
{
    public long Id { get; set; }
    public required string DeviceUid { get; set; }
    public long? RecordSeq { get; set; }
    public long? ReadingId { get; set; }
    public int SampleCount { get; set; }
    public int SampleRateHz { get; set; }
    public int BitDepth { get; set; }
    public int TotalChunks { get; set; }
    public string? Sha256 { get; set; }
    public string? FileName { get; set; }
    public string? StoredPath { get; set; }
    public WaveformAttachmentStatus Status { get; set; } = WaveformAttachmentStatus.Pending;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
}
