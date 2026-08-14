# 种植体稳定度检测系统 · PC 上位机 PRD

**PRODUCT REQUIREMENTS DOCUMENT**

**文档版本：** V0.1  
**产品阶段：** 开发前定义 / 原理样机并行开发阶段  
**产品形态：** Windows PC 上位机  
**通信方式：** BLE  
**本地数据：** SQLite  
**文档状态：** Development Baseline / 待跨模块确认

---

# 00 · 文档信息

| 字段 | 内容 |
|---|---|
| 产品名称 | 种植体稳定度检测系统 PC 上位机 |
| 配套设备 | 手持式种植体稳定度检测仪 |
| 产品目标 | 完成设备连接、患者与种植位点管理、检测记录关联、历史同步、趋势分析、报告输出和数据追溯 |
| 当前阶段 | 可脱离真实硬件进行完整软件开发 |
| 核心原则 | 设备负责“测量”，上位机负责“管理测量结果及临床上下文” |
| 首版部署 | 单机 Windows PC，本地数据库 |
| 后续方向 | 医院网络部署、服务器数据库、多终端数据管理 |

## 00.1 材料基础

现有项目方案已确定：设备端负责磁激励、ADC 采样、FFT、主谐振频率提取、稳定度计算和本地缓存；上位机负责 BLE 管理、患者、牙位、检测记录、趋势、报告与持久化，上位机不参与实时 FFT 或替代设备端检测判定。

项目书同时要求设备和上位机保留唯一记录编号，并采用“上位机数据库成功持久化后再发送同步确认”的机制，以处理断线、重传与重复记录问题。

---

# 01 · 产品背景与目标

## 01.1 背景

种植体稳定度检测设备通过 RFA 谐振频率分析测量种植体—测量杆—骨界面的自由衰减振动，并输出谐振频率及稳定度指标。

设备本体解决：

**能否稳定、快速、重复地得到可信测量结果。**

PC 上位机解决：

**这个结果是谁的、属于哪个种植位点、什么时候测量、由哪台设备及哪版算法产生、与过去相比发生了什么，以及结果能否长期可靠保存和追溯。**

---

## 01.2 产品目标

首版上位机需要形成以下完整闭环：

**患者 → 种植位点 → 建立检测会话 → 设备测量 → 接收结果 → 数据持久化 → 同步确认 → 历史趋势 → 报告/导出**

具体目标：

1. 稳定连接和管理检测设备。
2. 建立患者及 FDI 牙位对应的种植位点档案。
3. 将设备产生的检测结果准确关联至患者与种植位点。
4. 支持实时测量及设备离线历史记录同步。
5. 任何 BLE 断线、重传或软件重启不得造成记录重复或静默丢失。
6. 保存谐振频率、稳定度、质量等级以及算法/校准版本等可追溯信息。
7. 展示同一种植位点随时间变化的稳定度趋势。
8. 生成和导出检测报告。
9. 对关键用户行为、数据操作和配置修改进行审计。
10. 在真实硬件尚未完成时，通过 MockDevice 完成全部软件业务链开发和测试。

---

## 01.3 非目标与系统边界

首版上位机**不负责**：

| 非目标 | 说明 |
|---|---|
| 实时 ADC 采集 | 由设备 MCU 完成 |
| FFT / 主频计算 | 由设备完成 |
| 稳定度指数计算 | 由设备算法完成 |
| 对设备结果重新平均或重新判定 | 避免 PC 与固件产生两套算法 |
| 底层激励参数实时控制 | 属于固件/研发能力，不进入普通临床流程 |
| 替代设备本体异常保护 | 设备自身必须能够独立保证测量和硬件安全 |
| 首版医院服务器部署 | V1 先采用本地数据库 |
| 首版云平台 | 不在 MVP 范围 |
| 未经临床标定直接给出诊疗结论 | 上位机只呈现经过验证的测量指标 |

内部已有项目架构决策同样强调，上位机负责采集、记录、分析等上层能力，但不能替代设备本体的最终能力与保护边界。

---

# 02 · 用户与权限

## 02.1 用户角色

### 管理员

负责：

