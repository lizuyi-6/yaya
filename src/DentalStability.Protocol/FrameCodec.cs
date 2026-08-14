using System.Buffers.Binary;

namespace DentalStability.Protocol;

/// <summary>
/// Streaming frame codec. A BLE notification (or mock transport chunk) is NOT assumed to
/// contain exactly one frame: the codec accumulates bytes and correctly handles
/// half packets (frame split across chunks), sticky packets (several frames in one chunk)
/// and mixed cases, plus garbage before SOF and CRC errors.
///
/// Thread-safety: not thread-safe; feed it from a single reader (transport receive loop).
/// </summary>
public sealed class FrameCodec
{
    private readonly byte[] _pending = new byte[ProtocolConstants.MaxFrameLength];
    private int _pendingCount;
    private long _streamOffset; // absolute offset of the next byte fed in

    /// <summary>Total number of frames decoded so far.</summary>
    public long FramesDecoded { get; private set; }

    /// <summary>Total number of frames discarded due to CRC error.</summary>
    public long CrcErrors { get; private set; }

    /// <summary>Encode a frame to its wire representation (SOF + header + payload + CRC32).</summary>
    public static byte[] Encode(Frame frame)
    {
        if (frame.Payload.Length > ProtocolConstants.MaxPayloadLength)
            throw new ArgumentOutOfRangeException(nameof(frame),
                $"Payload length {frame.Payload.Length} exceeds maximum {ProtocolConstants.MaxPayloadLength}.");

        var buffer = new byte[ProtocolConstants.HeaderLength + frame.Payload.Length + ProtocolConstants.CrcLength];
        buffer[0] = ProtocolConstants.SofByte1;
        buffer[1] = ProtocolConstants.SofByte2;
        buffer[2] = frame.ProtocolVersion;
        buffer[3] = (byte)frame.Type;
        buffer[4] = (byte)frame.Flags;
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(5, 2), frame.Sequence);
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(7, 2), (ushort)frame.Payload.Length);
        frame.Payload.Span.CopyTo(buffer.AsSpan(ProtocolConstants.HeaderLength));

        uint crc = Crc32.Compute(buffer.AsSpan(2, ProtocolConstants.HeaderLength - 2 + frame.Payload.Length));
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(ProtocolConstants.HeaderLength + frame.Payload.Length, 4), crc);
        return buffer;
    }

    /// <summary>
    /// Feed a transport chunk. Returns all complete frames found, with issues reported
    /// for garbage, CRC errors and unknown protocol versions. Partial frame tails are
    /// retained for the next call.
    /// </summary>
    public DecodeResult Feed(ReadOnlySpan<byte> chunk)
    {
        var frames = new List<DecodedFrame>();
        var issues = new List<DecodeIssue>();

        Append(chunk);
        int scan = 0;

        while (true)
        {
            // Find the next SOF.
            int sof = FindSof(scan);
            if (sof < 0)
            {
                // No SOF: everything from `scan` on is unusable garbage unless a
                // trailing partial SOF may complete in a future chunk.
                int keepFrom = Math.Max(scan, _pendingCount - 1);
                if (_pendingCount - keepFrom > 0)
                    issues.Add(new DecodeIssue(DecodeIssueKind.GarbageBeforeSof,
                        _streamOffset - _pendingCount + keepFrom, $"Discarded {_pendingCount - keepFrom} bytes with no SOF."));
                RemoveFromFront(keepFrom);
                break;
            }

            if (sof > scan)
            {
                issues.Add(new DecodeIssue(DecodeIssueKind.GarbageBeforeSof,
                    _streamOffset - _pendingCount + scan, $"Discarded {sof - scan} garbage bytes before SOF."));
            }

            long sofOffset = _streamOffset - _pendingCount + sof;

            // Need the full header.
            if (_pendingCount - sof < ProtocolConstants.HeaderLength)
            {
                RemoveFromFront(sof);
                break; // wait for more data
            }

            var span = _pending.AsSpan(sof);
            byte version = span[2];
            var type = (MessageType)span[3];
            var flags = (FrameFlags)span[4];
            ushort sequence = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(5, 2));
            ushort payloadLength = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(7, 2));

            if (payloadLength > ProtocolConstants.MaxPayloadLength)
            {
                issues.Add(new DecodeIssue(DecodeIssueKind.OversizedPayload, sofOffset,
                    $"Payload length {payloadLength} exceeds maximum; skipping frame."));
                RemoveFromFront(sof + 2);
                continue; // resynchronize
            }

            int total = ProtocolConstants.HeaderLength + payloadLength + ProtocolConstants.CrcLength;
            if (_pendingCount - sof < total)
            {
                RemoveFromFront(sof);
                break; // wait for the rest of the frame
            }

            var frameBytes = _pending.AsSpan(sof, total);
            uint expectedCrc = BinaryPrimitives.ReadUInt32LittleEndian(
                frameBytes.Slice(total - ProtocolConstants.CrcLength, ProtocolConstants.CrcLength));
            uint actualCrc = Crc32.Compute(frameBytes.Slice(2, ProtocolConstants.HeaderLength - 2 + payloadLength));

            if (expectedCrc != actualCrc)
            {
                CrcErrors++;
                issues.Add(new DecodeIssue(DecodeIssueKind.InvalidCrc, sofOffset,
                    $"CRC mismatch (expected {expectedCrc:X8}, got {actualCrc:X8}); frame discarded."));
                RemoveFromFront(sof + 2); // resynchronize from after SOF
                continue;
            }

            if (version != ProtocolConstants.CurrentProtocolVersion)
                issues.Add(new DecodeIssue(DecodeIssueKind.UnknownProtocolVersion, sofOffset,
                    $"Frame with protocol version {version} decoded (current is {ProtocolConstants.CurrentProtocolVersion})."));

            var payload = _pending.AsSpan(sof + ProtocolConstants.HeaderLength, payloadLength).ToArray();
            frames.Add(new DecodedFrame(
                new Frame(version, type, flags, sequence, payload), sofOffset));
            FramesDecoded++;
            RemoveFromFront(sof + total);
        }

        return frames.Count == 0 && issues.Count == 0
            ? DecodeResult.Empty
            : new DecodeResult(frames, issues);
    }

    private int FindSof(int start)
    {
        for (int i = start; i <= _pendingCount - 2; i++)
        {
            if (_pending[i] == ProtocolConstants.SofByte1 && _pending[i + 1] == ProtocolConstants.SofByte2)
                return i;
        }
        return -1;
    }

    private void Append(ReadOnlySpan<byte> chunk)
    {
        int overflow = _pendingCount + chunk.Length - _pending.Length;
        if (overflow > 0)
        {
            // Defensive: drop the oldest bytes instead of growing forever.
            RemoveFromFront(overflow);
        }
        chunk.CopyTo(_pending.AsSpan(_pendingCount));
        _pendingCount += chunk.Length;
        _streamOffset += chunk.Length;
    }

    private void RemoveFromFront(int count)
    {
        if (count <= 0) return;
        if (count >= _pendingCount)
        {
            _pendingCount = 0;
            return;
        }
        Array.Copy(_pending, count, _pending, 0, _pendingCount - count);
        _pendingCount -= count;
    }
}
