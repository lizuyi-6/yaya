using DentalStability.Protocol;

namespace DentalStability.Device;

/// <summary>
/// Unified device state machine (PRD §08.4). The UI must display this state and
/// never guess device state on its own.
/// </summary>
public enum DeviceClientState
{
    Disconnected = 0,
    Connecting = 1,
    Handshaking = 2,
    Ready = 3,
    Measuring = 4,
    Reconnecting = 5,
    Error = 6,
}

public sealed class DeviceClientStateChangedEventArgs : EventArgs
{
    public DeviceClientStateChangedEventArgs(DeviceClientState previous, DeviceClientState current, string? detail = null)
    {
        Previous = previous;
        Current = current;
        Detail = detail;
    }

    public DeviceClientState Previous { get; }
    public DeviceClientState Current { get; }
    public string? Detail { get; }
}

/// <summary>A decoded application message delivered to consumers.</summary>
public sealed record DeviceMessage(
    MessageType Type,
    FrameFlags Flags,
    ushort Sequence,
    object? Payload,
    DateTime ReceivedAtUtc);

public sealed class DeviceMessageReceivedEventArgs : EventArgs
{
    public DeviceMessageReceivedEventArgs(DeviceMessage message) => Message = message;
    public DeviceMessage Message { get; }
}

public sealed class DeviceDecodeIssueEventArgs : EventArgs
{
    public DeviceDecodeIssueEventArgs(Protocol.DecodeIssue issue) => Issue = issue;
    public Protocol.DecodeIssue Issue { get; }
}

public sealed class DeviceClientOptions
{
    public TimeSpan HandshakeTimeout { get; set; } = TimeSpan.FromSeconds(5);
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(5);
    public string ClientName { get; set; } = "DentalStability PC";
    public bool AutoReconnect { get; set; } = true;
    public int MaxReconnectAttempts { get; set; } = 10;
}