- 用户创建与禁用
- 权限配置
- 医院信息
- 数据备份与恢复
- 设备维护
- 系统配置
- 操作日志查询

### 医生

负责：

- 患者管理
- 种植位点管理
- 发起检测
- 查看检测结果
- 添加临床备注
- 查看趋势
- 生成报告

### 操作员

负责：

- 患者查询
- 执行检测
- 保存检测结果
- 查看允许范围内的历史数据

默认不具备：

- 用户权限修改
- 数据批量删除
- 标定配置修改
- 系统级设置修改

### 研发 / 维护模式

非普通临床用户。

用于：

- 请求原始波形
- 查看协议日志
- 查看重复采样诊断数据
- 查看设备内部状态
- 调试 BLE
- 查看算法及校准详细版本

该模式应与普通临床模式隔离。

---

# 03 · 核心业务对象

系统不得简单使用“一条 Measurement 记录表示所有概念”。

数据结构定义为：

```text
Patient
   │
   └── ImplantSite
          │
          └── MeasurementSession
                    │
                    └── MeasurementReading
```

## 03.1 Patient

表示患者。

核心信息：

- patient_id
- patient_no
- name
- sex
- birth_date / age
- contact
- attending_doctor
- note
- archived_at

---

## 03.2 ImplantSite

表示患者的一个种植位点，而不只是一串牙位编号。

核心信息：

- site_id
- patient_id
- FDI 牙位
- 种植体系统
- 种植体型号
- 直径
- 长度
- 植入日期
- 推荐/实际探针类型
- 当前状态
- 备注

首版非必要信息允许为空。

---

## 03.3 MeasurementSession

表示一次临床检测行为。

例如：

> 2026-08-13，患者 A，36 号牙，进行一次稳定度复查。

核心信息：

- session_id
- site_id
- operator_id
- device_id
- start_time
- finish_time
- measurement_level
- note
- status

建议预留：

```text
measurement_level:
- IMPLANT
- ABUTMENT
- UNKNOWN
```

首版允许仅使用 `IMPLANT`。

---

## 03.4 MeasurementReading

表示设备产生的一次有效临床测量结果。

核心字段：

```text
reading_id

device_uid
record_seq

session_id
orientation

frequency_hz
stability_index

quality_grade
quality_flags
result_status

measured_at_device
device_time_valid

received_at_pc
synced_at

firmware_version
algorithm_version
calibration_version
probe_profile_id

created_at
```

唯一约束：

```text
UNIQUE(device_uid, record_seq)
```

---

# 04 · 测量语义

## 04.1 Session 与 Reading 分离

一次 Session 可以包含一条或多条 Reading。

例如未来支持不同方向：

```text
Session
├── BUCCAL_LINGUAL
└── MESIAL_DISTAL
```

方向枚举预留：

```text
UNSPECIFIED
BUCCAL_LINGUAL
MESIAL_DISTAL
```

V1 是否强制双方向测量，由后续临床流程确认。

**数据结构必须支持，但 UI 暂不强制。**

---

## 04.2 设备内部重复采集

项目方案规定一次测量可能重复采集 3～5 次。

定义：

> 3～5 次底层采样属于“设备算法过程”，不等同于 3～5 条临床 Reading。

设备负责：

```text
采样 #1
采样 #2
采样 #3
↓
质量判断 / 异常剔除 / 聚合
↓
最终 Reading
```

上位机不得再次：

- FFT；
- 重算主频；
- 重算 DSI；
- 使用另一套规则重新聚合。

研发模式可选获取内部重复采样结果。

---

## 04.3 稳定度指标规则

数据库必须同时保存：

```text
frequency_hz
stability_index
```

不得仅保存稳定度指数。

在正式临床标定完成前，上位机不得硬编码未经验证的：

```text
绿色 = 稳定
黄色 = 警告
红色 = 危险
```

稳定度解释规则后续应与：

```text
algorithm_version
calibration_version
```

建立版本关联。

项目风险表已经明确指出当前“频率到 DSI 映射”仍缺乏临床标定。

---

# 05 · 核心业务流程

## 05.1 PC 在线检测

