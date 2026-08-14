using System.Diagnostics;
using System.Text;
using DentalStability.Application.Services;
using DentalStability.Device.Mock;
using DentalStability.Domain;
using DentalStability.Protocol;
using Xunit;

namespace DentalStability.Integration.Tests;

public class ScenarioTests : IAsyncLifetime
{
    private readonly IntegrationTestEnvironment _env = new();

    public Task InitializeAsync() => _env.InitializeAsync();
    public Task DisposeAsync() => _env.DisposeAsync();

    [Fact]
    public async Task Sync1000HistoryRecords_CompletesWithProgress()
    {
        // SC-06 / AC-05 / AC-06: 1000 offline records sync without blocking (all async),
        // with progress reported to the UI layer.
        await _env.Devices.ConnectMockAsync(new MockDeviceConfig { InitialUnsyncedHistory = 1000 });
        int before = await _env.Readings.CountAsync();

        var progressEvents = new List<SyncProgress>();
        var sw = Stopwatch.StartNew();
        var summary = await _env.Devices.SyncHistoryAsync(new Progress<SyncProgress>(progressEvents.Add));
        sw.Stop();

        Assert.Equal(1000, summary.Inserted);
        Assert.Equal(before + 1000, await _env.Readings.CountAsync());
        Assert.Equal(0, _env.Devices.MockLink!.DeviceCore.UnsyncedCount);
        Assert.NotEmpty(progressEvents);
        Assert.True(sw.ElapsedMilliseconds < 60_000, $"sync took {sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task AckLoss_DeviceResends_RecoveredWithoutDuplicates()
    {
        // Scenario 11: the device misses the ACK → record stays unsynced → resent
        // on the next history sync → duplicate detected → no duplicate row.
        await _env.Devices.ConnectMockAsync(new MockDeviceConfig { DropAckProbability = 1.0 });
        var (_, site) = await CreatePatientSiteAsync("ACK丢失患者");
        var session = await _env.Sessions.CreateSessionAsync(site.Id, null, _env.Devices.Client?.DeviceUid);

        var done = new TaskCompletionSource<SyncOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        _env.Devices.ReadingProcessed += (_, o) => done.TrySetResult(o);
        await _env.Devices.ArmSessionAsync(session);
        var outcome = await done.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(SyncResultKind.Inserted, outcome.Kind);
        Assert.Equal(1, _env.Devices.MockLink!.DeviceCore.UnsyncedCount); // ACK "lost" at device

        // Repair the link and re-sync: the device resends the record.
        _env.Devices.MockLink!.DeviceCore.Config.DropAckProbability = 0.0;
        var summary = await _env.Devices.SyncHistoryAsync();
        Assert.Equal(0, summary.Inserted);
        Assert.Equal(1, summary.Duplicates);
        Assert.Equal(0, _env.Devices.MockLink.DeviceCore.UnsyncedCount);
        Assert.Equal(1, await _env.Readings.CountAsync()); // still exactly one row
    }

    [Fact]
    public async Task WaveformTransferAborted_MarkedInterrupted()
    {
        // Scenario 19: waveform transfer stops mid-way without LastChunk.
        await _env.Devices.ConnectMockAsync();
        await _env.Devices.TriggerOfflineMeasurementAsync();
        await Task.Delay(400);

        var readings = await _env.Readings.GetAllAsync();
        var reading = Assert.Single(readings);
        _env.Devices.MockLink!.DeviceCore.Config.WaveformTransferAbort = true;

        var result = await _env.Devices.RequestWaveformAsync(reading.Id);
        Assert.NotNull(result);
        Assert.False(result!.Complete);
        Assert.True(File.Exists(result.StoredPath));
        Assert.True(new FileInfo(result.StoredPath).Length > 0);
    }

    [Fact]
    public async Task RandomDisconnect_AutoReconnects_ResyncRecovers()
    {
        // Scenarios 9/10: unexpected link drop → DeviceClient auto-reconnects and the
        // un-ACKed record is recovered by a later sync.
        await _env.Devices.ConnectMockAsync();
        await _env.Devices.TriggerOfflineMeasurementAsync();
        await Task.Delay(400);
        Assert.Equal(1, await _env.Readings.CountAsync());

        var link = _env.Devices.MockLink!;
        var states = new List<Device.DeviceClientState>();
        _env.Devices.StateChanged += (_, _) => states.Add(_env.Devices.State);

        link.Config.RandomDisconnectProbability = 1.0; // next delivery drops the link
        await _env.Devices.TriggerOfflineMeasurementAsync();
        await Task.Delay(300); // let the drop happen and the first reconnect attempt start
        link.Config.RandomDisconnectProbability = 0.0; // heal the link

        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (_env.Devices.State != Device.DeviceClientState.Ready && DateTime.UtcNow < deadline)
            await Task.Delay(100);

        Assert.Contains(Device.DeviceClientState.Reconnecting, states);
        Assert.Equal(Device.DeviceClientState.Ready, _env.Devices.State);

        // The dropped record stayed unsynced on the device and now syncs exactly once.
        var summary = await _env.Devices.SyncHistoryAsync();
        Assert.Equal(1, summary.Inserted);
        Assert.Equal(2, await _env.Readings.CountAsync());
    }

    [Fact]
    public async Task PatientPii_NeverReachesDevice()
    {
        // SC-09 / AC-09: patient name must never appear in anything the device stores
        // or receives — only the opaque session token crosses the link.
        const string uniqueName = "张三是PII探针9f3a";
        var (patient, site) = await CreatePatientSiteAsync(uniqueName);
        await _env.Devices.ConnectMockAsync();
        var session = await _env.Sessions.CreateSessionAsync(site.Id, null, _env.Devices.Client?.DeviceUid);

        var done = new TaskCompletionSource<SyncOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        _env.Devices.ReadingProcessed += (_, o) => done.TrySetResult(o);
        await _env.Devices.ArmSessionAsync(session);
        await done.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // The device flash model must not contain the name bytes.
        var nameHex = Convert.ToHexString(Encoding.UTF8.GetBytes(uniqueName));
        foreach (var record in _env.Devices.MockLink!.DeviceCore.SnapshotRecords())
        {
            var payloadHex = Convert.ToHexString(PayloadCodec.Encode(MessageType.MeasureResult, record.ToPayload()));
            Assert.DoesNotContain(nameHex, payloadHex);
            Assert.DoesNotContain(nameHex, Convert.ToHexString(record.SessionToken));
        }

        // The SESSION_ARM payload type carries only the token + flags — nothing else.
        var armProps = typeof(SessionArmPayload).GetProperties().Select(p => p.Name).OrderBy(n => n).ToArray();
        Assert.Equal(new[] { "Flags", "SessionToken" }, armProps);

        // The PC-side patient record is intact (PII lives only on the PC).
        Assert.Equal(uniqueName, (await _env.Patients.GetByIdAsync(patient.Id))!.Name);
    }

    private async Task<(Patient Patient, ImplantSite Site)> CreatePatientSiteAsync(string name)
    {
        var patient = await _env.Patients.CreateAsync(new Patient
        {
            PatientNo = "SC-" + Guid.NewGuid().ToString("N")[..6],
            Name = name,
        });
        var site = await _env.Patients.CreateSiteAsync(new ImplantSite { PatientId = patient.Id, FdiTooth = "46" });
        return (patient, site);
    }
}
