namespace DentalStability.Domain;

/// <summary>Audit entry (PRD §19.4): who did what to which object, when, with what result.</summary>
public sealed class AuditLog
{
    public long Id { get; set; }
    public long? UserId { get; set; }
    public required string Username { get; set; }
    public required string Action { get; set; }
    public required string ObjectType { get; set; }
    public string? ObjectId { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    public AuditResult Result { get; set; } = AuditResult.Success;
    public string? Details { get; set; }
}