```text
用户登录
↓
连接设备
↓
选择 / 新建患者
↓
选择 Implant Site
↓
创建 MeasurementSession
↓
生成 session_token
↓
向设备 ARM 当前 Session
↓
医生操作设备完成检测
↓
设备返回 MEASURE_RESULT
↓
协议校验
↓
数据库事务保存
↓
事务 COMMIT
↓
向设备发送 SYNC_ACK
↓
结果展示
↓
完成 Session
```

---

## 05.2 设备离线检测

设备允许在 PC 不在线情况下产生检测记录时：

```text
设备独立检测
↓
写入本地 Flash
↓
session_token = NONE
↓
记录状态 UNSYNCED
```

PC 后续连接：

```text
发现设备未同步记录
↓
请求 HISTORY_RECORD
↓
保存到数据库
↓
记录进入“待关联”
↓
用户选择患者和 Implant Site
↓
创建/关联 Session
```

---

## 05.3 历史同步

```text
PC 查询设备未同步数量
↓
设备返回记录范围
↓
PC 请求历史记录
↓
CRC / 业务字段校验
↓
INSERT OR IGNORE
↓
COMMIT
↓
SYNC_ACK
↓
下一条
```

数据库成功提交以前**绝对不得发送 ACK**。

项目书已经规定该数据安全顺序。

---

# 06 · 功能需求总览

| 模块 | 能力 | 优先级 |
|---|---|---|
| 登录与权限 | 用户、角色、登录、密码 | P0 |
| 工作台 | 当前设备、患者、检测入口、待同步状态 | P0 |
| 患者管理 | 新建、编辑、查询、归档 | P0 |
| Implant Site | FDI 牙位、种植体信息、历史 | P0 |
| 设备管理 | BLE 扫描、连接、信息和状态 | P0 |
| 检测中心 | Session、结果接收、保存、备注 | P0 |
| 同步引擎 | 实时、离线历史、幂等、断点恢复 | P0 |
| 历史记录 | 按患者/牙位/时间查询 | P0 |
| 趋势分析 | 稳定度与频率时间趋势 | P0 |
| 操作日志 | 核心操作可追溯 | P0 |
| 数据备份 | 本地备份与恢复 | P0 |
| 报告中心 | PDF、打印 | P1 |
| CSV/Excel | 数据导出 | P1 |
| 患者导入 | 批量导入 | P1 |
| 波形查看器 | 研发波形查看 | P1 |
| 协议调试 | 原始 Frame / 日志 | P1 |
| 多医院/服务器 | 网络数据库 | P2 |
| 云端管理 | 云同步 | P2 |

原项目书已经定义患者、设备、检测、趋势、报告、数据管理、系统配置和操作日志等功能域。

---

# 07 · 页面与信息架构

```text
登录

└── 工作台
    ├── 新建检测
    ├── 患者管理
    ├── 历史检测
    ├── 趋势分析
    ├── 报告中心
    ├── 设备管理
    ├── 数据管理
    └── 系统设置
```

---

## 07.1 工作台

展示：

- 当前连接设备
- 设备电量
- 固件版本
- 校准版本
- 未同步记录数量
- 最近一次检测
- 待关联检测数量
- 快速“新建检测”入口

工作台不做大型数据 Dashboard。

核心目标是：

> 用户进入软件后，几秒内知道“设备能不能测”和“下一步去哪”。

---

## 07.2 患者详情

结构：

```text
患者信息

种植位点
├── #16
├── #36
└── #46
```

进入位点后显示：

```text
Implant Site #36

基本资料

稳定度趋势

检测时间线
├── 2026-08-13
├── 2026-07-20
└── 2026-06-25
```

---

## 07.3 检测页面

页面重点：

### 检测前

展示：

- 患者
- 牙位
- 设备状态
- 探针/配置状态
- 连接状态

### 检测中

展示：

- “等待设备测量”
- 设备工作状态
- 不展示虚假的百分比进度

### 检测完成

核心结果：

```text
稳定度指数      72

谐振频率        7.83 kHz

信号质量        GOOD

检测时间
设备编号
算法版本
校准版本
```

操作：

```text
[再次测量]
[保存备注]
[完成检测]
```

---

# 08 · 设备管理

## 08.1 设备发现

支持：

