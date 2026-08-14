using System.Data.Common;
using DentalStability.Domain;

namespace DentalStability.Application.Abstractions;

public interface IUserRepository
{
    Task<User?> GetByUsernameAsync(string username, CancellationToken ct = default);
    Task<User?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<List<User>> GetAllAsync(CancellationToken ct = default);
    Task<long> CreateAsync(User user, CancellationToken ct = default);
    Task UpdateAsync(User user, CancellationToken ct = default);
}

public interface IPatientRepository
{
    Task<Patient?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<List<Patient>> SearchAsync(string? query, bool includeArchived, int limit, CancellationToken ct = default);
    Task<List<Patient>> GetAllAsync(bool includeArchived, CancellationToken ct = default);
    Task<long> CreateAsync(Patient patient, CancellationToken ct = default);
    Task UpdateAsync(Patient patient, CancellationToken ct = default);
}

public interface IImplantSiteRepository
{
    Task<ImplantSite?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<List<ImplantSite>> GetByPatientAsync(long patientId, CancellationToken ct = default);
    Task<long> CreateAsync(ImplantSite site, CancellationToken ct = default);
    Task UpdateAsync(ImplantSite site, CancellationToken ct = default);
}

public interface ISessionRepository
{
    Task<MeasurementSession?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<MeasurementSession?> FindByTokenAsync(string sessionToken, CancellationToken ct = default);
    Task<List<MeasurementSession>> GetBySiteAsync(long siteId, CancellationToken ct = default);
    Task<List<MeasurementSession>> GetRecentAsync(int limit, CancellationToken ct = default);
    Task<long> CreateAsync(MeasurementSession session, CancellationToken ct = default);
    Task UpdateAsync(MeasurementSession session, CancellationToken ct = default);
}

/// <summary>Outcome of inserting a reading under UNIQUE(device_uid, record_seq).</summary>
public enum ReadingInsertOutcome
{
    Inserted = 0,
    /// <summary>A reading with the same (device_uid, record_seq) already exists.</summary>
    Duplicate = 1,
}

public sealed record HistoryFilter(
    long? PatientId = null,
    long? SiteId = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null,
    bool IncludeVoided = false,
    int Limit = 500);

public interface IReadingRepository
{
    Task<MeasurementReading?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<MeasurementReading?> FindByKeyAsync(string deviceUid, long recordSeq, DbConnection? conn = null, CancellationToken ct = default);
    Task<ReadingInsertOutcome> InsertOrIgnoreAsync(MeasurementReading reading, DbConnection? conn = null, CancellationToken ct = default);
    Task UpdateAsync(MeasurementReading reading, CancellationToken ct = default);
    Task<List<MeasurementReading>> GetBySessionAsync(long sessionId, CancellationToken ct = default);
    /// <summary>Offline readings (session_id IS NULL) that are still unassigned.</summary>
    Task<List<MeasurementReading>> GetPendingAsync(CancellationToken ct = default);
    Task<List<MeasurementReading>> GetBySiteAsync(long siteId, CancellationToken ct = default);
    Task<List<MeasurementReading>> GetHistoryAsync(HistoryFilter filter, CancellationToken ct = default);
    Task<int> CountAsync(CancellationToken ct = default);
    Task<List<MeasurementReading>> GetAllAsync(CancellationToken ct = default);
}

public interface IDeviceRepository
{
    Task<Domain.Device?> GetByUidAsync(string uid, CancellationToken ct = default);
    Task<List<Domain.Device>> GetAllAsync(CancellationToken ct = default);
    Task<long> UpsertAsync(Domain.Device device, CancellationToken ct = default);
}

public interface IDeviceSyncStateRepository
{
    Task<DeviceSyncState?> GetAsync(string deviceUid, CancellationToken ct = default);
    Task UpsertAsync(DeviceSyncState state, CancellationToken ct = default);
}

public interface IWaveformAttachmentRepository
{
    Task<long> CreateAsync(WaveformAttachment attachment, CancellationToken ct = default);
    Task UpdateAsync(WaveformAttachment attachment, CancellationToken ct = default);
    Task<WaveformAttachment?> GetByRecordAsync(string deviceUid, long recordSeq, CancellationToken ct = default);
}

public interface IReportRepository
{
    Task<long> CreateAsync(Report report, CancellationToken ct = default);
    Task<List<Report>> GetRecentAsync(int limit, CancellationToken ct = default);
}

public interface IAuditLogRepository
{
    Task<long> InsertAsync(AuditLog entry, CancellationToken ct = default);
    Task<List<AuditLog>> QueryAsync(string? action, DateTime? fromUtc, int limit, CancellationToken ct = default);
}

public interface ISystemConfigRepository
{
    Task<SystemConfig?> GetAsync(string key, CancellationToken ct = default);
    Task<List<SystemConfig>> GetAllAsync(CancellationToken ct = default);
    Task SetAsync(SystemConfig config, CancellationToken ct = default);
}
