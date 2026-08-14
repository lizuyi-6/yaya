namespace DentalStability.Infrastructure.Persistence;

/// <summary>
/// Versioned schema (migration 1 = full V0.1 schema). DateTime columns are stored
/// as ISO-8601 UTC round-trip strings ("o" format), which sort chronologically.
/// Core constraints: UNIQUE(device_uid, record_seq) on measurement_readings,
/// UNIQUE(patient_no), UNIQUE(device_uid) on devices, UNIQUE(session_token).
/// </summary>
public static class Schema
{
    public const int LatestVersion = 1;

    public static readonly IReadOnlyDictionary<int, string> Migrations = new Dictionary<int, string>
    {
        [1] = """
        CREATE TABLE IF NOT EXISTS schema_migrations (
            version INTEGER NOT NULL PRIMARY KEY,
            applied_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS users (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            username TEXT NOT NULL UNIQUE,
            display_name TEXT NOT NULL,
            role INTEGER NOT NULL,
            password_hash TEXT NOT NULL,
            password_salt TEXT NOT NULL,
            is_active INTEGER NOT NULL DEFAULT 1,
            created_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS patients (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            patient_no TEXT NOT NULL UNIQUE,
            name TEXT NOT NULL,
            sex INTEGER NOT NULL DEFAULT 0,
            birth_date TEXT NULL,
            contact TEXT NULL,
            attending_doctor TEXT NULL,
            note TEXT NULL,
            archived_at TEXT NULL,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_patients_name ON patients(name);

        CREATE TABLE IF NOT EXISTS implant_sites (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            patient_id INTEGER NOT NULL REFERENCES patients(id),
            fdi_tooth TEXT NOT NULL,
            implant_system TEXT NULL,
            implant_model TEXT NULL,
            diameter_mm REAL NULL,
            length_mm REAL NULL,
            implanted_on TEXT NULL,
            probe_type TEXT NULL,
            status INTEGER NOT NULL DEFAULT 0,
            note TEXT NULL,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_sites_patient ON implant_sites(patient_id);

        CREATE TABLE IF NOT EXISTS measurement_sessions (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            site_id INTEGER NOT NULL REFERENCES implant_sites(id),
            operator_id INTEGER NULL,
            device_uid TEXT NULL,
            level INTEGER NOT NULL DEFAULT 0,
            status INTEGER NOT NULL DEFAULT 0,
            session_token TEXT NULL UNIQUE,
            started_at TEXT NOT NULL,
            finished_at TEXT NULL,
            note TEXT NULL,
            voided_at TEXT NULL,
            void_reason TEXT NULL,
            created_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_sessions_site ON measurement_sessions(site_id);

        CREATE TABLE IF NOT EXISTS measurement_readings (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            device_uid TEXT NOT NULL,
            record_seq INTEGER NOT NULL,
            session_id INTEGER NULL,
            orientation INTEGER NOT NULL DEFAULT 0,
            frequency_hz REAL NOT NULL,
            stability_index REAL NULL,
            quality_grade INTEGER NOT NULL DEFAULT 0,
            quality_flags INTEGER NOT NULL DEFAULT 0,
            result_status INTEGER NOT NULL DEFAULT 0,
            measured_at_device TEXT NOT NULL,
            device_time_valid INTEGER NOT NULL DEFAULT 0,
            received_at_pc TEXT NOT NULL,
            synced_at TEXT NULL,
            firmware_version TEXT NOT NULL,
            algorithm_version TEXT NOT NULL,
            calibration_version TEXT NOT NULL,
            probe_profile_id INTEGER NULL,
            sample_count INTEGER NULL,
            created_at TEXT NOT NULL,
            voided_at TEXT NULL,
            void_reason TEXT NULL,
            UNIQUE(device_uid, record_seq)
        );
        CREATE INDEX IF NOT EXISTS ix_readings_session ON measurement_readings(session_id);
        CREATE INDEX IF NOT EXISTS ix_readings_measured ON measurement_readings(measured_at_device);
        CREATE INDEX IF NOT EXISTS ix_readings_device ON measurement_readings(device_uid);

        CREATE TABLE IF NOT EXISTS waveform_attachments (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            device_uid TEXT NOT NULL,
            record_seq INTEGER NULL,
            reading_id INTEGER NULL,
            sample_count INTEGER NOT NULL DEFAULT 0,
            sample_rate_hz INTEGER NOT NULL DEFAULT 0,
            bit_depth INTEGER NOT NULL DEFAULT 0,
            total_chunks INTEGER NOT NULL DEFAULT 0,
            sha256 TEXT NULL,
            file_name TEXT NULL,
            stored_path TEXT NULL,
            status INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL,
            completed_at TEXT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_waveforms_record ON waveform_attachments(device_uid, record_seq);

        CREATE TABLE IF NOT EXISTS devices (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            device_uid TEXT NOT NULL UNIQUE,
            device_sn TEXT NULL,
            device_name TEXT NULL,
            hardware_version TEXT NULL,
            firmware_version TEXT NULL,
            algorithm_version TEXT NULL,
            calibration_version TEXT NULL,
            protocol_version INTEGER NULL,
            capability_flags INTEGER NULL,
            last_seen_at TEXT NULL,
            notes TEXT NULL,
            created_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS device_sync_states (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            device_uid TEXT NOT NULL UNIQUE,
            last_synced_seq INTEGER NULL,
            last_sync_at TEXT NULL,
            unsynced_count INTEGER NULL,
            updated_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS reports (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            title TEXT NOT NULL,
            template_version TEXT NOT NULL,
            generated_at TEXT NOT NULL,
            generated_by_user_id INTEGER NULL,
            related_reading_ids TEXT NULL,
            file_path TEXT NULL,
            file_hash TEXT NULL
        );

        CREATE TABLE IF NOT EXISTS audit_logs (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            user_id INTEGER NULL,
            username TEXT NOT NULL,
            action TEXT NOT NULL,
            object_type TEXT NOT NULL,
            object_id TEXT NULL,
            timestamp TEXT NOT NULL,
            result INTEGER NOT NULL DEFAULT 0,
            details TEXT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_audit_timestamp ON audit_logs(timestamp);
        CREATE INDEX IF NOT EXISTS ix_audit_action ON audit_logs(action);

        CREATE TABLE IF NOT EXISTS system_configs (
            key TEXT NOT NULL PRIMARY KEY,
            value TEXT NULL,
            updated_at TEXT NOT NULL,
            updated_by TEXT NULL
        );
        """,
    };
}