- BLE 扫描
- 显示设备名称
- SN
- 信号强度
- 已连接状态
- 最近连接设备优先

---

## 08.2 DEVICE_INFO

连接完成后自动获取：

```text
device_uid
device_sn

hardware_version
firmware_version

algorithm_version
calibration_version

protocol_version

capability_flags
```

---

## 08.3 DEVICE_STATUS

至少支持：

```text
battery
working_state
unsynced_record_count
current_error
storage_state
device_time_status
```

---

## 08.4 设备状态机

建议：

```text
DISCONNECTED
↓
CONNECTING
↓
HANDSHAKING
↓
READY
↓
MEASURING
↓
READY

异常：
ERROR
RECONNECTING
```

UI 不允许自行猜测设备状态。

必须由 DeviceClient 的统一状态机驱动。

---

# 09 · 通信架构

软件不得直接把 BLE API 写进业务代码。

统一抽象：

```text
IDeviceTransport
      │
 ┌────┴─────┐
 │          │
BLE       Mock
      │
ProtocolCodec
      │
DeviceClient
      │
Application
```

真实硬件未到之前：

```text
MockTransport
```

真实设备接入以后：

```text
BleTransport
```

上层业务无需修改。

---

# 10 · 应用层协议要求

BLE 仅承担字节传输。

上层协议必须自行处理：

- 消息类型；
- 协议版本；
- 长度；
- 序号；
- 校验；
- 拆包；
- 粘包；
- 重传；
- 业务幂等。

## 10.1 推荐 Frame

```text
SOF             2 Byte
ProtocolVersion 1 Byte
MessageType     1 Byte
Flags           1 Byte
Sequence        2 Byte
PayloadLength   2 Byte
Payload         N Byte
CRC32           4 Byte
```

首版推荐：

```text
SOF = A5 5A
Endian = Little Endian
```

具体字节级协议最终由固件与上位机联合冻结。

---

## 10.2 P0 消息

```text
HELLO_REQ
HELLO_RSP

DEVICE_INFO
DEVICE_STATUS

TIME_SYNC

SESSION_ARM
SESSION_CLEAR

MEASURE_EVENT
MEASURE_RESULT

HISTORY_QUERY
HISTORY_RECORD

SYNC_ACK

ERROR
```

P1：

```text
WAVEFORM_REQUEST
WAVEFORM_CHUNK

DIAGNOSTIC_INFO
CONFIG_GET
```

---

# 11 · 记录唯一性

禁止仅使用：

```text
record_id = 100
```

作为全局唯一标识。

统一定义：

```text
RecordKey
=
device_uid + record_seq
```

其中：

```text
device_uid
```

为设备不可变技术身份。

```text
record_seq
```

为设备单调递增 64 位记录序号。

规则：

1. 清除历史不得重置 record_seq。
2. 恢复普通配置不得重置 record_seq。
3. 同一设备的 record_seq 不得重复。
4. 数据库以 `(device_uid, record_seq)` 建 UNIQUE。
5. 设备 SN 仅作为人类可读编号，不承担唯一数据主键职责。

---

# 12 · 同步一致性

同步采用：

> **至少一次传输 + 幂等消费**

而不是假定 BLE 能够“恰好一次”交付。

典型异常：

```text
PC 收到 Record 382
↓
数据库已经 COMMIT
↓
准备 ACK
↓
BLE 断开
```

设备没有收到 ACK，会再次发送 Record 382。

PC 第二次：

```text
发现 UNIQUE(device_uid, record_seq)
已经存在
↓
不重复 INSERT
↓
再次发送 ACK
```

最终数据库仍只有一条记录。

---

# 13 · 时间模型

至少保存：

```text
measured_at_device
device_time_valid

received_at_pc
synced_at
```

不得把“PC 收到时间”等价为“临床测量时间”。

PC 连接设备以后执行：

```text
TIME_SYNC
```

如果设备自身时间无效：

```text
device_time_valid = false
```

UI 必须能区分时间来源。

---

# 14 · 原始波形

项目当前每次采样约为：

- 100 kSPS；
- 4096 点；
- 16 bit ADC；
- 有效窗口约 40.96 ms。

单条原始 ADC 波形约 8 KiB。

