using DentalStability.Application.Abstractions;
using DentalStability.Domain;
using Microsoft.Data.Sqlite;

namespace DentalStability.Infrastructure.Persistence.Repositories;

public sealed class SessionRepository : ISessionRepository
{
    private readonly SqliteConnectionFactory _factory;

    public SessionRepository(SqliteConnectionFactory factory) => _factory = factory;

    public async Task<MeasurementSession?> GetByIdAsync(long id, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM measurement_sessions WHERE id = $id;";
        Sql.P(cmd, "$id", id);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? Map(reader) : null;
    }

    public async Task<MeasurementSession?> FindByTokenAsync(string sessionToken, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM measurement_sessions WHERE session_token = $t;";
        Sql.P(cmd, "$t", sessionToken);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? Map(reader) : null;
    }

    public async Task<List<MeasurementSession>> GetBySiteAsync(long siteId, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM measurement_sessions WHERE site_id = $s ORDER BY started_at DESC;";
        Sql.P(cmd, "$s", siteId);
        var list = new List<MeasurementSession>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) list.Add(Map(reader));
        return list;
    }

    public async Task<List<MeasurementSession>> GetRecentAsync(int limit, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM measurement_sessions ORDER BY started_at DESC LIMIT $l;";
        Sql.P(cmd, "$l", limit);
        var list = new List<MeasurementSession>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) list.Add(Map(reader));
        return list;
    }

    public async Task<long> CreateAsync(MeasurementSession session, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO measurement_sessions (site_id, operator_id, device_uid, level, status, session_token,
                                             started_at, finished_at, note, voided_at, void_reason, created_at)
            VALUES ($site, $op, $dev, $lv, $st, $token, $start, $fin, $note, $voidAt, $voidWhy, $c);
            SELECT last_insert_rowid();
            """;
        Sql.P(cmd, "$site", session.SiteId);
        Sql.P(cmd, "$op", session.OperatorId);
        Sql.P(cmd, "$dev", session.DeviceUid);
        Sql.P(cmd, "$lv", (int)session.Level);
        Sql.P(cmd, "$st", (int)session.Status);
        Sql.P(cmd, "$token", session.SessionToken);
        Sql.P(cmd, "$start", Sql.D(session.StartedAt));
        Sql.P(cmd, "$fin", session.FinishedAt.HasValue ? Sql.D(session.FinishedAt.Value) : null);
        Sql.P(cmd, "$note", session.Note);
        Sql.P(cmd, "$voidAt", session.VoidedAt.HasValue ? Sql.D(session.VoidedAt.Value) : null);
        Sql.P(cmd, "$voidWhy", session.VoidReason);
        Sql.P(cmd, "$c", Sql.D(session.CreatedAt));
        session.Id = Convert.ToInt64((await cmd.ExecuteScalarAsync(ct))!);
        return session.Id;
    }

    public async Task UpdateAsync(MeasurementSession session, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE measurement_sessions SET site_id=$site, operator_id=$op, device_uid=$dev, level=$lv,
                   status=$st, session_token=$token, started_at=$start, finished_at=$fin, note=$note,
                   voided_at=$voidAt, void_reason=$voidWhy
            WHERE id=$id;
            """;
        Sql.P(cmd, "$site", session.SiteId);
        Sql.P(cmd, "$op", session.OperatorId);
        Sql.P(cmd, "$dev", session.DeviceUid);
        Sql.P(cmd, "$lv", (int)session.Level);
        Sql.P(cmd, "$st", (int)session.Status);
        Sql.P(cmd, "$token", session.SessionToken);
        Sql.P(cmd, "$start", Sql.D(session.StartedAt));
        Sql.P(cmd, "$fin", session.FinishedAt.HasValue ? Sql.D(session.FinishedAt.Value) : null);
        Sql.P(cmd, "$note", session.Note);
        Sql.P(cmd, "$voidAt", session.VoidedAt.HasValue ? Sql.D(session.VoidedAt.Value) : null);
        Sql.P(cmd, "$voidWhy", session.VoidReason);
        Sql.P(cmd, "$id", session.Id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    internal static MeasurementSession Map(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(r.GetOrdinal("id")),
        SiteId = r.GetInt64(r.GetOrdinal("site_id")),
        OperatorId = r.IsDBNull(r.GetOrdinal("operator_id")) ? null : r.GetInt64(r.GetOrdinal("operator_id")),
        DeviceUid = PatientRepository.GetNullableString(r, "device_uid"),
        Level = (MeasurementLevel)r.GetInt32(r.GetOrdinal("level")),
        Status = (SessionStatus)r.GetInt32(r.GetOrdinal("status")),
        SessionToken = PatientRepository.GetNullableString(r, "session_token"),
        StartedAt = Sql.Tr(r.GetString(r.GetOrdinal("started_at"))),
        FinishedAt = Sql.Td(PatientRepository.GetNullableString(r, "finished_at")),
        Note = PatientRepository.GetNullableString(r, "note"),
        VoidedAt = Sql.Td(PatientRepository.GetNullableString(r, "voided_at")),
        VoidReason = PatientRepository.GetNullableString(r, "void_reason"),
        CreatedAt = Sql.Tr(r.GetString(r.GetOrdinal("created_at"))),
    };
}
