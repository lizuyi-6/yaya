using System.Collections.ObjectModel;
using System.Windows;
using DentalStability.Application.Services;
using DentalStability.Desktop.Mvvm;
using DentalStability.Device;
using DentalStability.Domain;
using DentalStability.Protocol;

namespace DentalStability.Desktop.ViewModels;

/// <summary>
/// 检测中心 (PRD §05.1): patient → implant site → session → arm device →
/// wait for MEASURE_RESULT → show result → complete session.
/// The PC only sends the opaque session token to the device — never patient data.
/// </summary>
public sealed class MeasurementViewModel : ObservableObject
{
    private readonly IPatientService _patients;
    private readonly ISessionService _sessions;
    private readonly IDeviceService _device;
    private readonly ISyncService _sync;
    private readonly AppSession _session;

    private string _searchText = "";
    private Patient? _selectedPatient;
    private ImplantSite? _selectedSite;
    private MeasurementSession? _currentSession;
    private string _newSiteFdi = "36";
    private string _newSiteSystem = "";
    private string _newSiteModel = "";
    private string _statusText = "请选择患者与种植位点后开始检测";
    private string _phase = "prepare"; // prepare | armed | measuring | result
    private string _resultStability = "—";
    private string _resultFrequency = "—";
    private string _resultQuality = "—";
    private string _resultTime = "—";
    private string _resultDevice = "—";
    private string _resultFirmware = "—";
    private string _resultAlgorithm = "—";
    private string _resultCalibration = "—";
    private string _resultTimeSource = "—";
    private string _note = "";

    public MeasurementViewModel(
        IPatientService patients, ISessionService sessions, IDeviceService device,
        ISyncService sync, AppSession session)
    {
        _patients = patients;
        _sessions = sessions;
        _device = device;
        _sync = sync;
        _session = session;
        Patients = new ObservableCollection<Patient>();
        Sites = new ObservableCollection<ImplantSite>();

        SearchCommand = new AsyncRelayCommand(SearchAsync);
        CreateSiteCommand = new AsyncRelayCommand(CreateSiteAsync, () => SelectedPatient is not null);
        StartSessionCommand = new AsyncRelayCommand(StartSessionAsync,
            () => SelectedSite is not null && _device.State == DeviceClientState.Ready && CurrentSession is null);
        MeasureAgainCommand = new AsyncRelayCommand(MeasureAgainAsync,
            () => CurrentSession is not null && _device.State == DeviceClientState.Ready);
        CompleteSessionCommand = new AsyncRelayCommand(CompleteSessionAsync, () => CurrentSession is not null);

        _device.ReadingProcessed += OnReadingProcessed;
        _device.MeasurementEventReceived += OnMeasurementEvent;
    }

    public ObservableCollection<Patient> Patients { get; }
    public ObservableCollection<ImplantSite> Sites { get; }