默认临床流程：

```text
不请求
不传输
不保存
```

研发 / 故障追溯：

```text
WAVEFORM_REQUEST
↓
WAVEFORM_CHUNK × N
↓
完整性校验
↓
作为附件保存
```

项目书原设计同样要求正常仅传输摘要，波形仅在研发、追溯或明确请求时传输。

---

# 15 · 数据库

首版采用 SQLite。

建议核心表：

```text
users

patients
implant_sites

measurement_sessions
measurement_readings

waveform_attachments

devices
device_sync_states

reports

audit_logs
system_configs
```

---

## 15.1 MeasurementReading 核心约束

```text
UNIQUE(device_uid, record_seq)

frequency_hz NOT NULL
quality_grade NOT NULL

firmware_version
algorithm_version
calibration_version
```

`stability_index` 在算法尚未产生有效值的研发阶段允许 Nullable。

---

## 15.2 数据删除

临床业务数据原则上采用：

```text
archive / void
```

而不是物理删除。

例如：

```text
patients.archived_at

measurement_sessions.voided_at
measurement_sessions.void_reason
```

所有相关操作进入 AuditLog。

---

# 16 · 趋势分析

趋势核心维度：

```text
Patient
+
ImplantSite
+
Time
```

支持：

### 稳定度趋势

X：

```text
measurement time
```

Y：

```text
stability_index
```

### 频率趋势

Y：

```text
frequency_hz
```

支持：

- 查看单个种植位点；
- 多次测量比较；
- 查看具体数值；
- 查看每次测量设备和算法版本；
- 对方向测量进行区分。

不得在无验证依据时自动生成医疗诊断结论。

---

# 17 · 报告中心

P1。

报告至少包含：

- 医院信息；
- 患者基本信息；
- FDI 牙位；
- 种植位点；
- 检测日期；
- 稳定度；
- 谐振频率；
- 信号质量；
- 趋势图；
- 医生备注；
- 设备编号；
- 报告生成时间。

支持：

```text
PDF
打印
```

Report 保存：

```text
report_id
template_version
generated_at
generated_by
related_measurements
file_path
file_hash
```

---

# 18 · 数据导入导出与备份

## P0

- SQLite 数据库自动备份；
- 手动备份；
- 恢复验证；
- 数据路径配置。

## P1

- CSV 导出；
- Excel 导出；
- 患者批量导入；
- 检测数据导出。

任何包含患者信息的导出操作进入审计日志。

---

# 19 · 隐私、安全和审计

## 19.1 患者数据边界

设备端默认不得保存：

- 患者姓名；
- 手机号；
- 身份证号；
- 完整病例信息。

PC 向设备只发送：

```text
session_token
```

必要时可增加不具备直接身份含义的：

```text
patient_ref
```

但优先仅使用 Session Token。

---

## 19.2 Session Token

PC：

```text
创建 MeasurementSession
↓
生成随机 session_token
↓
SESSION_ARM
```

Device：

```text
MEASURE_RESULT {
    session_token
    ...
}
```

设备无需知道患者是谁。

---

## 19.3 权限

普通临床用户不得修改：

- 算法参数；
- DSI 映射；
- 校准配置；
- 底层采样参数；
- 激励参数。

这些配置属于设备/研发/维护域。

---

## 19.4 AuditLog

至少记录：

```text
login
logout

patient_create
patient_update
patient_archive

measurement_save
measurement_void

report_generate
data_export

backup
restore

device_connect

config_change
```

字段：

```text
user
action
object_type
object_id
time
result
details
```

---

# 20 · MockDevice

真实硬件不得成为 PC 上位机开发的前置条件。

开发初期必须提供协议级 MockDevice。

MockDevice 与真实设备使用**完全相同的应用层协议**。

## 20.1 必测场景

1. 正常连接。
2. 正常测量。
3. 测量失败。
4. 信号质量差。
5. 同一记录重复发送。
6. CRC 错误。
7. 半包。
8. 粘包。
9. 随机 BLE 断线。
10. COMMIT 前断线。
11. COMMIT 后 ACK 前断线。
12. 1000 条历史记录同步。
13. 两台设备 record_seq 相同。
14. device_time 无效。
15. 无 session_token 的离线记录。
16. 未知 MessageType。
17. 新协议增加字段。
18. 波形传输中断。
19. PC 强制退出后恢复。
20. 设备存储接近满。

