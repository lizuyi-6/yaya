namespace DentalStability.Domain;

/// <summary>
/// One clinical measurement act (PRD §03.3). A session may contain several
/// readings (e.g. different orientations); the session itself is NOT a reading.
/// </summary>
public sealed class MeasurementSession
{
    public long Id { get; set; }
    public required long SiteId { get; set; }
    public long? OperatorId { get; set; }
    public string? DeviceUid { get; set; }
    public MeasurementLevel Level { get; set; } = MeasurementLevel.Implant;
    public SessionStatus Status { get; set; } = SessionStatus.Created;

    /// <summary>Opaque token sent to the device via SESSION_ARM; the device learns nothing else.</summary>
    public string? SessionToken { get; set; }

    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? FinishedAt { get; set; }
    public string? Note { get; set; }
    public DateTime? VoidedAt { get; set; }
    public string? VoidReason { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public bool IsVoided => VoidedAt.HasValue;

    public void Arm(string sessionToken, string deviceUid)
    {
        if (IsVoided) throw new InvalidOperationException("Cannot arm a voided session.");
        SessionToken = sessionToken;
        DeviceUid = deviceUid;
        Status = SessionStatus.Armed;
    }

    public void MarkRunning() => Status = SessionStatus.Running;

    public void Complete(DateTime at)
    {
        if (IsVoided) throw new InvalidOperationException("Cannot complete a voided session.");
        Status = SessionStatus.Completed;
        FinishedAt = at;
    }

    public void Abort(DateTime at)
    {
        if (IsVoided) return;
        Status = SessionStatus.Aborted;
        FinishedAt = at;
    }

    /// <summary>Void instead of physical delete (PRD §15.2).</summary>
    public void Void(DateTime at, string reason)
    {
        if (IsVoided) return; // idempotent
        VoidedAt = at;
        VoidReason = reason;
        Status = SessionStatus.Voided;
    }
}
