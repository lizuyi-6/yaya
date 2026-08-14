using System.Buffers.Binary;
using System.Text;

namespace DentalStability.Protocol;

/// <summary>
/// Forward-only little-endian payload reader with strict bounds checking.
/// Unknown trailing bytes are ignored by design (forward compatibility);
/// missing bytes raise <see cref="PayloadCodecException"/>.
/// </summary>
public sealed class PayloadReader
{
    private readonly ReadOnlyMemory<byte> _data;
    private int _pos;

    public PayloadReader(ReadOnlySpan<byte> data) => _data = data.ToArray();

    public int Position => _pos;
    public int Remaining => _data.Length - _pos;

    private ReadOnlySpan<byte> Take(int count)
    {
        if (_pos + count > _data.Length)
            throw new PayloadCodecException(
                $"Truncated payload: need {count} byte(s) at offset {_pos}, only {_data.Length - _pos} remain.");
        var span = _data.Span.Slice(_pos, count);
        _pos += count;
        return span;
    }

    public byte ReadU8() => Take(1)[0];

    public ushort ReadU16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));

    public uint ReadU32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));

    public ulong ReadU64() => BinaryPrimitives.ReadUInt64LittleEndian(Take(8));

    public long ReadI64() => BinaryPrimitives.ReadInt64LittleEndian(Take(8));

    public float ReadF32() => BinaryPrimitives.ReadSingleLittleEndian(Take(4));

    public byte[] ReadBytes(int count) => Take(count).ToArray();

    public string ReadString()
    {
        ushort len = ReadU16();
        if (len > ProtocolConstants.MaxStringLength)
            throw new PayloadCodecException($"String length {len} exceeds wire maximum {ProtocolConstants.MaxStringLength}.");
        return Encoding.UTF8.GetString(Take(len));
    }

    /// <summary>Everything not yet consumed; used for nested payloads (e.g. HISTORY_RECORD).</summary>
    public ReadOnlySpan<byte> ReadRemaining() => _data.Span.Slice(_pos);
}