    public string SearchText { get => _searchText; set => SetProperty(ref _searchText, value); }
    public Patient? SelectedPatient
    {
        get => _selectedPatient;
        set
        {
            if (SetProperty(ref _selectedPatient, value))
            {
                _ = LoadSitesAsync();
                CreateSiteCommand.RaiseCanExecuteChanged();
                StartSessionCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public ImplantSite? SelectedSite
    {
        get => _selectedSite;
        set
        {
            SetProperty(ref _selectedSite, value);
            StartSessionCommand.RaiseCanExecuteChanged();
        }
    }

    public MeasurementSession? CurrentSession { get => _currentSession; private set => SetProperty(ref _currentSession, value); }

    public string NewSiteFdi { get => _newSiteFdi; set => SetProperty(ref _newSiteFdi, value); }
    public string NewSiteSystem { get => _newSiteSystem; set => SetProperty(ref _newSiteSystem, value); }
    public string NewSiteModel { get => _newSiteModel; set => SetProperty(ref _newSiteModel, value); }

    public string StatusText { get => _statusText; private set => SetProperty(ref _statusText, value); }
    public string Phase { get => _phase; private set => SetProperty(ref _phase, value); }
    public string Note { get => _note; set => SetProperty(ref _note, value); }

    public string ResultStability { get => _resultStability; private set => SetProperty(ref _resultStability, value); }
    public string ResultFrequency { get => _resultFrequency; private set => SetProperty(ref _resultFrequency, value); }
    public string ResultQuality { get => _resultQuality; private set => SetProperty(ref _resultQuality, value); }
    public string ResultTime { get => _resultTime; private set => SetProperty(ref _resultTime, value); }
    public string ResultDevice { get => _resultDevice; private set => SetProperty(ref _resultDevice, value); }
    public string ResultFirmware { get => _resultFirmware; private set => SetProperty(ref _resultFirmware, value); }
    public string ResultAlgorithm { get => _resultAlgorithm; private set => SetProperty(ref _resultAlgorithm, value); }
    public string ResultCalibration { get => _resultCalibration; private set => SetProperty(ref _resultCalibration, value); }
    public string ResultTimeSource { get => _resultTimeSource; private set => SetProperty(ref _resultTimeSource, value); }

    public AsyncRelayCommand SearchCommand { get; }
    public AsyncRelayCommand CreateSiteCommand { get; }
    public AsyncRelayCommand StartSessionCommand { get; }
    public AsyncRelayCommand MeasureAgainCommand { get; }
    public AsyncRelayCommand CompleteSessionCommand { get; }

    public async Task InitializeAsync()
    {
        await SearchAsync();
    }

    private async Task SearchAsync()
    {
        var list = await _patients.SearchAsync(SearchText, includeArchived: false);
        WinApp.Current.Dispatcher.Invoke(() =>
        {
            Patients.Clear();
            foreach (var p in list) Patients.Add(p);
        });
    }

    private async Task LoadSitesAsync()
    {
        var list = SelectedPatient is null
            ? new List<ImplantSite>()
            : await _patients.GetSitesAsync(SelectedPatient.Id);
        WinApp.Current.Dispatcher.Invoke(() =>
        {
            Sites.Clear();
            foreach (var s in list) Sites.Add(s);
            SelectedSite = Sites.Count == 1 ? Sites[0] : null;
        });
    }

    private async Task CreateSiteAsync()
    {
        if (SelectedPatient is null) return;
        if (string.IsNullOrWhiteSpace(NewSiteFdi)) throw new InvalidOperationException("请填写 FDI 牙位（如 36）。");
        var site = await _patients.CreateSiteAsync(new ImplantSite
        {
            PatientId = SelectedPatient.Id,
            FdiTooth = NewSiteFdi.Trim(),
            ImplantSystem = string.IsNullOrWhiteSpace(NewSiteSystem) ? null : NewSiteSystem.Trim(),
            ImplantModel = string.IsNullOrWhiteSpace(NewSiteModel) ? null : NewSiteModel.Trim(),
        });
        await LoadSitesAsync();
        SelectedSite = Sites.FirstOrDefault(s => s.Id == site.Id);
    }

    private async Task StartSessionAsync()
    {
        if (SelectedSite is null) return;
        CurrentSession = await _sessions.CreateSessionAsync(
            SelectedSite.Id, _session.CurrentUser?.Id, _device.Client?.DeviceUid);
        Phase = "armed";
        StatusText = "正在向设备下发检测会话 (SESSION_ARM)…";
        await _device.ArmSessionAsync(CurrentSession);
        Phase = "measuring";
        StatusText = "等待设备测量…";
        MeasureAgainCommand.RaiseCanExecuteChanged();
        CompleteSessionCommand.RaiseCanExecuteChanged();
    }

    private async Task MeasureAgainAsync()
    {
        if (CurrentSession is null) return;
        Phase = "measuring";
        StatusText = "等待设备再次测量…";
        await _device.ArmSessionAsync(CurrentSession);
    }

    private async Task CompleteSessionAsync()
    {
        if (CurrentSession is null) return;
        CurrentSession.Note = Note;
        await _sessions.CompleteAsync(CurrentSession.Id);
        CurrentSession = null;
        Phase = "prepare";
        StatusText = "检测会话已完成。";
    }

    private async void OnReadingProcessed(object? sender, SyncOutcome outcome)
    {
        if (CurrentSession is null || outcome.Kind != SyncResultKind.Inserted) return;
        var readings = await _sync.GetReadingsBySessionAsync(CurrentSession.Id);
        var latest = readings.OrderByDescending(r => r.Id).FirstOrDefault();
        if (latest is null) return;

        WinApp.Current.Dispatcher.Invoke(() => ShowReading(latest));
    }

    private void OnMeasurementEvent(object? sender, MeasureEventPayload evt)
    {
        if (evt.EventType == MeasureEventType.Started)
            StatusText = "设备测量中…";
        else if (evt.EventType == MeasureEventType.Completed)
            StatusText = "测量完成，等待结果入库与确认 (SYNC_ACK)…";
        else if (evt.EventType == MeasureEventType.Failed)
            StatusText = "设备报告测量失败。";
    }

    private void ShowReading(MeasurementReading r)
    {
        Phase = "result";
        StatusText = "已收到测量结果（数据库已提交，已向设备发送 SYNC_ACK）";
        ResultStability = r.StabilityIndex?.ToString("F1") ?? "无有效值";
        ResultFrequency = (r.FrequencyHz / 1000.0).ToString("F3") + " kHz";
        ResultQuality = QualityName(r.QualityGrade) + " / " + ResultStatusName(r.ResultStatus);
        ResultTime = r.MeasuredAtDevice.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        ResultDevice = r.DeviceUid;
        ResultFirmware = r.FirmwareVersion;
        ResultAlgorithm = r.AlgorithmVersion;
        ResultCalibration = r.CalibrationVersion;
        ResultTimeSource = r.DeviceTimeValid ? "设备时钟（有效）" : "设备时钟无效 — 显示为设备原始时间";
    }

    private static string QualityName(Domain.QualityGrade q) => q switch
    {
        Domain.QualityGrade.Good => "GOOD",
        Domain.QualityGrade.Fair => "FAIR",
        Domain.QualityGrade.Poor => "POOR",
        _ => "UNKNOWN",
    };

    private static string ResultStatusName(Domain.ResultStatus s) => s switch
    {
        Domain.ResultStatus.Valid => "有效",
        Domain.ResultStatus.Failed => "测量失败",
        Domain.ResultStatus.LowQuality => "低质量信号",
        Domain.ResultStatus.Aborted => "已中止",
        Domain.ResultStatus.InvalidTime => "设备时间无效",
        _ => s.ToString(),
    };
}