---

# 21 · 非功能需求

## 21.1 稳定性

- 单条记录重复传输不得造成重复入库。
- 软件异常退出后已 COMMIT 数据不得丢失。
- BLE 断线不得导致 UI 卡死。
- 重连后自动恢复设备状态。
- 历史同步支持至少 1000 条设备记录。

项目目标本身要求设备至少保存 1000 条测量记录。

---

## 21.2 性能

目标：

- 普通页面操作无明显阻塞；
- 数据库查询 10000 条记录时保持正常交互；
- 1000 条历史同步不得阻塞主 UI；
- 趋势查询采用异步加载；
- BLE 数据解析不得运行于 UI 主线程。

---

## 21.3 可维护性

业务层不得直接依赖：

```text
WPF
BluetoothLEDevice
SQLiteConnection
```

接口应抽象为：

```text
IDeviceTransport
IDeviceClient
IMeasurementRepository
IPatientRepository
IReportService
```

---

## 21.4 可追溯性

每条测量结果必须可以回答：

> 谁测的？

> 什么时候测的？

> 哪台设备测的？

> 哪版固件产生的？

> 哪版算法计算的？

> 哪版标定产生的？

> 使用哪个探针配置？

> 后续是否被作废或修改关联？

---

# 22 · 技术实现建议

首版默认：

```text
C#
.NET
WPF
MVVM

SQLite

Windows BLE APIs
```

建议工程结构：

```text
DentalStability.sln

src/
├── DentalStability.Domain
├── DentalStability.Application
├── DentalStability.Protocol
├── DentalStability.Device
├── DentalStability.Infrastructure
│   ├── Bluetooth
│   ├── Persistence
│   └── Reporting
├── DentalStability.Desktop
└── DentalStability.MockDevice

tests/
├── Domain.Tests
├── Protocol.Tests
├── Sync.Tests
└── Integration.Tests
```

本节属于当前开发建议，不构成医疗产品技术栈的不可变约束。

---

# 23 · MVP 范围

## V0.1 —— 无硬件开发基线

完成：

- Domain Model；
- SQLite；
- Protocol Codec；
- DeviceClient；
- MockDevice；
- 同步引擎；
- 患者管理；
- Implant Site；
- 检测 Session；
- Reading 保存；
- 历史查询；
- 基础趋势；
- 审计。

不接真实 BLE。

---

## V0.2 —— 真实 BLE 接入

完成：

```text
MockTransport
↓
BleTransport
```

重点验证：

- GATT；
- 分包；
- MTU；
- 吞吐；
- 断线；
- 重连；
- 历史同步；
- 真机时间；
- 固件协议实现一致性。

---

## V0.5 —— 工程样机版

增加：

- 完整 UI；
- PDF 报告；
- 导出；
- 备份恢复；
- 波形研发模式；
- 完整权限；
- 完整日志。

项目实施计划本身把完整 UI、BLE、存储以及 PC 上位机原型放在工程样机阶段，并在后续调试阶段继续优化 BLE 与上位机流程。

---

# 24 · P0 验收标准

满足以下条件才视为上位机核心链路完成：

### AC-01

无真实硬件情况下，可以由 MockDevice 完成：

```text
患者
→ 牙位
→ Session
→ 测量
→ 入库
→ ACK
→ 趋势
```

完整闭环。

### AC-02

同一：

```text
device_uid + record_seq
```

连续发送 10 次，数据库只产生一条 Reading。

### AC-03

数据库 COMMIT 后、ACK 前强制断线，重新连接后不得产生重复数据。

### AC-04

数据库写入失败时不得向设备发送 SYNC_ACK。

### AC-05

可以同步至少 1000 条设备历史记录。

### AC-06

1000 条同步过程中 UI 不冻结。

### AC-07

不同设备具有相同 record_seq 时记录不冲突。

### AC-08

离线记录没有 Session Token 时可以进入“待关联检测”，之后人工绑定患者和牙位。

### AC-09

