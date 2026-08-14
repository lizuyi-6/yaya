using DentalStability.Protocol;
using Xunit;

namespace DentalStability.Protocol.Tests;

public class FrameCodecTests
{
    private static Frame MakeFrame(MessageType type, ushort seq, byte[]? payload = null) =>
        new(ProtocolConstants.CurrentProtocolVersion, type, FrameFlags.None, seq, payload ?? new byte[] { 1, 2, 3 });

    [Fact]
    public void EncodeDecode_Roundtrip()
    {
        var frame = MakeFrame(MessageType.DeviceStatus, 7);
        var bytes = FrameCodec.Encode(frame);
        var result = new FrameCodec().Feed(bytes);
        var decoded = Assert.Single(result.Frames);
        Assert.Equal(frame.Type, decoded.Frame.Type);
        Assert.Equal(frame.Sequence, decoded.Frame.Sequence);
        Assert.Equal(frame.Payload.ToArray(), decoded.Frame.Payload.ToArray());
        Assert.Empty(result.Issues);
    }

    [Fact]
    public void EncodedFrame_HasSofAndCrc()
    {
        var bytes = FrameCodec.Encode(MakeFrame(MessageType.HelloReq, 1));
        Assert.Equal(ProtocolConstants.SofByte1, bytes[0]);
        Assert.Equal(ProtocolConstants.SofByte2, bytes[1]);
        Assert.Equal(ProtocolConstants.HeaderLength + 3 + ProtocolConstants.CrcLength, bytes.Length);
    }

    [Fact]
    public void InvalidCrc_FrameDiscarded_StreamContinues()
    {
        var good = FrameCodec.Encode(MakeFrame(MessageType.SyncAck, 1));
        var bad = (byte[])good.Clone();
        bad[ProtocolConstants.HeaderLength] ^= 0xFF; // corrupt a payload byte → CRC mismatch
        var good2 = FrameCodec.Encode(MakeFrame(MessageType.SyncAck, 2));

        var codec = new FrameCodec();
        var all = bad.Concat(good2).ToArray();
        var result = codec.Feed(all);

        var frame = Assert.Single(result.Frames);
        Assert.Equal((ushort)2, frame.Frame.Sequence);
        Assert.Contains(result.Issues, i => i.Kind == DecodeIssueKind.InvalidCrc);
        Assert.Equal(1, codec.CrcErrors);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(7)]
    public void PartialFrames_ReassembledAcrossChunks(int chunkSize)
    {
        var frame = FrameCodec.Encode(MakeFrame(MessageType.MeasureResult, 9, new byte[100]));
        var codec = new FrameCodec();
        DecodedFrame? decoded = null;
        foreach (var chunk in frame.Chunk(chunkSize))
        {
            var r = codec.Feed(chunk);
            if (r.Frames.Count > 0) decoded = r.Frames[0];
        }
        Assert.NotNull(decoded);
        Assert.Equal(100, decoded!.Frame.Payload.Length);
        Assert.Equal((ushort)9, decoded.Frame.Sequence);
    }

    [Fact]
    public void MultipleFrames_OneChunk_StickyPacket()
    {
        var a = FrameCodec.Encode(MakeFrame(MessageType.DeviceInfo, 1));
        var b = FrameCodec.Encode(MakeFrame(MessageType.DeviceStatus, 2));
        var c = FrameCodec.Encode(MakeFrame(MessageType.Error, 3));
        var result = new FrameCodec().Feed(a.Concat(b).Concat(c).ToArray());
        Assert.Equal(3, result.Frames.Count);
        Assert.Equal(new ushort[] { 1, 2, 3 }, result.Frames.Select(f => f.Frame.Sequence));
    }

