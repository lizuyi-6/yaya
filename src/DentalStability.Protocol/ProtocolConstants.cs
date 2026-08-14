namespace DentalStability.Protocol;

/// <summary>
/// Frame-level constants of the DentalStability application protocol V0.1.
/// These values are PROVISIONAL until the byte-level protocol is frozen jointly
/// with the device firmware team (see docs/PROTOCOL-V0.1.md).
/// </summary>
public static class ProtocolConstants
{
    /// <summary>Current application protocol version carried in the frame header.</summary>
    public const byte CurrentProtocolVersion = 0x01;

    public const byte SofByte1 = 0xA5;
    public const byte SofByte2 = 0x5A;

    /// <summary>SOF(2) + version(1) + type(1) + flags(1) + seq(2) + payloadLen(2).</summary>
    public const int HeaderLength = 9;

    public const int CrcLength = 4;

    /// <summary>Maximum payload length in bytes (2-byte length field).</summary>
    public const int MaxPayloadLength = ushort.MaxValue;

    public const int MaxFrameLength = HeaderLength + MaxPayloadLength + CrcLength;

    /// <summary>Opaque session token length in bytes.</summary>
    public const int SessionTokenLength = 16;

    /// <summary>Device UID is 16 raw bytes, exchanged as a 32-char lowercase hex string.</summary>
    public const int DeviceUidLength = 16;

    /// <summary>Maximum UTF-8 byte length of a wire string field.</summary>
    public const int MaxStringLength = 128;
}
