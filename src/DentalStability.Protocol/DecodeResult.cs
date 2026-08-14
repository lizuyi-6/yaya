namespace DentalStability.Protocol;

public enum DecodeIssueKind
{
    /// <summary>Bytes before the next SOF that could not start a frame (garbage / noise).</summary>
    GarbageBeforeSof,
    /// <summary>CRC mismatch; the frame was discarded.</summary>
    InvalidCrc,
    /// <summary>Declared payload length exceeded the protocol maximum.</summary>
    OversizedPayload,
    /// <summary>Protocol version in the header is not the current one.</summary>
    UnknownProtocolVersion,
}

/// <summary>A non-fatal problem encountered while decoding. The stream continues after it.</summary>
public sealed record DecodeIssue(DecodeIssueKind Kind, long StreamOffset, string Description);

/// <summary>A decoded frame together with the absolute stream offset of its SOF.</summary>
public sealed record DecodedFrame(Frame Frame, long StreamOffset);

/// <summary>Result of feeding a transport chunk into the codec.</summary>
public sealed record DecodeResult(IReadOnlyList<DecodedFrame> Frames, IReadOnlyList<DecodeIssue> Issues)
{
    public static readonly DecodeResult Empty = new(Array.Empty<DecodedFrame>(), Array.Empty<DecodeIssue>());
}
