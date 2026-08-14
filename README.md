# 种植体稳定度检测系统 · PC 上位机 V0.1

Windows PC 上位机（开发基线 V0.1）。设备负责「测量」，上位机负责测量结果的
**临床上下文与生命周期**：患者、种植位点、检测会话、持久化、同步确认、
历史与趋势。本版本完全脱离真实硬件开发，使用协议级 MockDevice 完成闭环。

> 医疗合规提示：本仓库为工程开发基线，未包含任何经临床验证的稳定度判定
> 阈值或诊断结论。所有算法 / 校准 / 协议字段在硬件联合冻结前均为 **暂定**。

---

## 1. 技术栈与架构

| 层 | 项目 | 说明 |
|---|---|---|
| UI | `src/DentalStability.Desktop` | WPF / MVVM（手写基础设施，无 UI 框架依赖） |
| 应用 | `src/DentalStability.Application` | 用例服务、同步引擎、审计、Session Token |
| 设备 | `src/DentalStability.Device` | `IDeviceTransport`、`DeviceClient` 状态机、MockDevice |
| 协议 | `src/DentalStability.Protocol` | FrameCodec / CRC32 / 负载编解码（独立于 BLE） |
| 领域 | `src/DentalStability.Domain` | 实体与领域规则 |
| 基础设施 | `src/DentalStability.Infrastructure` | SQLite、备份、CSV、BLE 接入点 |
| 模拟设备 | `src/DentalStability.MockDevice` | 协议级设备模拟器控制台 |

依赖方向严格单向：`UI → Application → Domain`；设备链路
`Application → DeviceClient → ProtocolCodec → IDeviceTransport`；
持久化 `Application → Repository 接口 → SQLite 实现`。
UI 不解析帧、不算 CRC、不做同步幂等、不碰事务。详见
[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)。

## 2. 环境要求

- Windows 10 19041+ / Windows 11
- .NET SDK **10.0.400**（`global.json` 已固定，`rollForward: latestFeature`）
- 无其他运行时依赖；SQLite 通过 `Microsoft.Data.Sqlite` 内置原生库

## 3. 构建与运行

```powershell
dotnet restore
dotnet build
```

### 启动 PC 上位机

```powershell
dotnet run --project src/DentalStability.Desktop
```

开发基线默认账号：**admin / admin123**（首次启动自动创建）。
**正式部署前必须修改默认密码**（设置页 → 用户管理）。

### 启动 MockDevice 控制台

```powershell
dotnet run --project src/DentalStability.MockDevice -- demo   # 一键协议闭环演示
dotnet run --project src/DentalStability.MockDevice           # 交互模式
```

交互命令：`connect`、`scenario <名称>`、`arm`、`offline`、`sync`、`status`、`scenarios`、`quit`。

### 运行测试

```powershell
dotnet test
```

测试分层：Protocol（半包/粘包/CRC/未来字段）、Domain、Sync（幂等/ACK 顺序/
1000 条/多设备）、Persistence（UNIQUE/回滚/重启/迁移/备份）、Integration（完整闭环）。

## 4. 无硬件完整闭环（SC-03）

1. 登录 → 设备管理页选择场景（如 `Normal`）→ 连接 MockDevice
2. 患者管理：新建患者 → 新建种植位点（FDI）
3. 新建检测：选患者 → 选位点 → 开始检测（创建 Session + SESSION_ARM）
4. 设备测量 → MEASURE_RESULT → 校验 → **事务 COMMIT** → **SYNC_ACK** → 结果展示
5. 历史检测 / 趋势分析查看数据；离线记录在「待关联检测」中绑定患者位点
6. 数据管理：备份 / 恢复 / CSV 导出 / 审计日志

## 5. 关键设计决策（ASSUMPTION / DESIGN DECISION）

- **D1** 应用层协议 V0.1 为内部暂定版本（SOF `A5 5A`，LE，CRC32），字节级
  冻结以 `docs/PROTOCOL-V0.1.md` 为基线，待固件联合确认。
- **D2** `record_seq` 为 64 位单调递增，MockDevice 模拟「清历史不归零」。
- **D3** 同步采用「至少一次传输 + 幂等消费」：`UNIQUE(device_uid, record_seq)`
  落库；ACK 只在 COMMIT 之后发送；重复投递只回 ACK 不重复入库。
- **D4** 离线记录 `session_token = NONE`，入库为「待关联检测」，人工绑定。
- **D5** 时间模型：`measured_at_device + device_time_valid + received_at_pc + synced_at`；
  设备时间无效时趋势用 PC 接收时间并在 UI 标注来源。
- **D6** 稳定度不做红黄绿判定（无临床标定）；仅呈现原始值与版本上下文。
- **D7** MockTransport 为进程内传输，与真实设备共用同一 `FrameCodec` /
  `PayloadCodec` / 消息集；真实 BLE 以 `BleTransport` 替换（见 §6）。
- **D8** 数据库路径默认 `%LOCALAPPDATA%\DentalStability\dentalstability.db`，
  可用环境变量 `DENTALSTABILITY_DATA_PATH` 覆盖（测试/便携部署）。
- **D9** 删除一律 archive / void + 审计，不做物理删除（PRD §15.2）。

## 6. 接入真实 BLE 的最短路径（V0.2）

1. 硬件冻结 E104-BT5005A 的 Service/RX/TX UUID、MTU、分包规则（PRD Q9）
2. 在设置页（或 `system_configs` 表）填入 `ble.service_uuid` / `ble.rx_uuid` /
   `ble.tx_uuid` / `ble.mtu`
3. 用 `Infrastructure.Bluetooth.BleTransport`（已实现扫描/连接/Notify/写入骨架）
   替换 `MockTransport`——业务层零改动
4. 按 [docs/HARDWARE-INTEGRATION-CHECKLIST.md](docs/HARDWARE-INTEGRATION-CHECKLIST.md) 逐项验证

## 7. 仍待外部确认的事项（不阻塞 V0.1）

- 真实 BLE UUID / MTU / 分包规则（PRD Q9）
- 设备固件协议实现与 `PROTOCOL-V0.1` 的逐字段一致性
- 3～5 次重复采集的聚合规则、quality 规则（PRD Q1/Q2）
- `stability_index` 的临床解释与 calibration 映射（PRD Q2）
- 双方向（BUCCAL_LINGUAL / MESIAL_DISTAL）是否强制（PRD Q3）
- 设备断电后绝对时间保持能力（PRD Q8）
- 正式最低 Windows 支持版本矩阵（PRD Q11）

## 8. 目录速览

```text
src/
├── DentalStability.Domain/        领域模型
├── DentalStability.Protocol/      协议帧 + 编解码
├── DentalStability.Device/        传输抽象 + DeviceClient + Mock
├── DentalStability.Application/   服务与同步引擎
├── DentalStability.Infrastructure/ SQLite / 备份 / CSV / BLE
├── DentalStability.Desktop/       WPF 上位机
└── DentalStability.MockDevice/    协议级模拟器控制台
tests/
├── DentalStability.Domain.Tests/
├── DentalStability.Protocol.Tests/
├── DentalStability.Sync.Tests/        同步语义 + 持久化
└── DentalStability.Integration.Tests/ 端到端闭环 + 故障注入
docs/
├── ARCHITECTURE.md
├── PROTOCOL-V0.1.md
└── HARDWARE-INTEGRATION-CHECKLIST.md
```
