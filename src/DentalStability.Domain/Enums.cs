namespace DentalStability.Domain;

public enum UserRole
{
    Admin = 0,
    Doctor = 1,
    Operator = 2,
    Research = 3, // 研发/维护模式
}

public enum PatientSex
{
    Unknown = 0,
    Male = 1,
    Female = 2,
}

public enum ImplantSiteStatus
{
    Active = 0,
    Healing = 1,
    Failed = 2,
    Archived = 3,
}

public enum MeasurementLevel
{
    Implant = 0,
    Abutment = 1,
    Unknown = 2,
}

public enum SessionStatus
{
    Created = 0,
    Armed = 1,
    Running = 2,
    Completed = 3,
    Aborted = 4,
    Voided = 5,
}

public enum MeasurementOrientation
{
    Unspecified = 0,
    BuccalLingual = 1,
    MesialDistal = 2,
}

public enum QualityGrade
{
    Unknown = 0,
    Poor = 1,
    Fair = 2,
    Good = 3,
}

public enum ResultStatus
{
    Valid = 0,
    Failed = 1,
    LowQuality = 2,
    Aborted = 3,
    InvalidTime = 4,
}

public enum WaveformAttachmentStatus
{
    Pending = 0,
    Complete = 1,
    Interrupted = 2,
    Failed = 3,
}

public enum AuditResult
{
    Success = 0,
    Failure = 1,
}
