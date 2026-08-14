# Real Hardware Integration Checklist（真实 BLE 接入清单）

> 目标：把 `MockTransport` 替换为 `Infrastructure.Bluetooth.BleTransport`，
> 业务层、同步引擎、数据库、UI **零改动**。当前状态：BLE 代码骨架已就位
> （扫描 / 连接 / Notify / 写入），等待 E104-BT5005A 参数冻结（PRD Q9）。

## 1. 需要硬件侧提供 / 冻结的参数

| 参数 | 代码位置 | 状态 |
|---|---|---|
| Service UUID | `ble.service_uuid`（system_configs，设置页可改） | 待硬件确认 |
| RX Characteristic UUID | `ble.rx_uuid` | 待硬件确认 |
| TX Characteristic UUID | `ble.tx_uuid` | 待硬件确认 |
| MTU / 最大写入长度 | `ble.mtu`（配置入口已留，BleTransport 尚未按 MTU 分片写入） | 待硬件确认 |
| Connection Interval | — | 待硬件确认 |
| Write 类型（With/Without Response） | `BleTransport.SendAsync` 当前使用 WriteWithoutResponse | 待硬件确认 |
| 分包行为（一次 Notify 的字节数 / 是否合并帧） | FrameCodec 已支持任意分块，无需固件改动 | 已覆盖 |
| Pairing / Bonding 能力 | 未实现（V0.1 不接真实 BLE） | 待硬件确认 |

## 2. 接线步骤（代码侧）

1. 设置页（或数据库 `system_configs`）填入上面三个 UUID。
2. 在 DeviceService 增加「连接 BLE 设备」入口：用 `BleScanner.ScanAsync`
   选择设备 → 构造 `BleTransport(new BleTransportConfig(address, serviceUuid, rxUuid, txUuid))`
   → 交给 `DeviceClient`（与 Mock 完全相同的构造方式）。
3. `DeviceClient` / `SyncService` / UI 不需要任何修改。
4. 删除或保留 Mock 入口（建议保留，作为回归测试设备）。

## 3. 联调验证清单（按 PRD §20.1 逐项跑真实设备）

- [ ] 正常连接 + HELLO + DEVICE_INFO/STATUS
- [ ] TIME_SYNC 双向、设备时间无效位
- [ ] SESSION_ARM / SESSION_CLEAR、session_token 仅 token
- [ ] 正常实时测量 → 入库 → ACK
- [ ] 测量失败 / 低质量信号
- [ ] 同一记录重复发送（10 次 → 1 行）
- [ ] CRC 错误帧不崩溃不入库
- [ ] 半包 / 粘包（在 BLE 真实 MTU 下自然发生）
- [ ] 随机断线 → 自动重连 → 状态机一致
- [ ] COMMIT 后 ACK 前断线 → 重连 → 重发 → 不重复
- [ ] 1000 条历史同步（UI 不冻结）
- [ ] 两台设备相同 record_seq
- [ ] device time invalid
- [ ] 无 token 离线记录 → 待关联 → 绑定
- [ ] 未知 MessageType / 未来字段
- [ ] 波形传输中断
- [ ] PC 强制退出后重启恢复
- [ ] 设备存储接近满

## 4. 固件侧约束（与固件团队对齐）

- `record_seq`：64 位、单调递增、清历史不归零（PRD §11）
- 未收到 `SYNC_ACK` 的记录保持 UNSYNCED 并在 `HISTORY_QUERY` 时重发
- `MEASURE_RESULT` 字段顺序与 `docs/PROTOCOL-V0.1.md` 一致（冻结前会签）
- 设备 Flash 不保存任何患者 PII；只保存 token 与测量数据
- 设备固件版本 / 算法版本 / 校准版本 / probe_profile_id 必须随结果上报

## 5. 已知缺口（V0.1 有意不做，V0.2 完成）

- BleTransport 的 MTU 感知分片写入
- 连接参数（Connection Interval）请求
- Bonding / 加密链路
- 蓝牙扫描的设备筛选与最近连接优先排序 UI
