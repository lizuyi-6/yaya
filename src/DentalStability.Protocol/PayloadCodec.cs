using System.Buffers.Binary;
using System.Text;

namespace DentalStability.Protocol;

/// <summary>Thrown when a payload cannot be encoded or decoded.</summary>
public sealed class PayloadCodecException : Exception
{
    public PayloadCodecException(string message) : base(message) { }
    public PayloadCodecException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>
/// Little-endian binary payload codec for all defined message types.
///
/// Forward compatibility rule: every decoder reads the fields it knows and IGNORES
/// trailing bytes it does not know, so a newer device may append fields without
/// breaking an older PC (PRD §10.2 / MockDevice scenario 18).
/// Decoding is strict about fields that exist: truncated payloads raise
/// <see cref="PayloadCodecException"/> instead of returning partial data.
/// </summary>
public static class PayloadCodec
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    // ---------------------------------------------------------------- encoding

    public static byte[] Encode(MessageType type, object payload)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms, Utf8, leaveOpen: true);

        switch ((type, payload))
        {
            case (MessageType.HelloReq, HelloReqPayload p): WriteHelloReq(w, p); break;
            case (MessageType.HelloRsp, HelloRspPayload p): WriteHelloRsp(w, p); break;
            case (MessageType.DeviceInfo, DeviceInfoPayload p): WriteDeviceInfo(w, p); break;
            case (MessageType.DeviceStatus, DeviceStatusPayload p): WriteDeviceStatus(w, p); break;
            case (MessageType.TimeSync, TimeSyncPayload p): WriteTimeSync(w, p); break;
            case (MessageType.SessionArm, SessionArmPayload p): WriteSessionArm(w, p); break;
            case (MessageType.SessionClear, SessionClearPayload p): WriteSessionClear(w, p); break;
            case (MessageType.MeasureEvent, MeasureEventPayload p): WriteMeasureEvent(w, p); break;
            case (MessageType.MeasureResult, MeasureResultPayload p): WriteMeasureResult(w, p); break;
            case (MessageType.HistoryQuery, HistoryQueryPayload p): WriteHistoryQuery(w, p); break;
            case (MessageType.HistoryRecord, HistoryRecordPayload p): WriteHistoryRecord(w, p); break;
            case (MessageType.SyncAck, SyncAckPayload p): WriteSyncAck(w, p); break;
            case (MessageType.Error, ErrorPayload p): WriteError(w, p); break;
            case (MessageType.WaveformRequest, WaveformRequestPayload p): WriteWaveformRequest(w, p); break;
            case (MessageType.WaveformChunk, WaveformChunkPayload p): WriteWaveformChunk(w, p); break;
            default:
                throw new PayloadCodecException($"No payload codec for {type} with payload {payload?.GetType().Name ?? "null"}.");
        }

        w.Flush();
        return ms.ToArray();
    }

    // ---------------------------------------------------------------- decoding

    /// <summary>
    /// Decode a payload. Returns <see langword="null"/> for message types without a
    /// defined codec (e.g. unknown/future message types) so callers can surface the
    /// raw frame without crashing.
    /// </summary>
    public static object? Decode(MessageType type, ReadOnlySpan<byte> data)
    {
        var r = new PayloadReader(data);
        return type switch
        {
            MessageType.HelloReq => ReadHelloReq(r),
            MessageType.HelloRsp => ReadHelloRsp(r),
            MessageType.DeviceInfo => ReadDeviceInfo(r),
            MessageType.DeviceStatus => ReadDeviceStatus(r),
            MessageType.TimeSync => ReadTimeSync(r),
            MessageType.SessionArm => ReadSessionArm(r),
            MessageType.SessionClear => ReadSessionClear(r),
            MessageType.MeasureEvent => ReadMeasureEvent(r),
            MessageType.MeasureResult => ReadMeasureResult(r),
            MessageType.HistoryQuery => ReadHistoryQuery(r),
            MessageType.HistoryRecord => ReadHistoryRecord(r),
            MessageType.SyncAck => ReadSyncAck(r),
            MessageType.Error => ReadError(r),
            MessageType.WaveformRequest => ReadWaveformRequest(r),
            MessageType.WaveformChunk => ReadWaveformChunk(r),
            _ => null,
        };
    }

    // ---------------------------------------------------------------- helpers

    private static void WriteString(BinaryWriter w, string value, int maxBytes = ProtocolConstants.MaxStringLength)
    {
        if (value is null) value = string.Empty;
        byte[] bytes = Utf8.GetBytes(value);
        if (bytes.Length > maxBytes)
            throw new PayloadCodecException($"String field of {bytes.Length} bytes exceeds wire maximum {maxBytes}.");
        w.Write((ushort)bytes.Length);
        w.Write(bytes);
    }

    private static byte[] HexToBytes(string hex)
    {
        if (hex is null || hex.Length != ProtocolConstants.DeviceUidLength * 2)
            throw new PayloadCodecException($"Device UID must be {ProtocolConstants.DeviceUidLength * 2} hex chars.");
        try
        {
            return Convert.FromHexString(hex);
        }
        catch (FormatException e)
        {
            throw new PayloadCodecException($"Device UID is not valid hex: {hex}", e);
        }
    }

    private static string BytesToHex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();

    private static void WriteToken(BinaryWriter w, byte[] token)
    {
        token ??= Array.Empty<byte>();
        if (token.Length > ProtocolConstants.SessionTokenLength)
            throw new PayloadCodecException($"Session token longer than {ProtocolConstants.SessionTokenLength} bytes.");
        w.Write((byte)token.Length);
        w.Write(token);
    }

    private static byte[] ReadToken(PayloadReader r)
    {
        byte len = r.ReadU8();
        if (len > ProtocolConstants.SessionTokenLength)
            throw new PayloadCodecException($"Session token length {len} exceeds maximum {ProtocolConstants.SessionTokenLength}.");
        return r.ReadBytes(len);
    }

    // ---------------------------------------------------------------- HELLO

    private static void WriteHelloReq(BinaryWriter w, HelloReqPayload p)
    {
        w.Write(p.PcProtocolVersion);
        w.Write(p.PcEpochSeconds);
        WriteString(w, p.ClientName);
    }

    private static HelloReqPayload ReadHelloReq(PayloadReader r) => new(
        r.ReadU16(), r.ReadU32(), r.ReadString());

    private static void WriteHelloRsp(BinaryWriter w, HelloRspPayload p)
    {
        w.Write(p.DeviceProtocolVersion);
        w.Write(p.DeviceEpochSeconds);
        WriteString(w, p.DeviceName);
    }

    private static HelloRspPayload ReadHelloRsp(PayloadReader r) => new(
        r.ReadU8(), r.ReadU32(), r.ReadString());

    // ---------------------------------------------------------------- DEVICE_INFO / STATUS

    private static void WriteDeviceInfo(BinaryWriter w, DeviceInfoPayload p)
    {
        w.Write(HexToBytes(p.DeviceUid));
        WriteString(w, p.DeviceSn);
        WriteString(w, p.HardwareVersion);
        WriteString(w, p.FirmwareVersion);
        WriteString(w, p.AlgorithmVersion);
        WriteString(w, p.CalibrationVersion);
        w.Write(p.ProtocolVersion);
        w.Write(p.CapabilityFlags);
    }

    private static DeviceInfoPayload ReadDeviceInfo(PayloadReader r) => new(
        BytesToHex(r.ReadBytes(ProtocolConstants.DeviceUidLength)),
        r.ReadString(), r.ReadString(), r.ReadString(), r.ReadString(), r.ReadString(),
        r.ReadU8(), r.ReadU32());

    private static void WriteDeviceStatus(BinaryWriter w, DeviceStatusPayload p)
    {
        w.Write(p.BatteryPercent);
        w.Write((byte)p.WorkingState);
        w.Write(p.UnsyncedRecordCount);
        w.Write(p.CurrentError);
        w.Write((byte)p.Storage);
        w.Write((byte)p.TimeStatus);
    }

    private static DeviceStatusPayload ReadDeviceStatus(PayloadReader r) => new(
        r.ReadU8(), (DeviceWorkingState)r.ReadU8(), r.ReadU32(), r.ReadU16(),
        (StorageState)r.ReadU8(), (DeviceTimeStatus)r.ReadU8());

    // ---------------------------------------------------------------- TIME_SYNC

    private static void WriteTimeSync(BinaryWriter w, TimeSyncPayload p)
    {
        w.Write((byte)p.Direction);
        w.Write(p.EpochMs);
        w.Write((byte)(p.TimeValid ? 1 : 0));
    }

    private static TimeSyncPayload ReadTimeSync(PayloadReader r) => new(
        (TimeSyncDirection)r.ReadU8(), r.ReadI64(), r.ReadU8() != 0);

    // ---------------------------------------------------------------- SESSION_ARM / CLEAR

    private static void WriteSessionArm(BinaryWriter w, SessionArmPayload p)
    {
        WriteToken(w, p.SessionToken);
        w.Write(p.Flags);
    }

    private static SessionArmPayload ReadSessionArm(PayloadReader r) => new(ReadToken(r), r.ReadU8());

    private static void WriteSessionClear(BinaryWriter w, SessionClearPayload p) => WriteToken(w, p.SessionToken);

    private static SessionClearPayload ReadSessionClear(PayloadReader r) => new(ReadToken(r));

    // ---------------------------------------------------------------- MEASURE_EVENT

    private static void WriteMeasureEvent(BinaryWriter w, MeasureEventPayload p)
    {
        w.Write((byte)p.EventType);
        WriteToken(w, p.SessionToken);
        WriteString(w, p.Details);
    }

    private static MeasureEventPayload ReadMeasureEvent(PayloadReader r) => new(
        (MeasureEventType)r.ReadU8(), ReadToken(r), r.ReadString());

    // ---------------------------------------------------------------- MEASURE_RESULT

    private const byte FlagDeviceTimeValid = 0x01;
    private const byte FlagHasStabilityIndex = 0x02;

    private static void WriteMeasureResult(BinaryWriter w, MeasureResultPayload p)
    {
        WriteToken(w, p.SessionToken);
        w.Write(HexToBytes(p.DeviceUid));
        w.Write(p.RecordSeq);
        w.Write(p.MeasuredAtEpochMs);
        byte flags = 0;
        if (p.DeviceTimeValid) flags |= FlagDeviceTimeValid;
        if (p.StabilityIndex.HasValue) flags |= FlagHasStabilityIndex;
        w.Write(flags);
        w.Write((byte)p.Orientation);
        w.Write((float)p.FrequencyHz);
        if (p.StabilityIndex.HasValue) w.Write((float)p.StabilityIndex.Value);
        w.Write((byte)p.QualityGrade);
        w.Write(p.QualityFlags);
        w.Write((byte)p.ResultStatus);
        WriteString(w, p.FirmwareVersion);
        WriteString(w, p.AlgorithmVersion);
        WriteString(w, p.CalibrationVersion);
        w.Write(p.ProbeProfileId);
        w.Write(p.SampleCount);
        w.Write(p.WaveformChunkCount);
    }

    private static MeasureResultPayload ReadMeasureResult(PayloadReader r)
    {
        byte[] token = ReadToken(r);
        string uid = BytesToHex(r.ReadBytes(ProtocolConstants.DeviceUidLength));
        ulong seq = r.ReadU64();
        long measuredAt = r.ReadI64();
        byte flags = r.ReadU8();
        var orientation = (MeasurementOrientation)r.ReadU8();
        double freq = r.ReadF32();
        double? stability = (flags & FlagHasStabilityIndex) != 0 ? r.ReadF32() : null;
        var quality = (QualityGrade)r.ReadU8();
        uint qualityFlags = r.ReadU32();
        var status = (ResultStatus)r.ReadU8();
        string fw = r.ReadString();
        string algo = r.ReadString();
        string cal = r.ReadString();
        ushort probe = r.ReadU16();
        ushort samples = r.ReadU16();
        ushort chunks = r.ReadU16();
        return new MeasureResultPayload(token, uid, seq, measuredAt, (flags & FlagDeviceTimeValid) != 0,
            orientation, freq, stability, quality, qualityFlags, status, fw, algo, cal, probe, samples, chunks);
    }

    // ---------------------------------------------------------------- HISTORY_QUERY / RECORD

    private static void WriteHistoryQuery(BinaryWriter w, HistoryQueryPayload p)
    {
        w.Write(p.FromSeq);
        w.Write(p.MaxCount);
        w.Write(p.Flags);
    }

    private static HistoryQueryPayload ReadHistoryQuery(PayloadReader r) => new(r.ReadU64(), r.ReadU16(), r.ReadU8());

    private static void WriteHistoryRecord(BinaryWriter w, HistoryRecordPayload p)
    {
        w.Write((byte)(p.MoreRecordsFollow ? 1 : 0));
        w.Write(PayloadCodec.Encode(MessageType.MeasureResult, p.Record));
    }

    private static HistoryRecordPayload ReadHistoryRecord(PayloadReader r)
    {
        bool more = r.ReadU8() != 0;
        var record = Decode(MessageType.MeasureResult, r.ReadRemaining()) as MeasureResultPayload
            ?? throw new PayloadCodecException("Empty MEASURE_RESULT inside HISTORY_RECORD.");
        return new HistoryRecordPayload(record, more);
    }

    // ---------------------------------------------------------------- SYNC_ACK / ERROR

    private static void WriteSyncAck(BinaryWriter w, SyncAckPayload p)
    {
        w.Write(HexToBytes(p.DeviceUid));
        w.Write(p.RecordSeq);
        w.Write((byte)p.Status);
    }

    private static SyncAckPayload ReadSyncAck(PayloadReader r) => new(
        BytesToHex(r.ReadBytes(ProtocolConstants.DeviceUidLength)), r.ReadU64(), (SyncAckStatus)r.ReadU8());

    private static void WriteError(BinaryWriter w, ErrorPayload p)
    {
        w.Write(p.ErrorCode);
        WriteString(w, p.Message);
    }

    private static ErrorPayload ReadError(PayloadReader r) => new(r.ReadU16(), r.ReadString());

    // ---------------------------------------------------------------- WAVEFORM (P1)

    private static void WriteWaveformRequest(BinaryWriter w, WaveformRequestPayload p)
    {
        w.Write(HexToBytes(p.DeviceUid));
        w.Write(p.RecordSeq);
    }

    private static WaveformRequestPayload ReadWaveformRequest(PayloadReader r) => new(
        BytesToHex(r.ReadBytes(ProtocolConstants.DeviceUidLength)), r.ReadU64());

    private static void WriteWaveformChunk(BinaryWriter w, WaveformChunkPayload p)
    {
        w.Write(HexToBytes(p.DeviceUid));
        w.Write(p.RecordSeq);
        w.Write(p.ChunkIndex);
        w.Write(p.TotalChunks);
        w.Write(p.SampleRateHz);
        w.Write(p.BitDepth);
        w.Write((ushort)p.Samples.Length);
        w.Write(p.Samples);
    }

    private static WaveformChunkPayload ReadWaveformChunk(PayloadReader r)
    {
        string uid = BytesToHex(r.ReadBytes(ProtocolConstants.DeviceUidLength));
        ulong seq = r.ReadU64();
        ushort idx = r.ReadU16();
        ushort total = r.ReadU16();
        uint rate = r.ReadU32();
        ushort depth = r.ReadU16();
        ushort len = r.ReadU16();
        byte[] samples = r.ReadBytes(len);
        return new WaveformChunkPayload(uid, seq, idx, total, rate, depth, samples);
    }
}
