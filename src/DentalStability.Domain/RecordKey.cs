namespace DentalStability.Domain;

/// <summary>
/// The globally unique identity of a measurement record (PRD §11).
/// A record is uniquely identified by (device_uid, record_seq) — never by a
/// local record id alone, and never by the human-readable device SN.
/// </summary>
public readonly record struct RecordKey(string DeviceUid, long RecordSeq)
{
    public override string ToString() => $"{DeviceUid}#{RecordSeq}";
}
