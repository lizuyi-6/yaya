using System.Text;
using DentalStability.Application.Abstractions;
using DentalStability.Application.Services;
using DentalStability.Device.Mock;
using DentalStability.Domain;
using DentalStability.Protocol;
using Xunit;

namespace DentalStability.Integration.Tests;

public class ClosedLoopTests : IAsyncLifetime
{
    private readonly IntegrationTestEnvironment _env = new();

    public Task InitializeAsync() => _env.InitializeAsync();
    public Task DisposeAsync() => _env.DisposeAsync();

    private async Task<(Patient Patient, ImplantSite Site)> CreatePatientAndSiteAsync(string name)
    {
        var patient = await _env.Patients.CreateAsync(new Patient { PatientNo = "IT-" + Guid.NewGuid().ToString("N")[..6], Name = name });
        var site = await _env.Patients.CreateSiteAsync(new ImplantSite { PatientId = patient.Id, FdiTooth = "36" });
        return (patient, site);
    }

    [Fact]
    public async Task FullClosedLoop_WithoutHardware()
    {
        // SC-03 / AC-01: patient → site → session → arm → measurement → DB → ACK →
        // history → trend, all through the mock device.
        var (patient, site) = await CreatePatientAndSiteAsync("闭环测试患者");
        await _env.Devices.ConnectMockAsync(new MockDeviceConfig { MeasurementsPerArm = 1 });

        var session = await _env.Sessions.CreateSessionAsync(site.Id, null, _env.Devices.Client?.DeviceUid);

        var outcomeTcs = new TaskCompletionSource<SyncOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        _env.Devices.ReadingProcessed += (_, outcome) => outcomeTcs.TrySetResult(outcome);

        await _env.Devices.ArmSessionAsync(session);
        var outcome = await outcomeTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(SyncResultKind.Inserted, outcome.Kind);
        Assert.True(outcome.AckSent);

        // Reading is durable and linked to the session (via the opaque token).
        var readings = await _env.Sync.GetReadingsBySessionAsync(session.Id);
        var reading = Assert.Single(readings);
        Assert.Equal(session.Id, reading.SessionId);
        Assert.Equal(site.Id, session.SiteId); // site linkage is by construction

        // Device considers the record synced (ACK received).
        Assert.Equal(0, _env.Devices.MockLink!.DeviceCore.UnsyncedCount);

        // History query by site works.
        var history = await _env.Sync.GetHistoryAsync(new HistoryFilter(SiteId: site.Id));
        Assert.Contains(history, r => r.Id == reading.Id);

        // Trend series contains the measurement.
        var trend = await _env.Sync.GetTrendAsync(site.Id);
        Assert.Contains(trend, t => t.ReadingId == reading.Id && t.FrequencyHz > 0);

        // Audit trail: patient_create + measurement_save exist.
        var audit = await _env.Audit.QueryAsync(limit: 100);
        Assert.Contains(audit, a => a.Action == "patient_create");
        Assert.Contains(audit, a => a.Action == "measurement_save");
    }

    [Fact]
    public async Task SameRecordSent10Times_OnlyOneRow()
    {
        // AC-02: the same (device_uid, record_seq) delivered 10 times → 1 row.
        await _env.Devices.ConnectMockAsync();
        var (_, site) = await CreatePatientAndSiteAsync("重复测试患者");
        var session = await _env.Sessions.CreateSessionAsync(site.Id, null, _env.Devices.Client?.DeviceUid);

        var done = new TaskCompletionSource<SyncOutcome?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _env.Devices.ReadingProcessed += (_, o) => done.TrySetResult(o);
        await _env.Devices.ArmSessionAsync(session);
        var first = await done.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var reading = Assert.Single(await _env.Sync.GetReadingsBySessionAsync(session.Id));
        var payload = new MeasureResultPayload(
            Convert.FromHexString(session.SessionToken!),
            reading.DeviceUid, (ulong)reading.RecordSeq, 1_700_000_000_000, true,
            Protocol.MeasurementOrientation.Unspecified, reading.FrequencyHz, reading.StabilityIndex,
            Protocol.QualityGrade.Good, 0, Protocol.ResultStatus.Valid,
            reading.FirmwareVersion, reading.AlgorithmVersion, reading.CalibrationVersion, 1, 4096, 16);

        for (int i = 0; i < 10; i++)
            await _env.Sync.ProcessMeasureResultAsync(payload, DateTime.UtcNow, _env.Devices.Client!);

        Assert.Equal(1, await _env.Readings.CountAsync());
    }

