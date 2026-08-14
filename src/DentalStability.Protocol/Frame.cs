namespace DentalStability.Protocol;

/// <summary>
/// A decoded application-layer frame.
/// </summary>
/// <param name="ProtocolVersion">Version carried in the frame header (may differ from current).</param>
/// <param name="Type">Message type.</param>
/// <param name="Flags">Frame flags.</param>
/// <param name="Sequence">Sender sequence number (2 bytes, little endian).</param>
/// <param name="Payload">Raw payload bytes (without SOF/header/CRC).</param>
public sealed record Frame(
    byte ProtocolVersion,
    MessageType Type,
    FrameFlags Flags,
    ushort Sequence,
    ReadOnlyMemory<byte> Payload)
{
    public override string ToString() =>
        $"Frame v{ProtocolVersion} {Type} seq={Sequence} flags={Flags} len={Payload.Length}";
}
