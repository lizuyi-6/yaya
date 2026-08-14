using System.Collections.ObjectModel;
using System.Windows;
using DentalStability.Application.Abstractions;
using DentalStability.Application.Services;
using DentalStability.Desktop.Mvvm;
using DentalStability.Device;
using DentalStability.Domain;
using DentalStability.Protocol;

namespace DentalStability.Desktop.ViewModels;

public sealed class DashboardViewModel : ObservableObject
{
    private readonly IDeviceService _deviceService;
    private readonly ISyncService _sync;

    private string _deviceStateText = "未连接";
    private string _deviceName = "—";
    private string _deviceUid = "—";
    private string _battery = "—";
    private string _firmware = "—";
    private string _calibration = "—";
    private string _unsynced = "—";
    private string _pendingCount = "0";
    private string _lastReading = "—";

    public DashboardViewModel(IDeviceService deviceService, ISyncService sync)
    {
        _deviceService = deviceService;
        _sync = sync;
        RecentReadings = new ObservableCollection<MeasurementReading>();

        _deviceService.StateChanged += async (_, _) => await SafeRefreshDeviceAsync();
        _deviceService.StatusReceived += (_, s) =>
        {
            Battery = s.BatteryPercent + "%";
            Unsynced = s.UnsyncedRecordCount.ToString();
        };
        _deviceService.InfoReceived += (_, info) =>
        {
            DeviceName = info.DeviceSn;
            DeviceUid = info.DeviceUid;
            Firmware = info.FirmwareVersion;
            Calibration = info.CalibrationVersion;
        };
        _deviceService.ReadingProcessed += async (_, outcome) =>
        {
            if (outcome.Kind == SyncResultKind.Inserted && outcome.ReadingId is { } id)
                await SafeRefreshAsync();
        };
    }

    public ObservableCollection<MeasurementReading> RecentReadings { get; }

    public string DeviceStateText { get => _deviceStateText; private set => SetProperty(ref _deviceStateText, value); }
    public string DeviceName { get => _deviceName; private set => SetProperty(ref _deviceName, value); }
    public string DeviceUid { get => _deviceUid; private set => SetProperty(ref _deviceUid, value); }
    public string Battery { get => _battery; private set => SetProperty(ref _battery, value); }
    public string Firmware { get => _firmware; private set => SetProperty(ref _firmware, value); }
    public string Calibration { get => _calibration; private set => SetProperty(ref _calibration, value); }
    public string Unsynced { get => _unsynced; private set => SetProperty(ref _unsynced, value); }
    public string PendingCount { get => _pendingCount; private set => SetProperty(ref _pendingCount, value); }
    public string LastReading { get => _lastReading; private set => SetProperty(ref _lastReading, value); }

    public async Task RefreshAsync() => await SafeRefreshAsync();

    private async Task SafeRefreshAsync()
    {
        try
        {
            DeviceStateText = StateName(_deviceService.State);
            if (_deviceService.Client is { } client && client.DeviceName is { } name)
                DeviceName = name;

            var pending = await _sync.GetPendingAsync();
            PendingCount = pending.Count.ToString();

            var recent = await _sync.GetHistoryAsync(new HistoryFilter(Limit: 8));
            WinApp.Current.Dispatcher.Invoke(() =>
            {
                RecentReadings.Clear();
                foreach (var r in recent) RecentReadings.Add(r);
                LastReading = recent.Count > 0
                    ? $"{recent[0].MeasuredAtDevice:yyyy-MM-dd HH:mm} · {recent[0].FrequencyHz:F1} Hz"
                    : "—";
            });
        }
        catch
        {
            // Dashboard refresh must never throw into the UI.
        }
    }

    private async Task SafeRefreshDeviceAsync() => await SafeRefreshAsync();

    private static string StateName(DeviceClientState state) => state switch
    {
        DeviceClientState.Disconnected => "未连接",
        DeviceClientState.Connecting => "连接中…",
        DeviceClientState.Handshaking => "握手…",
        DeviceClientState.Ready => "已就绪",
        DeviceClientState.Measuring => "测量中",
        DeviceClientState.Reconnecting => "重连中…",
        DeviceClientState.Error => "错误",
        _ => state.ToString(),
    };
}
