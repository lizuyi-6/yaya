using System.Data.Common;
using DentalStability.Application.Abstractions;
using DentalStability.Domain;
using Microsoft.Data.Sqlite;

namespace DentalStability.Infrastructure.Persistence.Repositories;

public sealed class ReadingRepository : IReadingRepository
{
    private readonly SqliteConnectionFactory _factory;

    public ReadingRepository(SqliteConnectionFactory factory) => _factory = factory;

    public async Task<MeasurementReading?> GetByIdAsync(long id, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        return await GetByIdCoreAsync(conn, id, ct);
    }

    private static async Task<MeasurementReading?> GetByIdCoreAsync(SqliteConnection conn, long id, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM measurement_readings WHERE id = $id;";
        Sql.P(cmd, "$id", id);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? Map(reader) : null;
    }

    public async Task<MeasurementReading?> FindByKeyAsync(string deviceUid, long recordSeq, DbConnection? conn = null, CancellationToken ct = default)
    {
        var c = (SqliteConnection?)conn;
        bool own = c is null;
        c ??= await _factory.OpenAsync(ct);
        try
        {
            await using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT * FROM measurement_readings WHERE device_uid = $d AND record_seq = $s;";
            Sql.P(cmd, "$d", deviceUid);
            Sql.P(cmd, "$s", recordSeq);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            return await reader.ReadAsync(ct) ? Map(reader) : null;
        }
        finally
        {
            if (own && c is not null) await c.DisposeAsync();
        }
    }

