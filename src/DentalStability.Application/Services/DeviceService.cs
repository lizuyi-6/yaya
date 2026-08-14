using DentalStability.Application.Abstractions;
using DentalStability.Device;
using DentalStability.Device.Mock;
using DentalStability.Domain;
using DentalStability.Protocol;

namespace DentalStability.Application.Services;

public sealed record DeviceTimeInfo(bool Valid, long OffsetMs);

public sealed record WaveformTransferResult(string DeviceUid, long RecordSeq, bool Complete, string? StoredPath);

public interface IDeviceService
{
    DeviceClient? Client { get; }
    DeviceClientState State { get; }
    DeviceInfoPayload? CurrentInfo { get; }
    DeviceStatusPayload? CurrentStatus { get; }
    DeviceTimeInfo? TimeInfo { get; }

    Task ConnectMockAsync(MockDeviceConfig? config = null, CancellationToken ct = default);
    Task DisconnectAsync(CancellationToken ct = default);
    Task TriggerOfflineMeasurementAsync(CancellationToken ct = default);
    Task ArmSessionAsync(MeasurementSession session, CancellationToken ct = default);
    Task ClearSessionAsync(CancellationToken ct = default);
    Task<SyncSummary> SyncHistoryAsync(IProgress<SyncProgress>? progress = null, CancellationToken ct = default);
    Task<WaveformTransferResult?> RequestWaveformAsync(long readingId, CancellationToken ct = default);

    event EventHandler? StateChanged;
    event EventHandler<DeviceInfoPayload>? InfoReceived;
    event EventHandler<DeviceStatusPayload>? StatusReceived;
    event EventHandler<SyncOutcome>? ReadingProcessed;
    event EventHandler<MeasureEventPayload>? MeasurementEventReceived;
    event EventHandler<string>? ProtocolIssue;

    /// <summary>Test hook: the underlying mock transport (null when not using a mock).</summary>
    MockTransport? MockLink { get; }
}

/// <summary>
/// Owns the device link: transport + DeviceClient + protocol handling, and feeds
/// measurement records into the sync engine. All BLE specifics stay below this
/// point; the rest of the application only sees this service.
/// </summary>
public sealed class DeviceService : IDeviceService, IAsyncDisposable
{
    private readonly ISyncService _sync;
    private readonly IDeviceRepository _devices;
    private readonly IDeviceSyncStateRepository _syncStates;
    private readonly IWaveformAttachmentRepository _waveforms;
    private readonly IReadingRepository _readings;
    private readonly IAuditService _audit;
    private readonly IClock _clock;
    private readonly string _waveformDir;

    private DeviceClient? _client;
    private MockDeviceCore? _mockCore;
    private MockTransport? _mockTransport;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _disposed;

    public DeviceService(
        ISyncService sync,
        IDeviceRepository devices,
        IDeviceSyncStateRepository syncStates,
        IWaveformAttachmentRepository waveforms,
        IReadingRepository readings,
        IAuditService audit,
        IClock clock,
        string waveformDir)
    {
        _sync = sync;
        _devices = devices;
        _syncStates = syncStates;
        _waveforms = waveforms;
        _readings = readings;
        _audit = audit;
        _clock = clock;
        _waveformDir = waveformDir;
    }

    public DeviceClient? Client => _client;
    public DeviceClientState State => _client?.State ?? DeviceClientState.Disconnected;
    public DeviceInfoPayload? CurrentInfo { get; private set; }
    public DeviceStatusPayload? CurrentStatus { get; private set; }
    public DeviceTimeInfo? TimeInfo { get; private set; }
    public MockTransport? MockLink => _mockTransport;

    public event EventHandler? StateChanged;
    public event EventHandler<DeviceInfoPayload>? InfoReceived;
    public event EventHandler<DeviceStatusPayload>? StatusReceived;
    public event EventHandler<SyncOutcome>? ReadingProcessed;
    public event EventHandler<MeasureEventPayload>? MeasurementEventReceived;
    public event EventHandler<string>? ProtocolIssue;

    // ---------------------------------------------------------------- connection

    public async Task ConnectMockAsync(MockDeviceConfig? config = null, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_client is not null)
            {
                _client.StateChanged -= OnStateChanged;
                _client.MessageReceived -= OnMessage;
                _client.DecodeIssue -= OnDecodeIssue;
                await _client.DisposeAsync();
            }
            _mockCore?.Dispose();
            _mockTransport?.Dispose();

            _mockCore = new MockDeviceCore(config ?? new MockDeviceConfig());
            _mockTransport = new MockTransport(_mockCore);
            _client = new DeviceClient(_mockTransport, new DeviceClientOptions
            {
                AutoReconnect = true,
                ClientName = "DentalStability PC",
            });
            _client.StateChanged += OnStateChanged;
            _client.MessageReceived += OnMessage;
            _client.DecodeIssue += OnDecodeIssue;
            _client.Reconnected += async (_, _) => await SyncTimeSafeAsync();

