namespace DentalStability.Domain;

/// <summary>
/// One implant site of a patient (PRD §03.2). Represents a site, not merely an
/// FDI tooth number; non-essential fields may stay empty in V0.1.
/// </summary>
public sealed class ImplantSite
{
    public long Id { get; set; }
    public required long PatientId { get; set; }
    /// <summary>FDI tooth number, e.g. "36".</summary>
    public required string FdiTooth { get; set; }
    public string? ImplantSystem { get; set; }
    public string? ImplantModel { get; set; }
    public double? DiameterMm { get; set; }
    public double? LengthMm { get; set; }
    public DateTime? ImplantedOn { get; set; }
    public string? ProbeType { get; set; }
    public ImplantSiteStatus Status { get; set; } = ImplantSiteStatus.Active;
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public string DisplayName => $"{FdiTooth}";
}