    public async Task<ReadingInsertOutcome> InsertOrIgnoreAsync(MeasurementReading reading, DbConnection? conn = null, CancellationToken ct = default)
    {
        var c = (SqliteConnection?)conn;
        bool own = c is null;
        c ??= await _factory.OpenAsync(ct);
        try
        {
            await using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = """
                    INSERT OR IGNORE INTO measurement_readings
                        (device_uid, record_seq, session_id, orientation, frequency_hz, stability_index,
                         quality_grade, quality_flags, result_status, measured_at_device, device_time_valid,
                         received_at_pc, synced_at, firmware_version, algorithm_version, calibration_version,
                         probe_profile_id, sample_count, created_at, voided_at, void_reason)
                    VALUES ($d, $s, $sid, $o, $f, $si, $qg, $qf, $rs, $mad, $dtv, $rap, $sat, $fw, $av, $cv,
                            $pp, $sc, $c, $va, $vr);
                    """;
                Sql.P(cmd, "$d", reading.DeviceUid);
                Sql.P(cmd, "$s", reading.RecordSeq);
                Sql.P(cmd, "$sid", reading.SessionId);
                Sql.P(cmd, "$o", (int)reading.Orientation);
                Sql.P(cmd, "$f", reading.FrequencyHz);
                Sql.P(cmd, "$si", reading.StabilityIndex);
                Sql.P(cmd, "$qg", (int)reading.QualityGrade);
                Sql.P(cmd, "$qf", reading.QualityFlags);
                Sql.P(cmd, "$rs", (int)reading.ResultStatus);
                Sql.P(cmd, "$mad", Sql.D(reading.MeasuredAtDevice));
                Sql.P(cmd, "$dtv", reading.DeviceTimeValid ? 1 : 0);
                Sql.P(cmd, "$rap", Sql.D(reading.ReceivedAtPc));
                Sql.P(cmd, "$sat", reading.SyncedAt.HasValue ? Sql.D(reading.SyncedAt.Value) : null);
                Sql.P(cmd, "$fw", reading.FirmwareVersion);
                Sql.P(cmd, "$av", reading.AlgorithmVersion);
                Sql.P(cmd, "$cv", reading.CalibrationVersion);
                Sql.P(cmd, "$pp", reading.ProbeProfileId);
                Sql.P(cmd, "$sc", reading.SampleCount);
                Sql.P(cmd, "$c", Sql.D(reading.CreatedAt));
                Sql.P(cmd, "$va", reading.VoidedAt.HasValue ? Sql.D(reading.VoidedAt.Value) : null);
                Sql.P(cmd, "$vr", reading.VoidReason);
                await cmd.ExecuteNonQueryAsync(ct);
            }

            await using var changes = c.CreateCommand();
            changes.CommandText = "SELECT changes();";
            var inserted = Convert.ToInt64(await changes.ExecuteScalarAsync(ct)) > 0;

            if (inserted)
            {
                await using var idCmd = c.CreateCommand();
                idCmd.CommandText = "SELECT last_insert_rowid();";
                reading.Id = Convert.ToInt64(await idCmd.ExecuteScalarAsync(ct));
                return ReadingInsertOutcome.Inserted;
            }
            return ReadingInsertOutcome.Duplicate;
        }
        finally
        {
            if (own && c is not null) await c.DisposeAsync();
        }
    }

    public async Task UpdateAsync(MeasurementReading reading, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE measurement_readings SET session_id=$sid, orientation=$o, voided_at=$va, void_reason=$vr, synced_at=$sat
            WHERE id=$id;
            """;
        Sql.P(cmd, "$sid", reading.SessionId);
        Sql.P(cmd, "$o", (int)reading.Orientation);
        Sql.P(cmd, "$va", reading.VoidedAt.HasValue ? Sql.D(reading.VoidedAt.Value) : null);
        Sql.P(cmd, "$vr", reading.VoidReason);
        Sql.P(cmd, "$sat", reading.SyncedAt.HasValue ? Sql.D(reading.SyncedAt.Value) : null);
        Sql.P(cmd, "$id", reading.Id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<List<MeasurementReading>> GetBySessionAsync(long sessionId, CancellationToken ct = default) =>
        await QueryAsync("SELECT * FROM measurement_readings WHERE session_id = $x ORDER BY measured_at_device, id;", ("$x", (object)sessionId), ct);

    public async Task<List<MeasurementReading>> GetPendingAsync(CancellationToken ct = default) =>
        await QueryAsync("SELECT * FROM measurement_readings WHERE session_id IS NULL AND voided_at IS NULL ORDER BY received_at_pc DESC;", null, ct);

    public async Task<List<MeasurementReading>> GetBySiteAsync(long siteId, CancellationToken ct = default) =>
        await QueryAsync("""
            SELECT r.* FROM measurement_readings r
            JOIN measurement_sessions s ON r.session_id = s.id
            WHERE s.site_id = $x
            ORDER BY r.measured_at_device, r.id;
            """, ("$x", (object)siteId), ct);

    public async Task<List<MeasurementReading>> GetHistoryAsync(HistoryFilter filter, CancellationToken ct = default)
    {
        var sql = """
            SELECT r.* FROM measurement_readings r
            LEFT JOIN measurement_sessions s ON r.session_id = s.id
            LEFT JOIN implant_sites st ON s.site_id = st.id
            WHERE ($patient IS NULL OR st.patient_id = $patient)
              AND ($site IS NULL OR st.id = $site)
              AND ($from IS NULL OR (CASE WHEN r.device_time_valid = 1 THEN r.measured_at_device ELSE r.received_at_pc END) >= $from)
              AND ($to IS NULL OR (CASE WHEN r.device_time_valid = 1 THEN r.measured_at_device ELSE r.received_at_pc END) <= $to)
              AND ($void = 1 OR r.voided_at IS NULL)
            ORDER BY (CASE WHEN r.device_time_valid = 1 THEN r.measured_at_device ELSE r.received_at_pc END) DESC, r.id DESC
            LIMIT $limit;
            """;
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        Sql.P(cmd, "$patient", filter.PatientId);
        Sql.P(cmd, "$site", filter.SiteId);
        Sql.P(cmd, "$from", filter.FromUtc.HasValue ? Sql.D(filter.FromUtc.Value) : null);
        Sql.P(cmd, "$to", filter.ToUtc.HasValue ? Sql.D(filter.ToUtc.Value) : null);
        Sql.P(cmd, "$void", filter.IncludeVoided ? 1 : 0);
        Sql.P(cmd, "$limit", filter.Limit);
        var list = new List<MeasurementReading>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) list.Add(Map(reader));
        return list;
    }

    public async Task<int> CountAsync(CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM measurement_readings;";
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
    }

    public async Task<List<MeasurementReading>> GetAllAsync(CancellationToken ct = default) =>
        await QueryAsync("SELECT * FROM measurement_readings ORDER BY id;", null, ct);

    private async Task<List<MeasurementReading>> QueryAsync(string sql, (string, object)? param, CancellationToken ct)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        if (param is { } p) Sql.P(cmd, p.Item1, p.Item2);
        var list = new List<MeasurementReading>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) list.Add(Map(reader));
        return list;
    }

    internal static MeasurementReading Map(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(r.GetOrdinal("id")),
        DeviceUid = r.GetString(r.GetOrdinal("device_uid")),
        RecordSeq = r.GetInt64(r.GetOrdinal("record_seq")),
        SessionId = r.IsDBNull(r.GetOrdinal("session_id")) ? null : r.GetInt64(r.GetOrdinal("session_id")),
        Orientation = (MeasurementOrientation)r.GetInt32(r.GetOrdinal("orientation")),
        FrequencyHz = r.GetDouble(r.GetOrdinal("frequency_hz")),
        StabilityIndex = r.IsDBNull(r.GetOrdinal("stability_index")) ? null : r.GetDouble(r.GetOrdinal("stability_index")),
        QualityGrade = (QualityGrade)r.GetInt32(r.GetOrdinal("quality_grade")),
        QualityFlags = (uint)r.GetInt64(r.GetOrdinal("quality_flags")),
        ResultStatus = (ResultStatus)r.GetInt32(r.GetOrdinal("result_status")),
        MeasuredAtDevice = Sql.Tr(r.GetString(r.GetOrdinal("measured_at_device"))),
        DeviceTimeValid = r.GetInt32(r.GetOrdinal("device_time_valid")) != 0,
        ReceivedAtPc = Sql.Tr(r.GetString(r.GetOrdinal("received_at_pc"))),
        SyncedAt = Sql.Td(PatientRepository.GetNullableString(r, "synced_at")),
        FirmwareVersion = r.GetString(r.GetOrdinal("firmware_version")),
        AlgorithmVersion = r.GetString(r.GetOrdinal("algorithm_version")),
        CalibrationVersion = r.GetString(r.GetOrdinal("calibration_version")),
        ProbeProfileId = r.IsDBNull(r.GetOrdinal("probe_profile_id")) ? null : (ushort)r.GetInt32(r.GetOrdinal("probe_profile_id")),
        SampleCount = r.IsDBNull(r.GetOrdinal("sample_count")) ? null : r.GetInt32(r.GetOrdinal("sample_count")),
        CreatedAt = Sql.Tr(r.GetString(r.GetOrdinal("created_at"))),
        VoidedAt = Sql.Td(PatientRepository.GetNullableString(r, "voided_at")),
        VoidReason = PatientRepository.GetNullableString(r, "void_reason"),
    };
}