            await _client.ConnectAsync(ct);
            await SyncTimeSafeAsync();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_client is not null)
            {
                _client.StateChanged -= OnStateChanged;
                _client.MessageReceived -= OnMessage;
                _client.DecodeIssue -= OnDecodeIssue;
                await _client.DisposeAsync();
                _client = null;
            }
            _mockCore?.Dispose();
            _mockCore = null;
            _mockTransport?.Dispose();
            _mockTransport = null;
            CurrentInfo = null;
            CurrentStatus = null;
            TimeInfo = null;
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task TriggerOfflineMeasurementAsync(CancellationToken ct = default)
    {
        if (_mockCore is null)
            throw new InvalidOperationException("Only available with the mock device.");
        _mockCore.TriggerOfflineMeasurement();
        return Task.CompletedTask;
    }

    /// <summary>Arm a session on the device (PRD §19.2): only the opaque token is sent.</summary>
    public async Task ArmSessionAsync(MeasurementSession session, CancellationToken ct = default)
    {
        var client = _client ?? throw new InvalidOperationException("Device is not connected.");
        var token = Convert.FromHexString(session.SessionToken
            ?? throw new InvalidOperationException("Session has no token."));
        await client.SendAsync(MessageType.SessionArm, new SessionArmPayload(token, 0), FrameFlags.Request, ct);
        session.Arm(session.SessionToken!, client.DeviceUid ?? "");
    }

    public async Task ClearSessionAsync(CancellationToken ct = default)
    {
        var client = _client ?? throw new InvalidOperationException("Device is not connected.");
        await client.SendAsync(MessageType.SessionClear, new SessionClearPayload(Array.Empty<byte>()), FrameFlags.Request, ct);
    }

    private async Task SyncTimeSafeAsync()
    {
        if (_client is null || _client.State is not (DeviceClientState.Ready or DeviceClientState.Measuring))
            return;
        try
        {
            await _client.SendAsync(MessageType.TimeSync,
                new TimeSyncPayload(TimeSyncDirection.PcToDevice, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), true),
                FrameFlags.Request);
        }
        catch (Exception ex) when (ex is TransportDisconnectedException or ObjectDisposedException)
        {
            // Link went away; the reconnect path will retry.
        }
    }

    // ---------------------------------------------------------------- message handling

    private async void OnMessage(object? sender, DeviceMessageReceivedEventArgs e)
    {
        try
        {
            switch (e.Message.Payload)
            {
                case DeviceInfoPayload info:
                    CurrentInfo = info;
                    await _devices.UpsertAsync(new Domain.Device
                    {
                        DeviceUid = info.DeviceUid,
                        DeviceSn = info.DeviceSn,
                        DeviceName = _client?.DeviceName,
                        HardwareVersion = info.HardwareVersion,
                        FirmwareVersion = info.FirmwareVersion,
                        AlgorithmVersion = info.AlgorithmVersion,
                        CalibrationVersion = info.CalibrationVersion,
                        ProtocolVersion = info.ProtocolVersion,
                        CapabilityFlags = info.CapabilityFlags,
                        LastSeenAt = _clock.UtcNow,
                    });
                    InfoReceived?.Invoke(this, info);
                    break;

                case DeviceStatusPayload status:
                {
                    CurrentStatus = status;
                    var uid = CurrentInfo?.DeviceUid ?? _client?.DeviceUid;
                    if (uid is not null)
                    {
                        await _syncStates.UpsertAsync(new DeviceSyncState
                        {
                            DeviceUid = uid,
                            UnsyncedCount = status.UnsyncedRecordCount,
                            UpdatedAt = _clock.UtcNow,
                        });
                    }
                    StatusReceived?.Invoke(this, status);
                    break;
                }

                case MeasureResultPayload measure:
                {
                    if (_client is null) break;
                    var outcome = await _sync.ProcessMeasureResultAsync(measure, _clock.UtcNow, _client);
                    ReadingProcessed?.Invoke(this, outcome);
                    break;
                }

                case TimeSyncPayload { Direction: TimeSyncDirection.DeviceToPc } ts:
                {
                    var offset = new DateTimeOffset(_clock.UtcNow).ToUnixTimeMilliseconds() - ts.EpochMs;
                    TimeInfo = new DeviceTimeInfo(ts.TimeValid, offset);
                    break;
                }

                case MeasureEventPayload mev:
                    MeasurementEventReceived?.Invoke(this, mev);
                    break;

                case ErrorPayload err:
                    ProtocolIssue?.Invoke(this, $"Device error {err.ErrorCode}: {err.Message}");
                    break;

                case null:
                    // Unknown / future message type (PRD §10.2): surface it, never crash.
                    ProtocolIssue?.Invoke(this, $"收到未知消息类型 0x{(byte)e.Message.Type:X2}（已忽略）");
                    break;
            }
        }
        catch (Exception ex)
        {
            // A handler failure must never kill the device pipeline.
            ProtocolIssue?.Invoke(this, $"Handler failure for {e.Message.Type}: {ex.Message}");
        }
    }

    private void OnDecodeIssue(object? sender, DeviceDecodeIssueEventArgs e) =>
        ProtocolIssue?.Invoke(this, $"{e.Issue.Kind}: {e.Issue.Description}");

    private void OnStateChanged(object? sender, DeviceClientStateChangedEventArgs e) =>
        StateChanged?.Invoke(this, EventArgs.Empty);

    // ---------------------------------------------------------------- history sync

    public async Task<SyncSummary> SyncHistoryAsync(IProgress<SyncProgress>? progress = null, CancellationToken ct = default)
    {
        var client = _client ?? throw new InvalidOperationException("Device is not connected.");
        var expectedTotal = CurrentStatus?.UnsyncedRecordCount is { } n and > 0 ? (int?)n : null;
        var summary = await _sync.SyncHistoryAsync(client, expectedTotal, progress, ct);
        await _audit.LogAsync("device_sync", "device", client.DeviceUid ?? "?",
            AuditResult.Success, $"inserted={summary.Inserted} duplicates={summary.Duplicates} rejected={summary.Rejected}", ct);
        return summary;
    }

    // ---------------------------------------------------------------- waveform (P1)

    public async Task<WaveformTransferResult?> RequestWaveformAsync(long readingId, CancellationToken ct = default)
    {
        var client = _client ?? throw new InvalidOperationException("Device is not connected.");
        var reading = await GetReadingAsync(readingId, ct);

        var collector = new WaveformCollector();
        EventHandler<DeviceMessageReceivedEventArgs> handler = (_, e) =>
        {
            if (e.Message.Payload is WaveformChunkPayload chunk &&
                chunk.DeviceUid == reading.DeviceUid && chunk.RecordSeq == (ulong)reading.RecordSeq)
                collector.Add(chunk);
        };
        client.MessageReceived += handler;
        try
        {
            await client.SendAsync(MessageType.WaveformRequest,
                new WaveformRequestPayload(reading.DeviceUid, (ulong)reading.RecordSeq), FrameFlags.Request, ct);
            var result = await collector.WaitAsync(TimeSpan.FromSeconds(5), ct);

            Directory.CreateDirectory(_waveformDir);
            string path = Path.Combine(_waveformDir, $"{reading.DeviceUid}_{reading.RecordSeq}_waveform.bin");
            await File.WriteAllBytesAsync(path, result.Samples, ct);

            var attachment = await _waveforms.GetByRecordAsync(reading.DeviceUid, reading.RecordSeq, ct)
                ?? new WaveformAttachment
                {
                    DeviceUid = reading.DeviceUid,
                    RecordSeq = reading.RecordSeq,
                    ReadingId = readingId,
                };
            attachment.SampleCount = result.Samples.Length / Math.Max(1, result.BitDepth / 8);
            attachment.SampleRateHz = result.SampleRateHz;
            attachment.BitDepth = result.BitDepth;
            attachment.TotalChunks = result.TotalChunks;
            attachment.Status = result.Complete
                ? WaveformAttachmentStatus.Complete
                : WaveformAttachmentStatus.Interrupted;
            attachment.StoredPath = path;
            attachment.FileName = Path.GetFileName(path);
            attachment.CompletedAt = _clock.UtcNow;
            if (attachment.Id == 0)
                await _waveforms.CreateAsync(attachment, ct);
            else
                await _waveforms.UpdateAsync(attachment, ct);

            return new WaveformTransferResult(reading.DeviceUid, reading.RecordSeq, result.Complete, path);
        }
        finally
        {
            client.MessageReceived -= handler;
        }
    }

    private async Task<MeasurementReading> GetReadingAsync(long id, CancellationToken ct) =>
        await _readings.GetByIdAsync(id, ct) ?? throw new InvalidOperationException("Reading not found.");

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await DisconnectAsync();
        _gate.Dispose();
    }
}

