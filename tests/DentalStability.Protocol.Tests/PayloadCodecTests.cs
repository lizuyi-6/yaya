using DentalStability.Protocol;
using Xunit;

namespace DentalStability.Protocol.Tests;

public class PayloadCodecTests
{
    private static readonly byte[] Uid = Convert.FromHexString("0102030405060708090a0b0c0d0e0f10");
    private const string UidHex = "0102030405060708090a0b0c0d0e0f10";

    private static MeasureResultPayload SampleMeasure() => new(
        new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 },
        UidHex, 42, 1_700_000_000_000, true, MeasurementOrientation.BuccalLingual,
        7830.5, 72.25, QualityGrade.Good, 0x03, ResultStatus.Valid,
        "0.1.0", "ALGO-1", "CAL-2", 7, 4096, 16);

    public static TheoryData<MessageType, object> AllPayloads() => new()
    {
        { MessageType.HelloReq, new HelloReqPayload(1, 12345, "DentalStability PC") },
        { MessageType.HelloRsp, new HelloRspPayload(1, 12345, "MockDevice") },
        { MessageType.DeviceInfo, new DeviceInfoPayload(UidHex, "SN-1", "HW-1", "0.1.0", "A-1", "C-1", 1, 0x1) },
        { MessageType.DeviceStatus, new DeviceStatusPayload(80, DeviceWorkingState.Idle, 12, 0, StorageState.Ok, DeviceTimeStatus.Valid) },
        { MessageType.TimeSync, new TimeSyncPayload(TimeSyncDirection.PcToDevice, 1_700_000_000_000, true) },
        { MessageType.SessionArm, new SessionArmPayload(Uid, 0) },
        { MessageType.SessionClear, new SessionClearPayload(Array.Empty<byte>()) },
        { MessageType.MeasureEvent, new MeasureEventPayload(MeasureEventType.Started, Uid, "go") },
        { MessageType.MeasureResult, SampleMeasure() },
        { MessageType.HistoryQuery, new HistoryQueryPayload(1, 50, 0) },
        { MessageType.HistoryRecord, new HistoryRecordPayload(SampleMeasure(), true) },
        { MessageType.SyncAck, new SyncAckPayload(UidHex, 42, SyncAckStatus.Ok) },
        { MessageType.Error, new ErrorPayload(404, "unknown") },
        { MessageType.WaveformRequest, new WaveformRequestPayload(UidHex, 42) },
        { MessageType.WaveformChunk, new WaveformChunkPayload(UidHex, 42, 1, 16, 100_000, 16, new byte[] { 1, 2, 3 }) },
    };

    [Theory]
    [MemberData(nameof(AllPayloads))]
    public void Roundtrip_PreservesValues(MessageType type, object payload)
    {
        var bytes = PayloadCodec.Encode(type, payload);
        var decoded = PayloadCodec.Decode(type, bytes);
        Assert.NotNull(decoded);
        // byte[] fields compare by reference, so compare canonical re-encodings.
        Assert.Equal(bytes, PayloadCodec.Encode(type, decoded));
    }

    [Fact]
    public void MeasureResult_NullableStabilityIndex_Roundtrips()
    {
        var p = SampleMeasure() with { StabilityIndex = null, DeviceTimeValid = false };
        var decoded = Assert.IsType<MeasureResultPayload>(PayloadCodec.Decode(MessageType.MeasureResult, PayloadCodec.Encode(MessageType.MeasureResult, p)));
        Assert.Null(decoded.StabilityIndex);
        Assert.False(decoded.DeviceTimeValid);
        Assert.Equal(p.FrequencyHz, decoded.FrequencyHz);
    }

    [Fact]
    public void FutureCompatiblePayload_TrailingUnknownBytesIgnored()
    {
        var bytes = PayloadCodec.Encode(MessageType.MeasureResult, SampleMeasure());
        var extended = new byte[bytes.Length + 6];
        bytes.CopyTo(extended, 0);
        extended[bytes.Length] = 0x01;
        extended[^2] = 0xAA;
        extended[^1] = 0xBB;

        var decoded = Assert.IsType<MeasureResultPayload>(PayloadCodec.Decode(MessageType.MeasureResult, extended));
        Assert.Equal(
            PayloadCodec.Encode(MessageType.MeasureResult, SampleMeasure()),
            PayloadCodec.Encode(MessageType.MeasureResult, decoded));
    }

    [Fact]
    public void UnknownMessageType_DecodeReturnsNull()
    {
        Assert.Null(PayloadCodec.Decode((MessageType)0x7F, new byte[] { 1, 2, 3 }));
    }

    [Fact]
    public void TruncatedPayload_Throws()
    {
        var bytes = PayloadCodec.Encode(MessageType.MeasureResult, SampleMeasure());
        Assert.Throws<PayloadCodecException>(() =>
            PayloadCodec.Decode(MessageType.MeasureResult, bytes.AsSpan(0, 10).ToArray()));
    }

    [Fact]
    public void BadDeviceUid_RejectedOnEncode()
    {
        var p = SampleMeasure() with { DeviceUid = "zz" };
        Assert.Throws<PayloadCodecException>(() => PayloadCodec.Encode(MessageType.MeasureResult, p));
    }

    [Fact]
    public void OversizedSessionToken_Rejected()
    {
        var p = new SessionArmPayload(new byte[64], 0);
        Assert.Throws<PayloadCodecException>(() => PayloadCodec.Encode(MessageType.SessionArm, p));
    }
}
