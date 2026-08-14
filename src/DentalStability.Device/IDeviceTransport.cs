namespace DentalStability.Device;

/// <summary>Thrown when a send fails because the transport link is down.</summary>
public sealed class TransportDisconnectedException : Exception
{
    public TransportDisconnectedException(string message) : base(message) { }
    public TransportDisconnectedException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>Chunk of raw bytes received from the device transport (a BLE notification equivalent).</summary>
public sealed class TransportDataEventArgs : EventArgs
{
    public TransportDataEventArgs(byte[] data) => Data = data;
    public byte[] Data { get; }
}

/// <summary>
/// Byte-level transport abstraction (PRD §09). BLE is just a transport: the
/// application protocol (framing, CRC, chunk reassembly, idempotency) lives
/// entirely above this interface and must never be reimplemented per transport.
///
/// A transport may deliver partial frames, several frames in one chunk, or garbage;
/// the FrameCodec on top handles all of that.
/// </summary>
public interface IDeviceTransport : IDisposable
{
    /// <summary>Human-readable transport kind, e.g. "Mock" or "BLE".</summary>
    string TransportName { get; }

    bool IsConnected { get; }

    /// <summary>Raised when a raw chunk arrives from the device.</summary>
    event EventHandler<TransportDataEventArgs>? DataReceived;

    /// <summary>Raised when the link drops unexpectedly (not for a user-requested disconnect).</summary>
    event EventHandler? ConnectionLost;

    Task ConnectAsync(CancellationToken ct = default);

    Task SendAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default);

    Task DisconnectAsync();
}
