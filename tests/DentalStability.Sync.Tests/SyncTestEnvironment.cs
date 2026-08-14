using DentalStability.Application.Abstractions;
using DentalStability.Application.Services;
using DentalStability.Device;
using DentalStability.Device.Mock;
using DentalStability.Domain;
using DentalStability.Infrastructure.Persistence;
using DentalStability.Infrastructure.Persistence.Repositories;
using DentalStability.Protocol;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DentalStability.Sync.Tests;

/// <summary>
/// Shared test environment: real SQLite in a temp directory + the whole
/// application service stack + a mock device link.
/// </summary>
public sealed class SyncTestEnvironment : IAsyncLifetime
{
    public string Dir { get; } = Path.Combine(Path.GetTempPath(), "dst-sync-tests", Guid.NewGuid().ToString("N"));

    public SqliteConnectionFactory Db { get; private set; } = null!;
    public ITransactionFactory Tx { get; private set; } = null!;
    public IReadingRepository Readings { get; private set; } = null!;
    public ISessionRepository Sessions { get; private set; } = null!;
    public IDeviceSyncStateRepository SyncStates { get; private set; } = null!;
    public IAuditService Audit { get; private set; } = null!;
    public ISessionService SessionService { get; private set; } = null!;
    public ISyncService Sync { get; private set; } = null!;

    public MockDeviceCore Core { get; private set; } = null!;
    public MockTransport Transport { get; private set; } = null!;
    public DeviceClient Client { get; private set; } = null!;

    public long SiteId { get; private set; }

    public async Task InitializeAsync()
    {
        Db = new SqliteConnectionFactory(Dir);
        await new DatabaseInitializer(Db).MigrateAsync();
        Tx = new SqliteTransactionFactory(Db);
        Readings = new ReadingRepository(Db);
        Sessions = new SessionRepository(Db);
        SyncStates = new DeviceSyncStateRepository(Db);
        var auditRepo = new AuditLogRepository(Db);
        var session = new AppSession();
        Audit = new AuditService(auditRepo, session, new SystemClock());
        SessionService = new SessionService(Sessions, Audit, new SystemClock());
        Sync = new SyncService(Tx, Readings, Sessions, SessionService, SyncStates, Audit, new SystemClock());

        // One patient + site for session-scoped tests (FK integrity).
        var patients = new PatientRepository(Db);
        var sites = new ImplantSiteRepository(Db);
        var patient = new Patient { PatientNo = "T-001", Name = "同步测试患者" };
        await patients.CreateAsync(patient);
        var site = new ImplantSite { PatientId = patient.Id, FdiTooth = "36" };
        SiteId = await sites.CreateAsync(site);
    }

    public async Task ConnectDeviceAsync(MockDeviceConfig? config = null)
    {
        Core?.Dispose();
        Transport?.Dispose();
        if (Client is not null) await Client.DisposeAsync();

        Core = new MockDeviceCore(config ?? new MockDeviceConfig());
        Transport = new MockTransport(Core);
        Client = new DeviceClient(Transport);
        await Client.ConnectAsync();
    }

    /// <summary>Create a session in the DB and return it with its token.</summary>
    public async Task<MeasurementSession> CreateSessionAsync(string? token = null)
    {
        var s = await SessionService.CreateSessionAsync(SiteId, null, null);
        return s;
    }

    /// <summary>Arm the device with the session token and wait until the mock produced a record.</summary>
    public async Task<MeasureResultPayload> ArmAndWaitForRecordAsync(MeasurementSession session)
    {
        var token = Convert.FromHexString(session.SessionToken!);
        await Client.SendAsync(Protocol.MessageType.SessionArm, new Protocol.SessionArmPayload(token, 0));

        // Wait for the device to produce and store the measurement.
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (Core.SnapshotRecords().Count == 0 && DateTime.UtcNow < deadline)
            await Task.Delay(20);
        if (Core.SnapshotRecords().Count == 0)
            throw new TimeoutException("Mock device did not produce a measurement.");

        var record = Core.SnapshotRecords()[^1];
        return record.ToPayload();
    }

    public Task DisposeAsync()
    {
        Client?.DisposeAsync().AsTask().Wait(1000);
        Transport?.Dispose();
        Core?.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(Dir, recursive: true); } catch { /* best effort */ }
        return Task.CompletedTask;
    }
}
