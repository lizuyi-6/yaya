using DentalStability.Application.Services;
using DentalStability.Device.Mock;
using DentalStability.Protocol;
using Xunit;

namespace DentalStability.Sync.Tests;

public class HistorySyncTests : IAsyncLifetime
{
    private readonly SyncTestEnvironment _env = new();

    public Task InitializeAsync() => _env.InitializeAsync();
    public Task DisposeAsync() => _env.DisposeAsync();

    [Fact]
    public async Task Sync1000HistoryRecords_AllInserted_DeviceFullyAcked()
    {
        // AC-05: at least 1000 device history records can be synced.
        await _env.ConnectDeviceAsync(new MockDeviceConfig { InitialUnsyncedHistory = 1000 });

        var progressEvents = new List<SyncProgress>();
        var summary = await _env.Sync.SyncHistoryAsync(_env.Client, 1000,
            new Progress<SyncProgress>(progressEvents.Add));

        Assert.Equal(1000, summary.Inserted);
        Assert.Equal(0, summary.Duplicates);
        Assert.Equal(1000, await _env.Readings.CountAsync());
        Assert.Equal(0, _env.Core.UnsyncedCount);
        Assert.NotEmpty(progressEvents);
        Assert.Equal(1000, progressEvents[^1].Completed);
    }

    [Fact]
    public async Task MultiDevice_SameRecordSeq_NoConflict()
    {
        // AC-07: two devices with identical record_seq must not collide.
        var coreA = new MockDeviceCore(new MockDeviceConfig
        {
            DeviceUid = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
            InitialUnsyncedHistory = 3,
        });
        var coreB = new MockDeviceCore(new MockDeviceConfig
        {
            DeviceUid = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
            InitialUnsyncedHistory = 3,
        });

        await using var clientA = new Device.DeviceClient(new MockTransport(coreA));
        await using var clientB = new Device.DeviceClient(new MockTransport(coreB));
        await clientA.ConnectAsync();
        await clientB.ConnectAsync();

        var sa = await _env.Sync.SyncHistoryAsync(clientA);
        var sb = await _env.Sync.SyncHistoryAsync(clientB);

        Assert.Equal(3, sa.Inserted);
        Assert.Equal(3, sb.Inserted);
        Assert.Equal(6, await _env.Readings.CountAsync());
        // Both devices start at seq 1 — the (device_uid, record_seq) key kept them apart.
    }

    [Fact]
    public async Task PcRestart_ResendAfterPartialSync_NoDuplicates()
    {
        // Scenario 20 / AC-03: PC "restarts" (new client over the same device core);
        // un-ACKed records are re-sent and detected as duplicates.
        var core = new MockDeviceCore(new MockDeviceConfig { InitialUnsyncedHistory = 5 });
        var transport1 = new MockTransport(core);
        await using (var client1 = new Device.DeviceClient(transport1))
        {
            await client1.ConnectAsync();
            // Fail the ACK of the 3rd record so the device keeps it unsynced.
            transport1.FailAckOn(3);
            await _env.Sync.SyncHistoryAsync(client1);
        }
        Assert.Equal(1, core.UnsyncedCount); // one record never acked

        // PC restart: brand-new transport + client, same device flash.
        var transport2 = new MockTransport(core);
        await using var client2 = new Device.DeviceClient(transport2);
        await client2.ConnectAsync();

        var summary = await _env.Sync.SyncHistoryAsync(client2);
        Assert.Equal(0, summary.Inserted);
        Assert.Equal(1, summary.Duplicates);
        Assert.Equal(5, await _env.Readings.CountAsync()); // still 5 — no duplicates
        Assert.Equal(0, core.UnsyncedCount);
    }

    [Fact]
    public async Task SyncHistory_WhenNotConnected_Throws()
    {
        var client = new Device.DeviceClient(new MockTransport(new MockDeviceCore()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _env.Sync.SyncHistoryAsync(client));
    }
}
