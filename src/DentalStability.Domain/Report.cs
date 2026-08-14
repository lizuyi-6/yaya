namespace DentalStability.Domain;

/// <summary>A generated report record (PRD §17, P1 in V0.1).</summary>
public sealed class Report
{
    public long Id { get; set; }
    public required string Title { get; set; }
    public required string TemplateVersion { get; set; }
    public DateTime GeneratedAt { get; set; } = DateTime.UtcNow;
    public long? GeneratedByUserId { get; set; }
    /// <summary>Comma-separated reading ids covered by this report.</summary>
    public string? RelatedReadingIds { get; set; }
    public string? FilePath { get; set; }
    public string? FileHash { get; set; }
}
