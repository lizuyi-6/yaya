using DentalStability.Application.Abstractions;
using DentalStability.Domain;
using Microsoft.Data.Sqlite;

namespace DentalStability.Infrastructure.Persistence.Repositories;

public sealed class ImplantSiteRepository : IImplantSiteRepository
{
    private readonly SqliteConnectionFactory _factory;

    public ImplantSiteRepository(SqliteConnectionFactory factory) => _factory = factory;

    public async Task<ImplantSite?> GetByIdAsync(long id, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM implant_sites WHERE id = $id;";
        Sql.P(cmd, "$id", id);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? Map(reader) : null;
    }

    public async Task<List<ImplantSite>> GetByPatientAsync(long patientId, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM implant_sites WHERE patient_id = $p ORDER BY fdi_tooth;";
        Sql.P(cmd, "$p", patientId);
        var list = new List<ImplantSite>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) list.Add(Map(reader));
        return list;
    }

    public async Task<long> CreateAsync(ImplantSite site, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO implant_sites (patient_id, fdi_tooth, implant_system, implant_model, diameter_mm,
                                       length_mm, implanted_on, probe_type, status, note, created_at, updated_at)
            VALUES ($p, $fdi, $sys, $model, $dia, $len, $on, $probe, $st, $note, $c, $u);
            SELECT last_insert_rowid();
            """;
        Sql.P(cmd, "$p", site.PatientId);
        Sql.P(cmd, "$fdi", site.FdiTooth);
        Sql.P(cmd, "$sys", site.ImplantSystem);
        Sql.P(cmd, "$model", site.ImplantModel);
        Sql.P(cmd, "$dia", site.DiameterMm);
        Sql.P(cmd, "$len", site.LengthMm);
        Sql.P(cmd, "$on", site.ImplantedOn.HasValue ? Sql.D(site.ImplantedOn.Value) : null);
        Sql.P(cmd, "$probe", site.ProbeType);
        Sql.P(cmd, "$st", (int)site.Status);
        Sql.P(cmd, "$note", site.Note);
        Sql.P(cmd, "$c", Sql.D(site.CreatedAt));
        Sql.P(cmd, "$u", Sql.D(site.UpdatedAt));
        site.Id = Convert.ToInt64((await cmd.ExecuteScalarAsync(ct))!);
        return site.Id;
    }

    public async Task UpdateAsync(ImplantSite site, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE implant_sites SET fdi_tooth=$fdi, implant_system=$sys, implant_model=$model,
                   diameter_mm=$dia, length_mm=$len, implanted_on=$on, probe_type=$probe, status=$st,
                   note=$note, updated_at=$u
            WHERE id=$id;
            """;
        Sql.P(cmd, "$fdi", site.FdiTooth);
        Sql.P(cmd, "$sys", site.ImplantSystem);
        Sql.P(cmd, "$model", site.ImplantModel);
        Sql.P(cmd, "$dia", site.DiameterMm);
        Sql.P(cmd, "$len", site.LengthMm);
        Sql.P(cmd, "$on", site.ImplantedOn.HasValue ? Sql.D(site.ImplantedOn.Value) : null);
        Sql.P(cmd, "$probe", site.ProbeType);
        Sql.P(cmd, "$st", (int)site.Status);
        Sql.P(cmd, "$note", site.Note);
        Sql.P(cmd, "$u", Sql.D(site.UpdatedAt));
        Sql.P(cmd, "$id", site.Id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    internal static ImplantSite Map(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(r.GetOrdinal("id")),
        PatientId = r.GetInt64(r.GetOrdinal("patient_id")),
        FdiTooth = r.GetString(r.GetOrdinal("fdi_tooth")),
        ImplantSystem = PatientRepository.GetNullableString(r, "implant_system"),
        ImplantModel = PatientRepository.GetNullableString(r, "implant_model"),
        DiameterMm = r.IsDBNull(r.GetOrdinal("diameter_mm")) ? null : r.GetDouble(r.GetOrdinal("diameter_mm")),
        LengthMm = r.IsDBNull(r.GetOrdinal("length_mm")) ? null : r.GetDouble(r.GetOrdinal("length_mm")),
        ImplantedOn = Sql.Td(PatientRepository.GetNullableString(r, "implanted_on")),
        ProbeType = PatientRepository.GetNullableString(r, "probe_type"),
        Status = (ImplantSiteStatus)r.GetInt32(r.GetOrdinal("status")),
        Note = PatientRepository.GetNullableString(r, "note"),
        CreatedAt = Sql.Tr(r.GetString(r.GetOrdinal("created_at"))),
        UpdatedAt = Sql.Tr(r.GetString(r.GetOrdinal("updated_at"))),
    };
}
