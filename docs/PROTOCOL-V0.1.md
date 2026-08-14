# 应用层协议 V0.1（暂定，待固件联合冻结）

> 状态：**PROVISIONAL**。本文件是与设备固件协作的字节级基线；在固件团队确认
> 前，所有字段布局都可能调整。协议版本号随每次不兼容变更递增。

## 1. 设计原则

- BLE 只做字节搬运；分包/粘包/校验/重传/幂等全部在应用层协议内解决。
- 一次 BLE Notify ≠ 一个完整帧。接收端必须流式解析。
- 记录唯一性 = `(device_uid, record_seq)`，与数据库 UNIQUE 约束一一对应。
- 解码器忽略未知的**尾部**字段（向前兼容）；缺少已知字段则报错拒收。
- PC 向设备只下发 16 字节 opaque session_token，永不携带患者 PII。

## 2. 帧结构

```text
SOF              2 Byte   A5 5A
ProtocolVersion  1 Byte   0x01（当前）
MessageType      1 Byte   见 §3
Flags            1 Byte   见 §4
Sequence         2 Byte   LE，发送方自增
PayloadLength    2 Byte   LE，Payload 字节数
Payload          N Byte
CRC32            4 Byte   LE，覆盖 ProtocolVersion..Payload
```

- 字节序：Little Endian
- CRC：CRC-32/ISO-HDLC（poly 0xEDB88320，init 0xFFFFFFFF，xorout 0xFFFFFFFF）
- 最大 Payload：65535 字节
- 解析规则：无 SOF 的噪声丢弃并计数；CRC 错误帧丢弃并计数（不重传请求，
  由设备未同步记录机制兜底）；未知 MessageType 上报应用层忽略。

## 3. 消息类型

| 值 | 消息 | 方向 | 说明 |
|---|---|---|---|
| 0x01 | HELLO_REQ | PC→设备 | 携带 PC 协议版本 + 时间戳 + 客户端名 |
| 0x02 | HELLO_RSP | 设备→PC | 设备协议版本 + 时间戳 + 设备名 |
| 0x03 | DEVICE_INFO | 设备→PC | UID/SN/硬件/固件/算法/校准/协议版本/能力位 |
| 0x04 | DEVICE_STATUS | 设备→PC | 电量/工作状态/未同步数/错误/存储/时间状态 |
| 0x05 | TIME_SYNC | 双向 | Direction 区分：PC→设备带 PC 时间；设备→PC 带设备时间 + 有效性 |
| 0x06 | SESSION_ARM | PC→设备 | 仅 session_token + flags |
| 0x07 | SESSION_CLEAR | PC→设备 | 清空当前会话 |
| 0x08 | MEASURE_EVENT | 设备→PC | Started/SampleCompleted/Completed/Failed/Aborted |
| 0x09 | MEASURE_RESULT | 设备→PC | 单条临床测量结果（核心负载，见 §5） |
| 0x0A | HISTORY_QUERY | PC→设备 | from_seq + max_count + flags |
| 0x0B | HISTORY_RECORD | 设备→PC | MEASURE_RESULT 嵌套 + MoreRecordsFollow |
| 0x0C | SYNC_ACK | PC→设备 | device_uid + record_seq + status（**仅在 DB COMMIT 后发送**） |
| 0x0D | ERROR | 双向 | error_code + message |
| 0x0E | WAVEFORM_REQUEST | PC→设备 | P1：请求某记录原始波形 |
| 0x0F | WAVEFORM_CHUNK | 设备→PC | P1：波形分块 |
| 0x10 | DIAGNOSTIC_INFO | 预留 | P1 |
| 0x11 | CONFIG_GET | 预留 | P1 |

## 4. Flags

```text
0x01 Request        期待响应
0x02 Response       本帧是对请求的响应
0x04 MoreChunks     后续还有分块（波形 / 历史批次）
0x08 LastChunk      最后一个分块
0x10 Retransmit     本帧为重传
```

## 5. MEASURE_RESULT 负载（核心字段，PROVISIONAL）

```text
session_token_len   u8       0..16（0 = NONE，离线记录）
session_token       bytes
device_uid          16 bytes
record_seq          u64       设备单调递增，永不重置
measured_at_epoch_ms i64      设备时钟（毫秒）
flags               u8        bit0 device_time_valid；bit1 has_stability_index
orientation         u8        UNSPECIFIED/BUCCAL_LINGUAL/MESIAL_DISTAL
frequency_hz        f32       谐振频率；测量失败时 = 0 且 result_status=FAILED
stability_index     f32?      仅当 has_stability_index 置位
quality_grade       u8        UNKNOWN/POOR/FAIR/GOOD
quality_flags       u32       质量细节位（暂定）
result_status       u8        VALID/FAILED/LOW_QUALITY/ABORTED/INVALID_TIME
firmware_version    str(u16+utf8)
algorithm_version   str
calibration_version str
probe_profile_id    u16       0 = 未指定
sample_count        u16       波形样点数（0 = 无波形）
waveform_chunk_count u16
```

字符串字段：`u16 字节长度 + UTF-8`，最大 128 字节。

## 6. 同步语义

```text
设备                      PC
  │ MEASURE_RESULT / HISTORY_RECORD
  │ ──────────────────────────────►
  │                       校验业务字段
  │                       事务: 存在性检测 → INSERT OR IGNORE
  │                       COMMIT
  │ ◄────────────────────────────── SYNC_ACK(status)
  │（未收到 ACK → 记录保持 UNSYNCED，下次重发）
```

- **DB COMMIT 之前绝不 ACK**；ACK 丢失 → 设备重发 → PC 幂等识别 → 重发 ACK。
- 校验失败 → `SYNC_ACK(InvalidPayload)`，设备端标记并停止重发（保留在
  Flash 供诊断，MockDevice 行为如此，真实固件约定待确认）。
- 存储失败 → **不发送任何 ACK**，设备保持未同步。

## 7. 待固件确认清单

- [ ] SOF/字节序/CRC 多项式最终值
- [ ] MEASURE_RESULT 字段顺序与类型（当前 f32 精度是否足够）
- [ ] quality_flags 各位含义
- [ ] probe_profile_id 编码
- [ ] 波形分块大小与样点格式
- [ ] HISTORY_QUERY 批量上限与流控
- [ ] 设备侧 InvalidPayload 处理策略