    [Fact]
    public async Task CrcCorruptedFrame_NeverReachesDatabase()
    {
        // AC-13: a CRC-broken frame must not be persisted and must not crash the client.
        await _env.Devices.ConnectMockAsync();
        var link = _env.Devices.MockLink!;
        int before = await _env.Readings.CountAsync();

        link.Config.CorruptCrcProbability = 1.0; // corrupt every device→PC frame
        await _env.Devices.TriggerOfflineMeasurementAsync();
        await Task.Delay(400);
        Assert.Equal(before, await _env.Readings.CountAsync()); // nothing persisted

        link.Config.CorruptCrcProbability = 0.0; // healthy link again
        await _env.Devices.TriggerOfflineMeasurementAsync();
        await Task.Delay(400);
        Assert.Equal(before + 1, await _env.Readings.CountAsync());
    }

    [Fact]
    public async Task FragmentedDelivery_HalfPackets_Stored()
    {
        // AC-14: frames chopped into tiny chunks still decode.
        await _env.Devices.ConnectMockAsync(new MockDeviceConfig
        {
            Delivery = MockFrameDelivery.Fragmented,
            FragmentSize = 2,
        });
        int before = await _env.Readings.CountAsync();
        await _env.Devices.TriggerOfflineMeasurementAsync();
        await Task.Delay(400);
        Assert.Equal(before + 1, await _env.Readings.CountAsync());
    }

    [Fact]
    public async Task StickyDelivery_MultipleFramesOneChunk_AllStored()
    {
        // AC-15: several frames coalesced into one chunk all decode.
        await _env.Devices.ConnectMockAsync(new MockDeviceConfig
        {
            Delivery = MockFrameDelivery.StickyWindow,
        });
        int before = await _env.Readings.CountAsync();
        await _env.Devices.TriggerOfflineMeasurementAsync();
        await _env.Devices.TriggerOfflineMeasurementAsync();
        await _env.Devices.TriggerOfflineMeasurementAsync();
        await Task.Delay(600);
        Assert.Equal(before + 3, await _env.Readings.CountAsync());
    }

    [Fact]
    public async Task UnknownMessageType_IsIgnoredWithoutCrash()
    {
        await _env.Devices.ConnectMockAsync(new MockDeviceConfig { SendUnknownMessageTypeOnce = true });
        Assert.Equal(Device.DeviceClientState.Ready, _env.Devices.State);
    }

    [Fact]
    public async Task DeviceTimeInvalid_FlagPreserved()
    {
        await _env.Devices.ConnectMockAsync(new MockDeviceConfig { DeviceTimeValid = false });
        var (_, site) = await CreatePatientAndSiteAsync("时间测试患者");
        var session = await _env.Sessions.CreateSessionAsync(site.Id, null, _env.Devices.Client?.DeviceUid);

        var done = new TaskCompletionSource<SyncOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        _env.Devices.ReadingProcessed += (_, o) => done.TrySetResult(o);
        await _env.Devices.ArmSessionAsync(session);
        var outcome = await done.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var reading = await _env.Readings.GetByIdAsync(outcome.ReadingId!.Value);
        Assert.False(reading!.DeviceTimeValid);
        Assert.Equal(reading.ReceivedAtPc, reading.EffectiveTime);
    }
}
