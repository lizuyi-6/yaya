using DentalStability.Application.Abstractions;
using DentalStability.Domain;
using Microsoft.Data.Sqlite;

namespace DentalStability.Infrastructure.Persistence.Repositories;

public sealed class WaveformAttachmentRepository : IWaveformAttachmentRepository
{
    private readonly SqliteConnectionFactory _factory;

    public WaveformAttachmentRepository(SqliteConnectionFactory factory) => _factory = factory;

    public async Task<long> CreateAsync(WaveformAttachment a, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO waveform_attachments (device_uid, record_seq, reading_id, sample_count, sample_rate_hz,
                                              bit_depth, total_chunks, sha256, file_name, stored_path, status,
                                              created_at, completed_at)
            VALUES ($d, $s, $r, $sc, $sr, $bd, $tc, $sha, $fn, $path, $st, $c, $done);
            SELECT last_insert_rowid();
            """;
        Sql.P(cmd, "$d", a.DeviceUid);
        Sql.P(cmd, "$s", a.RecordSeq);
        Sql.P(cmd, "$r", a.ReadingId);
        Sql.P(cmd, "$sc", a.SampleCount);
        Sql.P(cmd, "$sr", a.SampleRateHz);
        Sql.P(cmd, "$bd", a.BitDepth);
        Sql.P(cmd, "$tc", a.TotalChunks);
        Sql.P(cmd, "$sha", a.Sha256);
        Sql.P(cmd, "$fn", a.FileName);
        Sql.P(cmd, "$path", a.StoredPath);
        Sql.P(cmd, "$st", (int)a.Status);
        Sql.P(cmd, "$c", Sql.D(a.CreatedAt));
        Sql.P(cmd, "$done", a.CompletedAt.HasValue ? Sql.D(a.CompletedAt.Value) : null);
        a.Id = Convert.ToInt64((await cmd.ExecuteScalarAsync(ct))!);
        return a.Id;
    }

    public async Task UpdateAsync(WaveformAttachment a, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE waveform_attachments SET sample_count=$sc, sample_rate_hz=$sr, bit_depth=$bd,
                   total_chunks=$tc, sha256=$sha, file_name=$fn, stored_path=$path, status=$st, completed_at=$done
            WHERE id=$id;
            """;
        Sql.P(cmd, "$sc", a.SampleCount);
        Sql.P(cmd, "$sr", a.SampleRateHz);
        Sql.P(cmd, "$bd", a.BitDepth);
        Sql.P(cmd, "$tc", a.TotalChunks);
        Sql.P(cmd, "$sha", a.Sha256);
        Sql.P(cmd, "$fn", a.FileName);
        Sql.P(cmd, "$path", a.StoredPath);
        Sql.P(cmd, "$st", (int)a.Status);
        Sql.P(cmd, "$done", a.CompletedAt.HasValue ? Sql.D(a.CompletedAt.Value) : null);
        Sql.P(cmd, "$id", a.Id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<WaveformAttachment?> GetByRecordAsync(string deviceUid, long recordSeq, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM waveform_attachments WHERE device_uid = $d AND record_seq = $s;";
        Sql.P(cmd, "$d", deviceUid);
        Sql.P(cmd, "$s", recordSeq);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        var a = new WaveformAttachment
        {
            Id = reader.GetInt64(reader.GetOrdinal("id")),
            DeviceUid = reader.GetString(reader.GetOrdinal("device_uid")),
            RecordSeq = reader.IsDBNull(reader.GetOrdinal("record_seq")) ? null : reader.GetInt64(reader.GetOrdinal("record_seq")),
            ReadingId = reader.IsDBNull(reader.GetOrdinal("reading_id")) ? null : reader.GetInt64(reader.GetOrdinal("reading_id")),
            SampleCount = reader.GetInt32(reader.GetOrdinal("sample_count")),
            SampleRateHz = reader.GetInt32(reader.GetOrdinal("sample_rate_hz")),
            BitDepth = reader.GetInt32(reader.GetOrdinal("bit_depth")),
            TotalChunks = reader.GetInt32(reader.GetOrdinal("total_chunks")),
            Sha256 = PatientRepository.GetNullableString(reader, "sha256"),
            FileName = PatientRepository.GetNullableString(reader, "file_name"),
            StoredPath = PatientRepository.GetNullableString(reader, "stored_path"),
            Status = (WaveformAttachmentStatus)reader.GetInt32(reader.GetOrdinal("status")),
            CreatedAt = Sql.Tr(reader.GetString(reader.GetOrdinal("created_at"))),
            CompletedAt = Sql.Td(PatientRepository.GetNullableString(reader, "completed_at")),
        };
        return a;
    }
}

public sealed class ReportRepository : IReportRepository
{
    private readonly SqliteConnectionFactory _factory;

    public ReportRepository(SqliteConnectionFactory factory) => _factory = factory;

    public async Task<long> CreateAsync(Report report, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO reports (title, template_version, generated_at, generated_by_user_id, related_reading_ids, file_path, file_hash)
            VALUES ($t, $tv, $g, $by, $rr, $fp, $fh);
            SELECT last_insert_rowid();
            """;
        Sql.P(cmd, "$t", report.Title);
        Sql.P(cmd, "$tv", report.TemplateVersion);
        Sql.P(cmd, "$g", Sql.D(report.GeneratedAt));
        Sql.P(cmd, "$by", report.GeneratedByUserId);
        Sql.P(cmd, "$rr", report.RelatedReadingIds);
        Sql.P(cmd, "$fp", report.FilePath);
        Sql.P(cmd, "$fh", report.FileHash);
        report.Id = Convert.ToInt64((await cmd.ExecuteScalarAsync(ct))!);
        return report.Id;
    }

    public async Task<List<Report>> GetRecentAsync(int limit, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM reports ORDER BY generated_at DESC LIMIT $l;";
        Sql.P(cmd, "$l", limit);
        var list = new List<Report>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(new Report
            {
                Id = reader.GetInt64(reader.GetOrdinal("id")),
                Title = reader.GetString(reader.GetOrdinal("title")),
                TemplateVersion = reader.GetString(reader.GetOrdinal("template_version")),
                GeneratedAt = Sql.Tr(reader.GetString(reader.GetOrdinal("generated_at"))),
                GeneratedByUserId = reader.IsDBNull(reader.GetOrdinal("generated_by_user_id")) ? null : reader.GetInt64(reader.GetOrdinal("generated_by_user_id")),
                RelatedReadingIds = PatientRepository.GetNullableString(reader, "related_reading_ids"),
                FilePath = PatientRepository.GetNullableString(reader, "file_path"),
                FileHash = PatientRepository.GetNullableString(reader, "file_hash"),
            });
        }
        return list;
    }
}

public sealed class AuditLogRepository : IAuditLogRepository
{
    private readonly SqliteConnectionFactory _factory;

    public AuditLogRepository(SqliteConnectionFactory factory) => _factory = factory;

    public async Task<long> InsertAsync(AuditLog entry, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO audit_logs (user_id, username, action, object_type, object_id, timestamp, result, details)
            VALUES ($u, $un, $a, $ot, $oi, $t, $r, $d);
            SELECT last_insert_rowid();
            """;
        Sql.P(cmd, "$u", entry.UserId);
        Sql.P(cmd, "$un", entry.Username);
        Sql.P(cmd, "$a", entry.Action);
        Sql.P(cmd, "$ot", entry.ObjectType);
        Sql.P(cmd, "$oi", entry.ObjectId);
        Sql.P(cmd, "$t", Sql.D(entry.Timestamp));
        Sql.P(cmd, "$r", (int)entry.Result);
        Sql.P(cmd, "$d", entry.Details);
        entry.Id = Convert.ToInt64((await cmd.ExecuteScalarAsync(ct))!);
        return entry.Id;
    }

    public async Task<List<AuditLog>> QueryAsync(string? action, DateTime? fromUtc, int limit, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT * FROM audit_logs
            WHERE ($a IS NULL OR action = $a)
              AND ($f IS NULL OR timestamp >= $f)
            ORDER BY timestamp DESC LIMIT $l;
            """;
        Sql.P(cmd, "$a", string.IsNullOrWhiteSpace(action) ? null : action);
        Sql.P(cmd, "$f", fromUtc.HasValue ? Sql.D(fromUtc.Value) : null);
        Sql.P(cmd, "$l", limit);
        var list = new List<AuditLog>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(new AuditLog
            {
                Id = reader.GetInt64(reader.GetOrdinal("id")),
                UserId = reader.IsDBNull(reader.GetOrdinal("user_id")) ? null : reader.GetInt64(reader.GetOrdinal("user_id")),
                Username = reader.GetString(reader.GetOrdinal("username")),
                Action = reader.GetString(reader.GetOrdinal("action")),
                ObjectType = reader.GetString(reader.GetOrdinal("object_type")),
                ObjectId = PatientRepository.GetNullableString(reader, "object_id"),
                Timestamp = Sql.Tr(reader.GetString(reader.GetOrdinal("timestamp"))),
                Result = (AuditResult)reader.GetInt32(reader.GetOrdinal("result")),
                Details = PatientRepository.GetNullableString(reader, "details"),
            });
        }
        return list;
    }
}

public sealed class SystemConfigRepository : ISystemConfigRepository
{
    private readonly SqliteConnectionFactory _factory;

    public SystemConfigRepository(SqliteConnectionFactory factory) => _factory = factory;

    public async Task<SystemConfig?> GetAsync(string key, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM system_configs WHERE key = $k;";
        Sql.P(cmd, "$k", key);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? Map(reader) : null;
    }

    public async Task<List<SystemConfig>> GetAllAsync(CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM system_configs ORDER BY key;";
        var list = new List<SystemConfig>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) list.Add(Map(reader));
        return list;
    }

    public async Task SetAsync(SystemConfig config, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO system_configs (key, value, updated_at, updated_by)
            VALUES ($k, $v, $u, $by)
            ON CONFLICT(key) DO UPDATE SET value=excluded.value, updated_at=excluded.updated_at, updated_by=excluded.updated_by;
            """;
        Sql.P(cmd, "$k", config.Key);
        Sql.P(cmd, "$v", config.Value);
        Sql.P(cmd, "$u", Sql.D(config.UpdatedAt));
        Sql.P(cmd, "$by", config.UpdatedBy);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static SystemConfig Map(SqliteDataReader r) => new()
    {
        Key = r.GetString(r.GetOrdinal("key")),
        Value = PatientRepository.GetNullableString(r, "value"),
        UpdatedAt = Sql.Tr(r.GetString(r.GetOrdinal("updated_at"))),
        UpdatedBy = PatientRepository.GetNullableString(r, "updated_by"),
    };
}
