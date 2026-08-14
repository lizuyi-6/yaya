using DentalStability.Application.Abstractions;
using DentalStability.Domain;
using Microsoft.Data.Sqlite;

namespace DentalStability.Infrastructure.Persistence.Repositories;

public sealed class PatientRepository : IPatientRepository
{
    private readonly SqliteConnectionFactory _factory;

    public PatientRepository(SqliteConnectionFactory factory) => _factory = factory;

    public async Task<Patient?> GetByIdAsync(long id, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM patients WHERE id = $id;";
        Sql.P(cmd, "$id", id);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? Map(reader) : null;
    }

    public async Task<List<Patient>> SearchAsync(string? query, bool includeArchived, int limit, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        var q = string.IsNullOrWhiteSpace(query) ? "%" : $"%{query.Trim()}%";
        cmd.CommandText = """
            SELECT * FROM patients
            WHERE ($a = 1 OR archived_at IS NULL)
              AND (name LIKE $q OR patient_no LIKE $q)
            ORDER BY updated_at DESC LIMIT $limit;
            """;
        Sql.P(cmd, "$a", includeArchived ? 1 : 0);
        Sql.P(cmd, "$q", q);
        Sql.P(cmd, "$limit", limit);
        var list = new List<Patient>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) list.Add(Map(reader));
        return list;
    }

    public async Task<List<Patient>> GetAllAsync(bool includeArchived, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = includeArchived
            ? "SELECT * FROM patients ORDER BY updated_at DESC;"
            : "SELECT * FROM patients WHERE archived_at IS NULL ORDER BY updated_at DESC;";
        var list = new List<Patient>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) list.Add(Map(reader));
        return list;
    }

    public async Task<long> CreateAsync(Patient patient, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO patients (patient_no, name, sex, birth_date, contact, attending_doctor, note,
                                  archived_at, created_at, updated_at)
            VALUES ($no, $n, $sex, $bd, $contact, $doc, $note, $arch, $c, $u);
            SELECT last_insert_rowid();
            """;
        Sql.P(cmd, "$no", patient.PatientNo);
        Sql.P(cmd, "$n", patient.Name);
        Sql.P(cmd, "$sex", (int)patient.Sex);
        Sql.P(cmd, "$bd", patient.BirthDate.HasValue ? Sql.D(patient.BirthDate.Value) : null);
        Sql.P(cmd, "$contact", patient.Contact);
        Sql.P(cmd, "$doc", patient.AttendingDoctor);
        Sql.P(cmd, "$note", patient.Note);
        Sql.P(cmd, "$arch", patient.ArchivedAt.HasValue ? Sql.D(patient.ArchivedAt.Value) : null);
        Sql.P(cmd, "$c", Sql.D(patient.CreatedAt));
        Sql.P(cmd, "$u", Sql.D(patient.UpdatedAt));
        patient.Id = Convert.ToInt64((await cmd.ExecuteScalarAsync(ct))!);
        return patient.Id;
    }

    public async Task UpdateAsync(Patient patient, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE patients SET patient_no=$no, name=$n, sex=$sex, birth_date=$bd, contact=$contact,
                   attending_doctor=$doc, note=$note, archived_at=$arch, updated_at=$u
            WHERE id=$id;
            """;
        Sql.P(cmd, "$no", patient.PatientNo);
        Sql.P(cmd, "$n", patient.Name);
        Sql.P(cmd, "$sex", (int)patient.Sex);
        Sql.P(cmd, "$bd", patient.BirthDate.HasValue ? Sql.D(patient.BirthDate.Value) : null);
        Sql.P(cmd, "$contact", patient.Contact);
        Sql.P(cmd, "$doc", patient.AttendingDoctor);
        Sql.P(cmd, "$note", patient.Note);
        Sql.P(cmd, "$arch", patient.ArchivedAt.HasValue ? Sql.D(patient.ArchivedAt.Value) : null);
        Sql.P(cmd, "$u", Sql.D(patient.UpdatedAt));
        Sql.P(cmd, "$id", patient.Id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    internal static Patient Map(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(r.GetOrdinal("id")),
        PatientNo = r.GetString(r.GetOrdinal("patient_no")),
        Name = r.GetString(r.GetOrdinal("name")),
        Sex = (PatientSex)r.GetInt32(r.GetOrdinal("sex")),
        BirthDate = Sql.Td(GetNullableString(r, "birth_date")),
        Contact = GetNullableString(r, "contact"),
        AttendingDoctor = GetNullableString(r, "attending_doctor"),
        Note = GetNullableString(r, "note"),
        ArchivedAt = Sql.Td(GetNullableString(r, "archived_at")),
        CreatedAt = Sql.Tr(r.GetString(r.GetOrdinal("created_at"))),
        UpdatedAt = Sql.Tr(r.GetString(r.GetOrdinal("updated_at"))),
    };

    internal static string? GetNullableString(SqliteDataReader r, string column)
    {
        int i = r.GetOrdinal(column);
        return r.IsDBNull(i) ? null : r.GetString(i);
    }
}
