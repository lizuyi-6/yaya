using System.Collections.ObjectModel;
using System.Windows;
using DentalStability.Application.Services;
using DentalStability.Desktop.Mvvm;
using DentalStability.Device;
using DentalStability.Device.Mock;
using DentalStability.Protocol;

namespace DentalStability.Desktop.ViewModels;

/// <summary>
/// 设备管理 (PRD §08): transport selection, connect/disconnect, scenario-based
/// mock fault injection, device info/status, history sync with progress, protocol
/// issue log. The VM talks ONLY to IDeviceService — no BLE/SQLite access here.
/// </summary>
public sealed class DevicesViewModel : ObservableObject
{
    private readonly IDeviceService _device;

    private string _stateText = "未连接";
    private string _deviceName = "—";
    private string _deviceUid = "—";
    private string _deviceSn = "—";
    private string _hardware = "—";
    private string _firmware = "—";
    private string _algorithm = "—";
    private string _calibration = "—";
    private string _protocolVersion = "—";
    private string _battery = "—";
    private string _unsynced = "—";
    private string _storage = "—";
    private string _timeStatus = "—";
    private string _scenario = "Normal";
    private string _syncProgress = "";
    private bool _busy;

    public DevicesViewModel(IDeviceService device)
    {
        _device = device;
        Issues = new ObservableCollection<string>();

        ConnectCommand = new AsyncRelayCommand(ConnectAsync, () => !Busy && _device.State == DeviceClientState.Disconnected);
        DisconnectCommand = new AsyncRelayCommand(DisconnectAsync, () => !Busy && _device.State != DeviceClientState.Disconnected);
        SyncHistoryCommand = new AsyncRelayCommand(SyncHistoryAsync, () => !Busy && _device.State == DeviceClientState.Ready);
        TriggerOfflineCommand = new AsyncRelayCommand(TriggerOfflineAsync, () => !Busy && _device.State == DeviceClientState.Ready);

        _device.StateChanged += (_, _) => SafeUpdateState();
        _device.InfoReceived += (_, info) => SafeShowInfo(info);
        _device.StatusReceived += (_, status) => SafeShowStatus(status);
        _device.ProtocolIssue += (_, issue) =>
            WinApp.Current.Dispatcher.Invoke(() =>
            {
                Issues.Insert(0, $"{DateTime.Now:HH:mm:ss} {issue}");
                while (Issues.Count > 200) Issues.RemoveAt(Issues.Count - 1);
            });
    }

    public ObservableCollection<string> Issues { get; }

    public IReadOnlyList<string> Scenarios => MockScenarios.All;

    public string StateText { get => _stateText; private set => SetProperty(ref _stateText, value); }
    public string DeviceName { get => _deviceName; private set => SetProperty(ref _deviceName, value); }
    public string DeviceUid { get => _deviceUid; private set => SetProperty(ref _deviceUid, value); }
    public string DeviceSn { get => _deviceSn; private set => SetProperty(ref _deviceSn, value); }
    public string Hardware { get => _hardware; private set => SetProperty(ref _hardware, value); }
    public string Firmware { get => _firmware; private set => SetProperty(ref _firmware, value); }
    public string Algorithm { get => _algorithm; private set => SetProperty(ref _algorithm, value); }
    public string Calibration { get => _calibration; private set => SetProperty(ref _calibration, value); }
    public string ProtocolVersion { get => _protocolVersion; private set => SetProperty(ref _protocolVersion, value); }
    public string Battery { get => _battery; private set => SetProperty(ref _battery, value); }
    public string Unsynced { get => _unsynced; private set => SetProperty(ref _unsynced, value); }
    public string Storage { get => _storage; private set => SetProperty(ref _storage, value); }
    public string TimeStatus { get => _timeStatus; private set => SetProperty(ref _timeStatus, value); }
    public string SyncProgress { get => _syncProgress; private set => SetProperty(ref _syncProgress, value); }

    public string Scenario
    {
        get => _scenario;
        set => SetProperty(ref _scenario, value);
    }

    public bool Busy
    {
        get => _busy;
        private set
        {
            SetProperty(ref _busy, value);
            ConnectCommand.RaiseCanExecuteChanged();
            DisconnectCommand.RaiseCanExecuteChanged();
            SyncHistoryCommand.RaiseCanExecuteChanged();
            TriggerOfflineCommand.RaiseCanExecuteChanged();
        }
    }