internal sealed class WaveformCollector
{
    private readonly List<byte[]> _chunks = new();
    private readonly TaskCompletionSource<CollectedWaveform> _tcs =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _totalChunks;
    private int _sampleRate;
    private int _bitDepth;
    private bool _finished;

    public void Add(WaveformChunkPayload chunk)
    {
        if (_finished) return;
        lock (_chunks)
        {
            _totalChunks = chunk.TotalChunks;
            _sampleRate = (int)chunk.SampleRateHz;
            _bitDepth = chunk.BitDepth;
            _chunks.Add(chunk.Samples);
            if (chunk.ChunkIndex == chunk.TotalChunks - 1)
            {
                _finished = true;
                _tcs.TrySetResult(Build(true));
            }
        }
    }

    public async Task<CollectedWaveform> WaitAsync(TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            return await _tcs.Task.WaitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            lock (_chunks)
            {
                _finished = true;
                // Transfer interrupted (PRD §20.1 scenario 19): return what we have.
                return Build(false);
            }
        }
    }

    private CollectedWaveform Build(bool complete)
    {
        int total = _chunks.Sum(c => c.Length);
        var all = new byte[total];
        int pos = 0;
        foreach (var c in _chunks)
        {
            c.CopyTo(all, pos);
            pos += c.Length;
        }
        return new CollectedWaveform(complete, all, _totalChunks, _sampleRate, _bitDepth);
    }
}

internal sealed record CollectedWaveform(bool Complete, byte[] Samples, int TotalChunks, int SampleRateHz, int BitDepth);
