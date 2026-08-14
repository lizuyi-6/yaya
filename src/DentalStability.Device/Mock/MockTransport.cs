namespace DentalStability.Device.Mock;

/// <summary>
/// In-process transport that pairs a <see cref="DeviceClient"/> (PC side) with a
/// <see cref="MockDeviceCore"/> (device side). Link-level fault injection lives here:
/// frame fragmentation (half packets), chunk coalescing (sticky packets), CRC
/// corruption, chunk drops, random disconnects and forced send failures.
/// Business-layer code is completely unaware it is not talking to a real BLE link.
/// </summary>
public sealed class MockTransport : IDeviceTransport
{
    private readonly MockDeviceCore _deviceCore;
    private readonly object _gate = new();
    private readonly List<byte[]> _pendingOutbound = new();
    private Timer? _flushTimer;
    private bool _connected;
    private bool _failNextAckSend;
    private int _acksSeen;
    private int _failAckOnOrdinal; // 0 = disabled
    private bool _disposed;

    public MockTransport(MockDeviceCore deviceCore, MockDeviceConfig? config = null)
    {
        _deviceCore = deviceCore ?? throw new ArgumentNullException(nameof(deviceCore));
        Config = config ?? deviceCore.Config;
        _deviceCore.FrameToPc += OnFrameToPc;
    }

    public MockDeviceCore DeviceCore => _deviceCore;

    public MockDeviceConfig Config { get; }

    public string TransportName => "Mock";

    public bool IsConnected
    {
        get { lock (_gate) return _connected; }
    }

    public event EventHandler<TransportDataEventArgs>? DataReceived;
    public event EventHandler? ConnectionLost;

    /// <summary>Make the next SYNC_ACK sent by the PC fail (simulates a link drop right after DB commit, before the ACK reaches the device).</summary>
    public void FailNextAckSend()
    {
        lock (_gate) _failNextAckSend = true;
    }

    /// <summary>Make the Nth SYNC_ACK (1-based) sent by the PC fail.</summary>
    public void FailAckOn(int ordinal)
    {
        lock (_gate) _failAckOnOrdinal = ordinal;
    }

    public Task ConnectAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_connected) return Task.CompletedTask;
            _connected = true;
        }
        return Task.CompletedTask;
    }

    public Task SendAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (!_connected)
                throw new TransportDisconnectedException("Mock transport is not connected.");

            if (IsSyncAck(data.Span))
            {
                _acksSeen++;
                if (_failNextAckSend || _acksSeen == _failAckOnOrdinal)
                {
                    _failNextAckSend = false;
                    _failAckOnOrdinal = 0;
                    throw new TransportDisconnectedException("Simulated link loss while sending SYNC_ACK (after PC commit).");
                }
            }
        }

        // PC → device: feed raw bytes into the device protocol stack.
        _deviceCore.Feed(data);
        return Task.CompletedTask;
    }

    private static bool IsSyncAck(ReadOnlySpan<byte> data)
    {
        // Cheap frame sniff: SOF + version + type; only used for fault injection.
        return data.Length >= 4 &&
               data[0] == Protocol.ProtocolConstants.SofByte1 &&
               data[1] == Protocol.ProtocolConstants.SofByte2 &&
               data[3] == (byte)Protocol.MessageType.SyncAck;
    }

    public Task DisconnectAsync()
    {
        lock (_gate)
        {
            if (!_connected) return Task.CompletedTask;
            _connected = false;
        }
        return Task.CompletedTask;
    }

    // ---------------------------------------------------------------- device → PC

    private void OnFrameToPc(object? sender, byte[] frameBytes)
    {
        byte[] bytes = frameBytes;

        // Fault: corrupt one byte inside the frame (payload region) → CRC fails on the PC.
        if (Config.CorruptCrcProbability > 0 && Random.Shared.NextDouble() < Config.CorruptCrcProbability)
        {
            bytes = (byte[])frameBytes.Clone();
            int idx = Protocol.ProtocolConstants.HeaderLength +
                      Random.Shared.Next(Math.Max(1, bytes.Length - Protocol.ProtocolConstants.HeaderLength - Protocol.ProtocolConstants.CrcLength));
            bytes[idx] ^= 0xFF;
        }

        lock (_gate)
        {
            if (!_connected) return;

            // Fault: drop the chunk entirely (BLE packet loss).
            if (Config.DropChunkProbability > 0 && Random.Shared.NextDouble() < Config.DropChunkProbability)
                return;

            switch (Config.Delivery)
            {
                case MockFrameDelivery.Fragmented:
                case MockFrameDelivery.FragmentedAndSticky:
                    // Half-packet delivery: split the frame into small chunks.
                    int size = Math.Max(1, Config.FragmentSize);
                    for (int i = 0; i < bytes.Length; i += size)
                    {
                        int n = Math.Min(size, bytes.Length - i);
                        var chunk = new byte[n];
                        Array.Copy(bytes, i, chunk, 0, n);
                        DeliverChunk(chunk);
                    }
                    break;

                case MockFrameDelivery.StickyWindow:
                    _pendingOutbound.Add(bytes);
                    if (_flushTimer is null)
                    {
                        _flushTimer = new Timer(_ =>
                        {
                            byte[][] batch;
                            Timer? t;
                            lock (_gate)
                            {
                                batch = _pendingOutbound.ToArray();
                                _pendingOutbound.Clear();
                                t = _flushTimer;
                                _flushTimer = null;
                            }
                            t?.Dispose();
                            if (batch.Length > 0)
                                DeliverChunk(batch.SelectMany(b => b).ToArray());
                        }, null, 25, Timeout.Infinite);
                    }
                    break;

                default:
                    DeliverChunk(bytes);
                    break;
            }
        }
    }

    private void DeliverChunk(byte[] chunk)
    {
        bool drop = false;
        lock (_gate)
        {
            if (!_connected) return;

            // Fault: random unexpected disconnect right before delivery (scenario 9/10).
            if (Config.RandomDisconnectProbability > 0 && Random.Shared.NextDouble() < Config.RandomDisconnectProbability)
            {
                _connected = false;
                drop = true;
            }
        }

        if (drop)
        {
            ConnectionLost?.Invoke(this, EventArgs.Empty);
            return;
        }

        DataReceived?.Invoke(this, new TransportDataEventArgs(chunk));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _deviceCore.FrameToPc -= OnFrameToPc;
        _flushTimer?.Dispose();
        lock (_gate) _connected = false;
    }
}