    public AsyncRelayCommand ConnectCommand { get; }
    public AsyncRelayCommand DisconnectCommand { get; }
    public AsyncRelayCommand SyncHistoryCommand { get; }
    public AsyncRelayCommand TriggerOfflineCommand { get; }

    public async Task InitializeAsync() => SafeUpdateState();

    private async Task ConnectAsync()
    {
        Busy = true;
        try
        {
            var config = new MockDeviceConfig();
            MockScenarios.Apply(config, Scenario);
            Issues.Insert(0, $"{DateTime.Now:HH:mm:ss} 连接 MockDevice（场景：{Scenario}）…");
            await _device.ConnectMockAsync(config);
            Issues.Insert(0, $"{DateTime.Now:HH:mm:ss} 已连接，TIME_SYNC 完成。");
        }
        finally
        {
            Busy = false;
        }
    }

    private async Task DisconnectAsync()
    {
        Busy = true;
        try
        {
            await _device.DisconnectAsync();
            Issues.Insert(0, $"{DateTime.Now:HH:mm:ss} 已断开。");
        }
        finally
        {
            Busy = false;
        }
    }

    private async Task SyncHistoryAsync()
    {
        Busy = true;
        SyncProgress = "历史同步进行中…";
        var progress = new Progress<SyncProgress>(p =>
            SyncProgress = $"历史同步：{p.Completed}/{p.Total?.ToString() ?? "?"} 条");
        try
        {
            var summary = await _device.SyncHistoryAsync(progress);
            SyncProgress = $"同步完成：新增 {summary.Inserted}，重复 {summary.Duplicates}，拒绝 {summary.Rejected}，ACK 失败 {summary.AckFailures}";
            Issues.Insert(0, $"{DateTime.Now:HH:mm:ss} {SyncProgress}");
        }
        finally
        {
            Busy = false;
        }
    }

    private async Task TriggerOfflineAsync()
    {
        await _device.TriggerOfflineMeasurementAsync();
        Issues.Insert(0, $"{DateTime.Now:HH:mm:ss} 已触发一条离线测量（session_token=NONE）。");
    }

    private void SafeUpdateState() =>
        WinApp.Current.Dispatcher.Invoke(() =>
        {
            StateText = _device.State switch
            {
                DeviceClientState.Disconnected => "未连接",
                DeviceClientState.Connecting => "连接中…",
                DeviceClientState.Handshaking => "握手…",
                DeviceClientState.Ready => "已就绪",
                DeviceClientState.Measuring => "测量中",
                DeviceClientState.Reconnecting => "重连中…",
                DeviceClientState.Error => "错误",
                _ => _device.State.ToString(),
            };
            Busy = false;
            ConnectCommand.RaiseCanExecuteChanged();
            DisconnectCommand.RaiseCanExecuteChanged();
            SyncHistoryCommand.RaiseCanExecuteChanged();
            TriggerOfflineCommand.RaiseCanExecuteChanged();
        });

    private void SafeShowInfo(DeviceInfoPayload info) =>
        WinApp.Current.Dispatcher.Invoke(() =>
        {
            DeviceName = _device.Client?.DeviceName ?? "—";
            DeviceUid = info.DeviceUid;
            DeviceSn = info.DeviceSn;
            Hardware = info.HardwareVersion;
            Firmware = info.FirmwareVersion;
            Algorithm = info.AlgorithmVersion;
            Calibration = info.CalibrationVersion;
            ProtocolVersion = info.ProtocolVersion.ToString();
        });

    private void SafeShowStatus(DeviceStatusPayload status) =>
        WinApp.Current.Dispatcher.Invoke(() =>
        {
            Battery = status.BatteryPercent + "%";
            Unsynced = status.UnsyncedRecordCount.ToString();
            Storage = status.Storage switch
            {
                StorageState.Ok => "正常",
                StorageState.NearFull => "接近写满",
                StorageState.Full => "已满",
                _ => "错误",
            };
            TimeStatus = status.TimeStatus switch
            {
                DeviceTimeStatus.Valid => "有效",
                DeviceTimeStatus.Invalid => "无效",
                _ => "未知",
            };
        });
}
