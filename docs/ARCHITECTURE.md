# 架构边界

## 1. 分层与依赖方向

```text
┌──────────────────────────────┐
│ WPF UI (DentalStability.Desktop)      │  MVVM；只依赖 Application 服务接口
└──────────────┬───────────────┘
               ↓
┌──────────────────────────────┐
│ Application (用例/同步引擎/审计)      │  接口: I*Repository / IDeviceService / ISyncService
└──────┬───────────────┬───────┘
       ↓               ↓
┌──────────────┐  ┌─────────────────────┐
│ Domain       │  │ Device              │
│ 实体/领域规则 │  │ IDeviceTransport    │
└──────────────┘  │ DeviceClient 状态机  │
                  │ ProtocolCodec 之上   │
                  └─────────┬───────────┘
                            ↓
                 ┌──────────────────────┐
                 │ Protocol             │
                 │ FrameCodec / CRC32   │
                 │ 负载编解码（无依赖）   │
                 └──────────┬───────────┘
                            ↓
                 ┌──────────────────────┐
                 │ IDeviceTransport     │
                 │  ├─ MockTransport    │  ← V0.1 进程内，与真实设备同一协议
                 │  └─ BleTransport     │  ← Infrastructure.Bluetooth（V0.2）
                 └──────────────────────┘
```

持久化：`Application → Repository 接口 ← Infrastructure.Persistence（SQLite）`。
UI 与业务层都 **不** 依赖 `BluetoothLEDevice` / `SqliteConnection` / WPF。

## 2. 禁止出现的依赖

- ViewModel → `Windows.Devices.Bluetooth.*`
- ViewModel → `SqliteConnection`
- UI 内解析帧 / 计算 CRC / 管理事务
- 业务层依赖 WPF / WinRT
- BLE 回调直接写数据库（必须经 DeviceService → SyncService → 事务）

## 3. 同步引擎（Application.Services.SyncService）

唯一入口：`ProcessMeasureResultAsync` / `ProcessHistoryRecordAsync` /
`SyncHistoryAsync`。不变量：

1. 校验在事务之前；
2. 存在性检测 + 插入在同一事务内（`UNIQUE(device_uid, record_seq)`）；
3. `COMMIT` 返回后才会发送 `SYNC_ACK`；
4. ACK 发送失败不回滚（数据已持久化，等设备重发）；
5. 重发 → Duplicate → 不重复入库 → 重新 ACK。

`SyncHistoryAsync` 批量 50 条/批，游标写入 `device_sync_states`；批次内有 ACK
失败时游标回退到首个未确认序号，保证重连后不漏。

## 4. Session Token（PII 边界）

- PC 创建 Session → `RandomNumberGenerator` 生成 16 字节 token → `SESSION_ARM`。
- 设备侧仅存 token；`SessionArmPayload` 类型只有 `SessionToken + Flags` 两个字段。
- 离线记录 token = NONE → 入库 `session_id IS NULL` → 「待关联检测」→ 人工绑定。
- 测试 `PatientPii_NeverReachesDevice` 用反射 + 字节级断言保证该边界。

## 5. 时间模型

```text
measured_at_device  设备时钟值（可能不可信）
device_time_valid   设备自报有效性 + TIME_SYNC 佐证
received_at_pc      PC 接收时间（UTC）
synced_at           确认时间
EffectiveTime       有效时用设备时间，否则用 PC 接收时间（UI 标注来源）
```

连接后自动 `TIME_SYNC`；设备时间无效时所有 reading 带 `device_time_valid=false`。

## 6. 审计

`AuditService` 落库 `audit_logs`：login/logout、patient_create/update/archive、
measurement_save/assign/void、device_connect/sync、config_change、backup/restore、
data_export、user_create 等。数据操作一律 archive/void，不做物理删除。

## 7. 测试策略

| 项目 | 覆盖 |
|---|---|
| Protocol.Tests | 编解码回环、CRC、半包/粘包/混合、噪声、未知类型、未来字段、模糊分块 |
| Domain.Tests | Session/Reading 关系、离线、无效设备时间、归档/作废幂等 |
| Sync.Tests | 正常/重复/COMMIT 后断线/存储失败不 ACK/1000 条/多设备同 seq/重启重发 |
| Persistence.Tests | UNIQUE、回滚、重启持久化、迁移幂等、10000 条查询、备份恢复 |
| Integration.Tests | 完整闭环、10 次重复、CRC 拒收、碎片/粘包投递、ACK 丢失恢复、波形中断、断线重连、PII 边界 |