    [Fact]
    public void MixedHalfAndSticky_AllFramesDecoded()
    {
        var a = FrameCodec.Encode(MakeFrame(MessageType.SessionArm, 1, new byte[30]));
        var b = FrameCodec.Encode(MakeFrame(MessageType.SessionClear, 2));
        var c = FrameCodec.Encode(MakeFrame(MessageType.TimeSync, 3, new byte[40]));

        var codec = new FrameCodec();
        var decoded = new List<Frame>();

        var r1 = codec.Feed(a.AsSpan(0, 4).ToArray());            // half of A
        decoded.AddRange(r1.Frames.Select(f => f.Frame));
        var r2 = codec.Feed(a.AsSpan(4).ToArray().Concat(b).ToArray()); // rest of A + whole B
        decoded.AddRange(r2.Frames.Select(f => f.Frame));
        var r3 = codec.Feed(c.AsSpan(0, 8).ToArray());            // half of C
        decoded.AddRange(r3.Frames.Select(f => f.Frame));
        var r4 = codec.Feed(c.AsSpan(8).ToArray());               // rest of C
        decoded.AddRange(r4.Frames.Select(f => f.Frame));

        Assert.Equal(3, decoded.Count);
        Assert.Equal(MessageType.SessionArm, decoded[0].Type);
        Assert.Equal(MessageType.SessionClear, decoded[1].Type);
        Assert.Equal(MessageType.TimeSync, decoded[2].Type);
    }

    [Fact]
    public void GarbageBeforeSof_ReportedAndSkipped()
    {
        var noise = new byte[] { 0x00, 0xFF, 0x13, 0x37, 0xA5 }; // trailing A5 must not break sync
        var frame = FrameCodec.Encode(MakeFrame(MessageType.HistoryQuery, 4));
        var result = new FrameCodec().Feed(noise.Concat(frame).ToArray());
        var decoded = Assert.Single(result.Frames);
        Assert.Equal((ushort)4, decoded.Frame.Sequence);
        Assert.Contains(result.Issues, i => i.Kind == DecodeIssueKind.GarbageBeforeSof);
    }

    [Fact]
    public void UnknownMessageType_FrameStillDelivered()
    {
        var frame = new Frame(ProtocolConstants.CurrentProtocolVersion, (MessageType)0x7F, FrameFlags.None, 3,
            new byte[] { 0xDE, 0xAD });
        var result = new FrameCodec().Feed(FrameCodec.Encode(frame));
        var decoded = Assert.Single(result.Frames);
        Assert.Equal((MessageType)0x7F, decoded.Frame.Type);
        Assert.Null(PayloadCodec.Decode(decoded.Frame.Type, decoded.Frame.Payload.Span));
    }

    [Fact]
    public void UnknownProtocolVersion_IssueReported_FrameParsed()
    {
        var frame = new Frame(0x02, MessageType.Error, FrameFlags.None, 1, new byte[] { 1 });
        var result = new FrameCodec().Feed(FrameCodec.Encode(frame));
        Assert.Single(result.Frames);
        Assert.Contains(result.Issues, i => i.Kind == DecodeIssueKind.UnknownProtocolVersion);
    }

    [Fact]
    public void Fuzz_RandomChunking_AllFramesRecovered()
    {
        var rng = new Random(42);
        var original = Enumerable.Range(0, 200)
            .Select(i => FrameCodec.Encode(MakeFrame((MessageType)(i % 17 + 1), (ushort)i, new byte[rng.Next(0, 300)])))
            .ToList();

        var codec = new FrameCodec();
        var decoded = new List<Frame>();
        foreach (var frame in original)
        {
            int pos = 0;
            while (pos < frame.Length)
            {
                int n = Math.Min(rng.Next(1, 40), frame.Length - pos);
                var r = codec.Feed(frame.AsSpan(pos, n).ToArray());
                decoded.AddRange(r.Frames.Select(f => f.Frame));
                pos += n;
            }
        }

        Assert.Equal(original.Count, decoded.Count);
        for (int i = 0; i < original.Count; i++)
        {
            Assert.Equal((ushort)i, decoded[i].Sequence);
            Assert.Equal(original[i][ProtocolConstants.HeaderLength..^ProtocolConstants.CrcLength].ToArray(),
                decoded[i].Payload.ToArray());
        }
    }
}

internal static class TestExtensions
{
    public static IEnumerable<byte[]> Chunk(byte[] data, int size)
    {
        for (int i = 0; i < data.Length; i += size)
            yield return data.AsSpan(i, Math.Min(size, data.Length - i)).ToArray();
    }
}
