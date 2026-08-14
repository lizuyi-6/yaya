using DentalStability.Device;
using DentalStability.Device.Mock;
using DentalStability.Protocol;

namespace DentalStability.MockDevice;

/// <summary>
/// Protocol-level MockDevice console (PRD §20). Drives a full DeviceClient ↔
/// MockTransport ↔ MockDeviceCore link in-process, speaks the SAME application
/// protocol as a real device (SC-07), and demonstrates scenarios/fault injection
/// interactively.
/// </summary>
public static class Program
{
    private static DeviceClient? _client;
    private static MockDeviceCore? _core;
    private static MockTransport? _transport;

    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine("=== 种植体稳定度检测系统 · MockDevice（协议级设备模拟器）===");
        Console.WriteLine("与真实设备共用同一 FrameCodec / PayloadCodec / 消息集。");
        Console.WriteLine("命令: connect | scenario <name> | arm | offline | sync | status | demo | quit");

        if (args.Length > 0 && args[0] == "demo")
        {
            return await RunDemoAsync();
        }

        while (true)
        {
            Console.Write("mock> ");
            var line = Console.ReadLine()?.Trim();
            if (string.IsNullOrEmpty(line)) continue;
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            try
            {
                switch (parts[0].ToLowerInvariant())
                {
                    case "connect":
                        await ConnectAsync(null);
                        break;
                    case "scenario":
                        await ConnectAsync(parts.Length > 1 ? parts[1] : "Normal");
                        break;
                    case "arm":
                        await ArmAsync();
                        break;
                    case "offline":
                        _core?.TriggerOfflineMeasurement();
                        Console.WriteLine("已触发一条离线测量（session_token=NONE）。");
                        break;
                    case "sync":
                        await SyncAsync();
                        break;
                    case "status":
                        PrintStatus();
                        break;
                    case "scenarios":
                        Console.WriteLine(string.Join(", ", MockScenarios.All));
                        break;
                    case "quit":
                    case "exit":
                        return 0;
                    default:
                        Console.WriteLine("未知命令。可用: connect, scenario <name>, arm, offline, sync, status, scenarios, demo, quit");
                        break;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"错误: {ex.Message}");
            }
        }
    }

    private static async Task ConnectAsync(string? scenario)
    {
        var cfg = new MockDeviceConfig();
        if (!string.IsNullOrEmpty(scenario))
            MockScenarios.Apply(cfg, scenario);

        _core?.Dispose();
        _transport?.Dispose();
        _core = new MockDeviceCore(cfg);
        _transport = new MockTransport(_core);
        _client?.DisposeAsync().AsTask().Wait();
        _client = new DeviceClient(_transport, new DeviceClientOptions { AutoReconnect = true });
        _client.MessageReceived += (_, e) => Console.WriteLine($"[rx] {e.Message.Type} {Describe(e.Message)}");
        _client.StateChanged += (_, e) => Console.WriteLine($"[state] {e.Previous} -> {e.Current}");

        await _client.ConnectAsync();
        Console.WriteLine($"已连接场景 {scenario ?? "Normal"}。设备: {_core.DeviceUid}");
        await Task.Delay(200);
    }

    private static async Task ArmAsync()
    {
        if (_client is null) throw new InvalidOperationException("请先 connect。");
        var token = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        await _client.SendAsync(MessageType.SessionArm, new SessionArmPayload(Convert.FromHexString(token), 0), FrameFlags.Request);
        Console.WriteLine($"已下发 SESSION_ARM（token={token}），等待设备测量…");
    }

    private static async Task SyncAsync()
    {
        if (_client is null || _core is null) throw new InvalidOperationException("请先 connect。");
        Console.WriteLine($"设备未同步记录: {_core.UnsyncedCount}");
        await _client.SendAsync(MessageType.HistoryQuery, new HistoryQueryPayload(1, 50, 0), FrameFlags.Request);
        await Task.Delay(500);
    }

    private static void PrintStatus()
    {
        if (_client is null || _core is null)
        {
            Console.WriteLine("未连接。");
            return;
        }
        Console.WriteLine($"状态: {_client.State}");
        Console.WriteLine($"设备 UID: {_core.DeviceUid}");
        Console.WriteLine($"Flash 记录数: {_core.StoredCount}，未同步: {_core.UnsyncedCount}");
        Console.WriteLine($"时间有效: {_core.Config.DeviceTimeValid}");
    }

    private static string Describe(DeviceMessage m) => m.Payload switch
    {
        MeasureResultPayload r => $"seq={r.RecordSeq} f={r.FrequencyHz:F1}Hz st={r.StabilityIndex?.ToString("F1") ?? "-"} q={r.QualityGrade} token={(r.SessionToken.Length == 0 ? "NONE" : "set")}",
        DeviceStatusPayload s => $"battery={s.BatteryPercent}% unsynced={s.UnsyncedRecordCount} time={s.TimeStatus}",
        DeviceInfoPayload i => $"uid={i.DeviceUid} fw={i.FirmwareVersion} algo={i.AlgorithmVersion} cal={i.CalibrationVersion}",
        HistoryRecordPayload h => $"seq={h.Record.RecordSeq} more={h.MoreRecordsFollow}",
        SyncAckPayload a => $"seq={a.RecordSeq} status={a.Status}",
        _ => m.Payload?.ToString() ?? "(raw)",
    };

    /// <summary>
    /// Full closed-loop demo without any UI: HELLO → DEVICE_INFO/STATUS → TIME_SYNC →
    /// SESSION_ARM → MEASURE_RESULT → SYNC_ACK → HISTORY sync → repeat/duplicate
    /// handling. Prints every protocol step (SC-03 evidence).
    /// </summary>
    private static async Task<int> RunDemoAsync()
    {
        var core = new MockDeviceCore(new MockDeviceConfig
        {
            InitialUnsyncedHistory = 5,
            MeasurementsPerArm = 2,
        });
        using var transport = new MockTransport(core);
        await using var client = new DeviceClient(transport);

        client.StateChanged += (_, e) => Console.WriteLine($"[state] {e.Previous} -> {e.Current}");
        client.MessageReceived += OnDemoMessage;

        Console.WriteLine("[1] 连接 + HELLO 握手…");
        await client.ConnectAsync();

        Console.WriteLine("[2] TIME_SYNC…");
        await client.SendAsync(MessageType.TimeSync,
            new TimeSyncPayload(TimeSyncDirection.PcToDevice, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), true), FrameFlags.Request);

        Console.WriteLine("[3] SESSION_ARM（只下发 16 字节 token，无患者信息）…");
        var token = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        await client.SendAsync(MessageType.SessionArm, new SessionArmPayload(Convert.FromHexString(token), 0), FrameFlags.Request);

        Console.WriteLine("[4] 等待设备测量…");
        await Task.Delay(1200);

        Console.WriteLine("[5] HISTORY_QUERY（同步离线历史）…");
        await client.SendAsync(MessageType.HistoryQuery, new HistoryQueryPayload(1, 10, 0), FrameFlags.Request);
        await Task.Delay(500);

        Console.WriteLine("[6] 对每条记录发送 SYNC_ACK（生产代码中 ACK 仅在 DB COMMIT 后发送）…");
        foreach (var rec in core.SnapshotRecords().Where(r => !r.Synced).Take(10).ToList())
            await client.SendAsync(MessageType.SyncAck, new SyncAckPayload(core.DeviceUid, rec.Seq, SyncAckStatus.Ok), FrameFlags.Response);
        await Task.Delay(200);

        Console.WriteLine($"[7] 结果: Flash 共 {core.StoredCount} 条记录，未同步 {core.UnsyncedCount} 条。");
        Console.WriteLine("[demo] 闭环演示完成。");
        return 0;
    }

    private static void OnDemoMessage(object? sender, DeviceMessageReceivedEventArgs e)
    {
        var m = e.Message;
        Console.WriteLine($"[rx] {m.Type,-14} seq={m.Sequence,-5} {Describe(m)}");
    }
}