患者姓名等直接身份信息不写入模拟设备 Flash 数据模型。

### AC-10

每条 Reading 可以查询对应：

```text
Device
Firmware
Algorithm
Calibration
Probe Profile
Operator
```

### AC-11

未经授权用户不能修改设备/算法/校准类配置。

### AC-12

患者归档、检测作废、数据导出和配置修改均产生 AuditLog。

### AC-13

BLE 收到错误 CRC Frame 后不会入库或导致客户端崩溃。

### AC-14

Frame 任意拆分成多个 Transport Chunk 后仍可正确解析。

### AC-15

多 Frame 粘在同一 Chunk 中仍可逐条解析。

---

# 25 · 开发前待确认事项

以下问题是目前真正需要跨团队确认的内容。

## 算法

**Q1.** 3～5 次重复采集最终如何形成一次 Reading？

需要输出：

- 聚合规则；
- 无效条件；
- quality 规则；
- 是否保留子结果。

**Q2.** stability_index 当前正式定义是什么？

需要明确：

- 数值范围；
- 无效值；
- 临床解释是否已经具备验证依据；
- calibration_version 规则。

---

## 临床 / 产品

**Q3.** 首版是否要求：

```text
BUCCAL_LINGUAL
+
MESIAL_DISTAL
```

双方向测量？

**Q4.** 首版只测 Implant Level，还是需要支持 Abutment Level？

---

## 固件

**Q5.** 是否允许设备脱离 PC 独立检测？

**Q6.** `record_seq` 能否保证：

```text
64 bit
永久递增
清历史不归零
```

**Q7.** 固件能否暴露：

```text
firmware_version
algorithm_version
calibration_version
probe_profile_id
```

---

## 时间系统

**Q8.** 设备断电、重启后能否保持可信绝对时间？

如果不能，需要正式规定：

```text
device_time_valid
```

机制。

---

## BLE / 硬件

**Q9.** 冻结以下内容：

- Service UUID；
- RX Characteristic UUID；
- TX Characteristic UUID；
- Write 类型；
- Notify 类型；
- MTU；
- 最大 Payload；
- UART / BLE 分包行为；
- Connection Interval；
- BLE pairing / bonding 能力。

**Q10.** 当前 BLE 模块是否满足正式医疗产品的供应链、生命周期和使用场景要求，应在工程定板前由硬件/采购/注册侧确认。

---

## 软件部署

**Q11.** 正式最低 Windows 支持版本是什么？

需要最终形成明确矩阵，而不是只写：

> Windows 系统。

---

# 26 · 开发前冻结项

以下内容确认后进入 **Baseline V0.1**，原则上硬件和软件共同遵守：

### 必须冻结

1. 设备 / 上位机责任边界。
2. MeasurementSession / MeasurementReading 语义。
3. RecordKey 规则。
4. Protocol Frame 基础结构。
5. Protocol Version 规则。
6. MEASURE_RESULT 核心字段。
7. ACK 与幂等同步语义。
8. Device Time 语义。
9. Session Token 机制。
10. PII 不下设备原则。
11. Firmware / Algorithm / Calibration 可追溯要求。

### 暂不冻结

1. 页面视觉。
2. 图表样式。
3. ORM。
4. PDF 库。
5. UI 控件库。
6. 报告视觉模板。
7. CSV/Excel 实现库。
8. 数据库未来服务器化方案。
9. 波形文件格式。
10. 最终稳定度临床颜色和阈值。

---

# 27 · 产品核心原则

整个 V1 开发围绕以下原则执行：

> **设备负责测量，上位机负责结果的临床上下文和生命周期。**

> **上位机不重新实现设备测量算法。**

> **Session 与 Reading 分离。**

> **频率与稳定度同时保存。**

> **每条结果都携带算法、校准和设备版本上下文。**

> **患者 PII 不进入手持设备。**

> **BLE 只是 Transport，业务协议独立存在。**

> **数据先持久化，再 ACK。**

> **允许重复传输，但绝不允许重复入库。**

> **先用 MockDevice 把整个系统做完，再让真实硬件替换 Transport。**

> **所有还没有临床或工程证据支持的能力，都不得在软件中伪装成已经成立的事实。**