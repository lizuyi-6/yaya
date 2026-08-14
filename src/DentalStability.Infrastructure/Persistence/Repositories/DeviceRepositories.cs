using DentalStability.Application.Abstractions;
using DentalStability.Domain;
using Microsoft.Data.Sqlite;

namespace DentalStability.Infrastructure.Persistence.Repositories;

public sealed class DeviceRepository : IDeviceRepository
{
    private readonly SqliteConnectionFactory _factory;

    public DeviceRepository(SqliteConnectionFactory factory) => _factory = factory;

    public async Task<Domain.Device?> GetByUidAsync(string uid, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM devices WHERE device_uid = $u;";
        Sql.P(cmd, "$u", uid);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? Map(reader) : null;
    }

    public async Task<List<Domain.Device>> GetAllAsync(CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM devices ORDER BY last_seen_at DESC;";
        var list = new List<Domain.Device>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) list.Add(Map(reader));
        return list;
    }

    public async Task<long> UpsertAsync(Domain.Device device, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO devices (device_uid, device_sn, device_name, hardware_version, firmware_version,
                                 algorithm_version, calibration_version, protocol_version, capability_flags,
                                 last_seen_at, notes, created_at)
            VALUES ($u, $sn, $n, $hw, $fw, $av, $cv, $pv, $cf, $seen, $notes, $c)
            ON CONFLICT(device_uid) DO UPDATE SET
                device_sn=excluded.device_sn, device_name=excluded.device_name,
                hardware_version=excluded.hardware_version, firmware_version=excluded.firmware_version,
                algorithm_version=excluded.algorithm_version, calibration_version=excluded.calibration_version,
                protocol_version=excluded.protocol_version, capability_flags=excluded.capability_flags,
                last_seen_at=excluded.last_seen_at;
            SELECT id FROM devices WHERE device_uid = $u;
            """;
        Sql.P(cmd, "$u", device.DeviceUid);
        Sql.P(cmd, "$sn", device.DeviceSn);
        Sql.P(cmd, "$n", device.DeviceName);
        Sql.P(cmd, "$hw", device.HardwareVersion);
        Sql.P(cmd, "$fw", device.FirmwareVersion);
        Sql.P(cmd, "$av", device.AlgorithmVersion);
        Sql.P(cmd, "$cv", device.CalibrationVersion);
        Sql.P(cmd, "$pv", device.ProtocolVersion);
        Sql.P(cmd, "$cf", device.CapabilityFlags);
        Sql.P(cmd, "$seen", device.LastSeenAt.HasValue ? Sql.D(device.LastSeenAt.Value) : null);
        Sql.P(cmd, "$notes", device.Notes);
        Sql.P(cmd, "$c", Sql.D(device.CreatedAt));
        var id = await cmd.ExecuteScalarAsync(ct);
        device.Id = Convert.ToInt64(id!);
        return device.Id;
    }

    internal static Domain.Device Map(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(r.GetOrdinal("id")),
        DeviceUid = r.GetString(r.GetOrdinal("device_uid")),
        DeviceSn = PatientRepository.GetNullableString(r, "device_sn"),
        DeviceName = PatientRepository.GetNullableString(r, "device_name"),
        HardwareVersion = PatientRepository.GetNullableString(r, "hardware_version"),
        FirmwareVersion = PatientRepository.GetNullableString(r, "firmware_version"),
        AlgorithmVersion = PatientRepository.GetNullableString(r, "algorithm_version"),
        CalibrationVersion = PatientRepository.GetNullableString(r, "calibration_version"),
        ProtocolVersion = r.IsDBNull(r.GetOrdinal("protocol_version")) ? null : (byte)r.GetInt32(r.GetOrdinal("protocol_version")),
        CapabilityFlags = r.IsDBNull(r.GetOrdinal("capability_flags")) ? null : (uint)r.GetInt64(r.GetOrdinal("capability_flags")),
        LastSeenAt = Sql.Td(PatientRepository.GetNullableString(r, "last_seen_at")),
        Notes = PatientRepository.GetNullableString(r, "notes"),
        CreatedAt = Sql.Tr(r.GetString(r.GetOrdinal("created_at"))),
    };
}

public sealed class DeviceSyncStateRepository : IDeviceSyncStateRepository
{
    private readonly SqliteConnectionFactory _factory;

    public DeviceSyncStateRepository(SqliteConnectionFactory factory) => _factory = factory;

    public async Task<DeviceSyncState?> GetAsync(string deviceUid, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM device_sync_states WHERE device_uid = $u;";
        Sql.P(cmd, "$u", deviceUid);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? Map(reader) : null;
    }

    public async Task UpsertAsync(DeviceSyncState state, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO device_sync_states (device_uid, last_synced_seq, last_sync_at, unsynced_count, updated_at)
            VALUES ($u, $seq, $at, $count, $upd)
            ON CONFLICT(device_uid) DO UPDATE SET
                last_synced_seq=excluded.last_synced_seq,
                last_sync_at=excluded.last_sync_at,
                unsynced_count=excluded.unsynced_count,
                updated_at=excluded.updated_at;
            """;
        Sql.P(cmd, "$u", state.DeviceUid);
        Sql.P(cmd, "$seq", state.LastSyncedSeq);
        Sql.P(cmd, "$at", state.LastSyncAt.HasValue ? Sql.D(state.LastSyncAt.Value) : null);
        Sql.P(cmd, "$count", state.UnsyncedCount);
        Sql.P(cmd, "$upd", Sql.D(state.UpdatedAt));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    internal static DeviceSyncState Map(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(r.GetOrdinal("id")),
        DeviceUid = r.GetString(r.GetOrdinal("device_uid")),
        LastSyncedSeq = r.IsDBNull(r.GetOrdinal("last_synced_seq")) ? null : r.GetInt64(r.GetOrdinal("last_synced_seq")),
        LastSyncAt = Sql.Td(PatientRepository.GetNullableString(r, "last_sync_at")),
        UnsyncedCount = r.IsDBNull(r.GetOrdinal("unsynced_count")) ? null : r.GetInt64(r.GetOrdinal("unsynced_count")),
        UpdatedAt = Sql.Tr(r.GetString(r.GetOrdinal("updated_at"))),
    };
}
