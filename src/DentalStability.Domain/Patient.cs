namespace DentalStability.Domain;

/// <summary>
/// Patient. Clinical data lives ONLY on the PC side — patient PII never enters
/// the device protocol or the device flash model (PRD §19.1).
/// </summary>
public sealed class Patient
{
    public long Id { get; set; }
    public required string PatientNo { get; set; }
    public required string Name { get; set; }
    public PatientSex Sex { get; set; } = PatientSex.Unknown;
    public DateTime? BirthDate { get; set; }
    public string? Contact { get; set; }
    public string? AttendingDoctor { get; set; }
    public string? Note { get; set; }
    public DateTime? ArchivedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public bool IsArchived => ArchivedAt.HasValue;

    /// <summary>Archive instead of physical delete (PRD §15.2).</summary>
    public void Archive(DateTime at)
    {
        if (ArchivedAt.HasValue) return; // idempotent
        ArchivedAt = at;
        UpdatedAt = at;
    }
}
