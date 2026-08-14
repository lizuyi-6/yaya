using System.Text;
using DentalStability.Application.Abstractions;
using DentalStability.Domain;

namespace DentalStability.Infrastructure.Reporting;

/// <summary>
/// CSV export (PRD §18 P1). Writes UTF-8 with BOM so Excel opens Chinese text
/// correctly. Exports containing patient information are audited.
/// </summary>
public sealed class CsvExportService : IExportService
{
    private readonly IPatientRepository _patients;
    private readonly IReadingRepository _readings;
    private readonly ISessionRepository _sessions;
    private readonly IImplantSiteRepository _sites;
    private readonly IAuditService _audit;
    private readonly string _exportDir;

    public CsvExportService(
        IPatientRepository patients,
        IReadingRepository readings,
        ISessionRepository sessions,
        IImplantSiteRepository sites,
        IAuditService audit,
        string exportDir)
    {
        _patients = patients;
        _readings = readings;
        _sessions = sessions;
        _sites = sites;
        _audit = audit;
        _exportDir = exportDir;
    }

    public async Task<string> ExportPatientsCsvAsync(CancellationToken ct = default)
    {
        var patients = await _patients.GetAllAsync(includeArchived: true, ct);
        var rows = new List<string[]>
        {
            new[] { "patient_no", "name", "sex", "birth_date", "contact", "attending_doctor", "note", "archived_at" },
        };
        foreach (var p in patients)
        {
            rows.Add(new[]
            {
                p.PatientNo, p.Name, p.Sex.ToString(), p.BirthDate?.ToString("yyyy-MM-dd") ?? "",
                p.Contact ?? "", p.AttendingDoctor ?? "", p.Note ?? "",
                p.ArchivedAt?.ToString("yyyy-MM-dd HH:mm") ?? "",
            });
        }
        string path = await WriteAsync("patients", rows, ct);
        await _audit.LogAsync("data_export", "patient", path, AuditResult.Success, $"count={patients.Count}", ct);
        return path;
    }

    public async Task<string> ExportReadingsCsvAsync(long? patientId, CancellationToken ct = default)
    {
        var readings = await _readings.GetHistoryAsync(
            new HistoryFilter(PatientId: patientId, Limit: 100_000), ct);

        var rows = new List<string[]>
        {
            new[]
            {
                "reading_id", "device_uid", "record_seq", "patient", "fdi_tooth", "orientation",
                "frequency_hz", "stability_index", "quality", "result_status", "measured_at_device",
                "device_time_valid", "received_at_pc", "firmware", "algorithm", "calibration", "voided",
            },
        };

        var siteCache = new Dictionary<long, string>();
        foreach (var r in readings)
        {
            string patient = "", fdi = "";
            if (r.SessionId is { } sid)
            {
                var session = await _sessions.GetByIdAsync(sid, ct);
                if (session is not null)
                {
                    fdi = await GetFdiAsync(siteCache, session.SiteId, ct);
                    var pat = await GetPatientBySiteAsync(session.SiteId, ct);
                    patient = pat ?? "";
                }
            }
            rows.Add(new[]
            {
                r.Id.ToString(), r.DeviceUid, r.RecordSeq.ToString(), patient, fdi,
                r.Orientation.ToString(), r.FrequencyHz.ToString("F2"), r.StabilityIndex?.ToString("F2") ?? "",
                r.QualityGrade.ToString(), r.ResultStatus.ToString(),
                r.MeasuredAtDevice.ToString("yyyy-MM-dd HH:mm:ss"),
                r.DeviceTimeValid ? "1" : "0",
                r.ReceivedAtPc.ToString("yyyy-MM-dd HH:mm:ss"),
                r.FirmwareVersion, r.AlgorithmVersion, r.CalibrationVersion,
                r.IsVoided ? "1" : "",
            });
        }

        string path = await WriteAsync($"readings_{(patientId?.ToString() ?? "all")}", rows, ct);
        await _audit.LogAsync("data_export", "measurement_reading", path, AuditResult.Success, $"count={readings.Count}", ct);
        return path;
    }

    private async Task<string> GetFdiAsync(Dictionary<long, string> cache, long siteId, CancellationToken ct)
    {
        if (cache.TryGetValue(siteId, out var fdi)) return fdi;
        var site = await _sites.GetByIdAsync(siteId, ct);
        fdi = site?.FdiTooth ?? "";
        cache[siteId] = fdi;
        return fdi;
    }

    private async Task<string> GetPatientBySiteAsync(long siteId, CancellationToken ct)
    {
        var site = await _sites.GetByIdAsync(siteId, ct);
        if (site is null) return "";
        var patient = await _patients.GetByIdAsync(site.PatientId, ct);
        return patient?.Name ?? "";
    }

    private async Task<string> WriteAsync(string name, List<string[]> rows, CancellationToken ct)
    {
        Directory.CreateDirectory(_exportDir);
        string path = Path.Combine(_exportDir, $"{name}_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
        var sb = new StringBuilder();
        foreach (var row in rows)
            sb.AppendLine(string.Join(",", row.Select(Escape)));
        await File.WriteAllTextAsync(path, "\uFEFF" + sb, Encoding.UTF8, ct);
        return path;
    }

    private static string Escape(string value)
    {
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        return value;
    }
}
