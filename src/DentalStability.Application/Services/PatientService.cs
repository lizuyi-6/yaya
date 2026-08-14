using DentalStability.Application.Abstractions;
using DentalStability.Domain;

namespace DentalStability.Application.Services;

public interface IPatientService
{
    Task<Patient> CreateAsync(Patient patient, CancellationToken ct = default);
    Task UpdateAsync(Patient patient, CancellationToken ct = default);
    Task ArchiveAsync(long patientId, CancellationToken ct = default);
    Task<Patient?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<List<Patient>> SearchAsync(string? query, bool includeArchived = true, CancellationToken ct = default);
    Task<List<ImplantSite>> GetSitesAsync(long patientId, CancellationToken ct = default);
    Task<ImplantSite> CreateSiteAsync(ImplantSite site, CancellationToken ct = default);
    Task UpdateSiteAsync(ImplantSite site, CancellationToken ct = default);
}

public sealed class PatientService : IPatientService
{
    private readonly IPatientRepository _patients;
    private readonly IImplantSiteRepository _sites;
    private readonly IAuditService _audit;
    private readonly AppSession _session;

    public PatientService(IPatientRepository patients, IImplantSiteRepository sites, IAuditService audit, AppSession session)
    {
        _patients = patients;
        _sites = sites;
        _audit = audit;
        _session = session;
    }

    public async Task<Patient> CreateAsync(Patient patient, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(patient.Name))
            throw new ArgumentException("Patient name is required.");
        if (string.IsNullOrWhiteSpace(patient.PatientNo))
            throw new ArgumentException("Patient number is required.");

        patient.Id = await _patients.CreateAsync(patient, ct);
        await _audit.LogAsync("patient_create", "patient", patient.Id.ToString(),
            AuditResult.Success, $"name={patient.Name} no={patient.PatientNo}", ct);
        return patient;
    }

    public async Task UpdateAsync(Patient patient, CancellationToken ct = default)
    {
        patient.UpdatedAt = DateTime.UtcNow;
        await _patients.UpdateAsync(patient, ct);
        await _audit.LogAsync("patient_update", "patient", patient.Id.ToString(),
            AuditResult.Success, $"name={patient.Name}", ct);
    }

    public async Task ArchiveAsync(long patientId, CancellationToken ct = default)
    {
        var patient = await _patients.GetByIdAsync(patientId, ct)
            ?? throw new InvalidOperationException("Patient not found.");
        patient.Archive(DateTime.UtcNow);
        await _patients.UpdateAsync(patient, ct);
        await _audit.LogAsync("patient_archive", "patient", patientId.ToString(), AuditResult.Success, null, ct);
    }

    public Task<Patient?> GetByIdAsync(long id, CancellationToken ct = default) => _patients.GetByIdAsync(id, ct);

    public Task<List<Patient>> SearchAsync(string? query, bool includeArchived = true, CancellationToken ct = default) =>
        _patients.SearchAsync(query, includeArchived, 200, ct);

    public Task<List<ImplantSite>> GetSitesAsync(long patientId, CancellationToken ct = default) =>
        _sites.GetByPatientAsync(patientId, ct);

    public async Task<ImplantSite> CreateSiteAsync(ImplantSite site, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(site.FdiTooth))
            throw new ArgumentException("FDI tooth is required.");
        site.Id = await _sites.CreateAsync(site, ct);
        await _audit.LogAsync("site_create", "implant_site", site.Id.ToString(),
            AuditResult.Success, $"patient={site.PatientId} fdi={site.FdiTooth}", ct);
        return site;
    }

    public async Task UpdateSiteAsync(ImplantSite site, CancellationToken ct = default)
    {
        site.UpdatedAt = DateTime.UtcNow;
        await _sites.UpdateAsync(site, ct);
        await _audit.LogAsync("site_update", "implant_site", site.Id.ToString(),
            AuditResult.Success, $"fdi={site.FdiTooth}", ct);
    }
}
