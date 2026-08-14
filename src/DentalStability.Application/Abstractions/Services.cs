using DentalStability.Domain;

namespace DentalStability.Application.Abstractions;

public interface IAuditService
{
    Task LogAsync(string action, string objectType, string? objectId = null,
        AuditResult result = AuditResult.Success, string? details = null, CancellationToken ct = default);
    Task<List<AuditLog>> QueryAsync(string? action = null, DateTime? fromUtc = null, int limit = 200, CancellationToken ct = default);
}

public interface IConfigService
{
    Task<string?> GetAsync(string key, CancellationToken ct = default);
    Task SetAsync(string key, string value, CancellationToken ct = default);
    Task<Dictionary<string, string>> GetAllAsync(CancellationToken ct = default);
}

/// <summary>CSV export (P1). Any export containing patient information is audited (PRD §18).</summary>
public interface IExportService
{
    Task<string> ExportPatientsCsvAsync(CancellationToken ct = default);
    Task<string> ExportReadingsCsvAsync(long? patientId, CancellationToken ct = default);
}

/// <summary>SQLite backup / restore with verification (PRD §18, P0).</summary>
public interface IBackupService
{
    Task<string> CreateBackupAsync(CancellationToken ct = default);
    Task<bool> VerifyBackupAsync(string path, CancellationToken ct = default);
    Task RestoreAsync(string path, CancellationToken ct = default);
}
