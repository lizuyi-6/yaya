using DentalStability.Application.Abstractions;
using DentalStability.Application.Services;
using DentalStability.Device.Mock;
using DentalStability.Domain;
using DentalStability.Infrastructure.Backup;
using DentalStability.Infrastructure.Persistence;
using DentalStability.Infrastructure.Persistence.Repositories;
using DentalStability.Infrastructure.Reporting;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DentalStability.Integration.Tests;

/// <summary>
/// Wires the exact same service stack the Desktop app uses (App.xaml.cs
/// composition, without the DI container) against a real SQLite database.
/// </summary>
public sealed class IntegrationTestEnvironment : IAsyncLifetime
{
    public string Dir { get; } = Path.Combine(Path.GetTempPath(), "dst-integration-tests", Guid.NewGuid().ToString("N"));

    public SqliteConnectionFactory Db { get; private set; } = null!;
    public ITransactionFactory Tx { get; private set; } = null!;
    public IAuditService Audit { get; private set; } = null!;
    public IPatientService Patients { get; private set; } = null!;
    public ISessionService Sessions { get; private set; } = null!;
    public ISyncService Sync { get; private set; } = null!;
    public IDeviceService Devices { get; private set; } = null!;
    public IAuthService Auth { get; private set; } = null!;
    public AppSession Session { get; private set; } = null!;
    public IReadingRepository Readings { get; private set; } = null!;
    public IAuditLogRepository AuditRepo { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        Db = new SqliteConnectionFactory(Dir);
        await new DatabaseInitializer(Db).MigrateAsync();
        Tx = new SqliteTransactionFactory(Db);
        Readings = new ReadingRepository(Db);
        var sessions = new SessionRepository(Db);
        var devices = new DeviceRepository(Db);
        var syncStates = new DeviceSyncStateRepository(Db);
        var waveforms = new WaveformAttachmentRepository(Db);
        var patients = new PatientRepository(Db);
        var sites = new ImplantSiteRepository(Db);
        AuditRepo = new AuditLogRepository(Db);
        var configs = new SystemConfigRepository(Db);
        var clock = new SystemClock();

        Session = new AppSession();
        Audit = new AuditService(AuditRepo, Session, clock);
        Sessions = new SessionService(sessions, Audit, clock);
        Sync = new SyncService(Tx, Readings, sessions, Sessions, syncStates, Audit, clock);
        Patients = new PatientService(patients, sites, Audit, Session);
        Devices = new DeviceService(Sync, devices, syncStates, waveforms, Readings, Audit, clock,
            Path.Combine(Dir, "waveforms"));
        Auth = new AuthService(new UserRepository(Db), Audit, Session);
        await Auth.EnsureSeedAsync();
    }

    public Task DisposeAsync()
    {
        try { (Devices as IAsyncDisposable)?.DisposeAsync().AsTask().Wait(1000); }
        catch { /* best effort */ }
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(Dir, true); } catch { }
        return Task.CompletedTask;
    }
}
