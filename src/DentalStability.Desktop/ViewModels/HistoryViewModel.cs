using System.Collections.ObjectModel;
using System.Windows;
using DentalStability.Application.Abstractions;
using DentalStability.Application.Services;
using DentalStability.Desktop.Mvvm;
using DentalStability.Domain;

namespace DentalStability.Desktop.ViewModels;

/// <summary>
/// 历史检测: readings by patient/site/time (PRD §06) + 待关联检测 (offline records
/// with session_token = NONE, AC-08) which the user assigns to a patient/site.
/// </summary>
public sealed class HistoryViewModel : ObservableObject
{
    private readonly ISyncService _sync;
    private readonly IPatientService _patients;
    private readonly AppSession _session;

    private ObservableCollection<Patient> _patientsList = new();
    private ObservableCollection<ImplantSite> _sitesList = new();
    private Patient? _filterPatient;
    private ImplantSite? _filterSite;
    private DateTime? _filterFrom;
    private DateTime? _filterTo;
    private string _statusText = "";

    // pending assignment
    private ObservableCollection<Patient> _assignPatients = new();
    private ObservableCollection<ImplantSite> _assignSites = new();
    private Patient? _assignPatient;
    private ImplantSite? _assignSite;
    private string _newSiteFdi = "";

    public HistoryViewModel(ISyncService sync, IPatientService patients, AppSession session)
    {
        _sync = sync;
        _patients = patients;
        _session = session;
        Readings = new ObservableCollection<MeasurementReading>();
        PendingReadings = new ObservableCollection<MeasurementReading>();

        QueryCommand = new AsyncRelayCommand(QueryAsync);
        RefreshPendingCommand = new AsyncRelayCommand(RefreshPendingAsync);
        AssignCommand = new AsyncRelayCommand(AssignAsync,
            () => SelectedPendingReading is not null && AssignSite is not null);
        VoidCommand = new AsyncRelayCommand(VoidAsync, () => SelectedReading is not null);
        CreateAssignSiteCommand = new AsyncRelayCommand(CreateAssignSiteAsync,
            () => AssignPatient is not null && !string.IsNullOrWhiteSpace(NewSiteFdi));
    }

    public ObservableCollection<MeasurementReading> Readings { get; }
    public ObservableCollection<MeasurementReading> PendingReadings { get; }

    public ObservableCollection<Patient> PatientsList { get => _patientsList; private set => SetProperty(ref _patientsList, value); }
    public ObservableCollection<ImplantSite> SitesList { get => _sitesList; private set => SetProperty(ref _sitesList, value); }

    public Patient? FilterPatient
    {
        get => _filterPatient;
        set { if (SetProperty(ref _filterPatient, value)) _ = LoadSitesAsync(); }
    }

    public ImplantSite? FilterSite { get => _filterSite; set => SetProperty(ref _filterSite, value); }
    public DateTime? FilterFrom { get => _filterFrom; set => SetProperty(ref _filterFrom, value); }
    public DateTime? FilterTo { get => _filterTo; set => SetProperty(ref _filterTo, value); }
    public string StatusText { get => _statusText; private set => SetProperty(ref _statusText, value); }

    public MeasurementReading? SelectedReading { get; set; }
    public MeasurementReading? SelectedPendingReading { get; set; }

    public ObservableCollection<Patient> AssignPatients { get => _assignPatients; private set => SetProperty(ref _assignPatients, value); }
    public ObservableCollection<ImplantSite> AssignSites { get => _assignSites; private set => SetProperty(ref _assignSites, value); }

    public Patient? AssignPatient
    {
        get => _assignPatient;
        set
        {
            if (SetProperty(ref _assignPatient, value))
            {
                _ = LoadAssignSitesAsync();
                CreateAssignSiteCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public ImplantSite? AssignSite
    {
        get => _assignSite;
        set { SetProperty(ref _assignSite, value); AssignCommand.RaiseCanExecuteChanged(); }
    }

    public string NewSiteFdi
    {
        get => _newSiteFdi;
        set { SetProperty(ref _newSiteFdi, value); CreateAssignSiteCommand.RaiseCanExecuteChanged(); }
    }

    public AsyncRelayCommand QueryCommand { get; }
    public AsyncRelayCommand RefreshPendingCommand { get; }
    public AsyncRelayCommand AssignCommand { get; }
    public AsyncRelayCommand VoidCommand { get; }
    public AsyncRelayCommand CreateAssignSiteCommand { get; }

    public async Task InitializeAsync()
    {
        var patients = await _patients.SearchAsync(null, includeArchived: true);
        WinApp.Current.Dispatcher.Invoke(() =>
        {
            PatientsList = new ObservableCollection<Patient>(patients);
            AssignPatients = new ObservableCollection<Patient>(patients.Where(p => !p.IsArchived));
        });
        await QueryAsync();
        await RefreshPendingAsync();
    }

    private async Task QueryAsync()
    {
        var list = await _sync.GetHistoryAsync(new HistoryFilter(
            FilterPatient?.Id, FilterSite?.Id, FilterFrom, FilterTo, IncludeVoided: true, Limit: 1000));
        WinApp.Current.Dispatcher.Invoke(() =>
        {
            Readings.Clear();
            foreach (var r in list) Readings.Add(r);
            StatusText = $"共 {list.Count} 条记录";
        });
    }

    private async Task RefreshPendingAsync()
    {
        var list = await _sync.GetPendingAsync();
        WinApp.Current.Dispatcher.Invoke(() =>
        {
            PendingReadings.Clear();
            foreach (var r in list) PendingReadings.Add(r);
        });
    }

    private async Task LoadSitesAsync()
    {
        var list = FilterPatient is null ? new List<ImplantSite>() : await _patients.GetSitesAsync(FilterPatient.Id);
        WinApp.Current.Dispatcher.Invoke(() =>
        {
            SitesList = new ObservableCollection<ImplantSite>(list);
            FilterSite = null;
        });
    }

    private async Task LoadAssignSitesAsync()
    {
        var list = AssignPatient is null ? new List<ImplantSite>() : await _patients.GetSitesAsync(AssignPatient.Id);
        WinApp.Current.Dispatcher.Invoke(() =>
        {
            AssignSites = new ObservableCollection<ImplantSite>(list);
            AssignSite = AssignSites.FirstOrDefault();
        });
    }

    private async Task AssignAsync()
    {
        if (SelectedPendingReading is null || AssignSite is null) return;
        await _sync.AssignPendingAsync(SelectedPendingReading.Id, AssignSite.Id, _session.CurrentUser?.Id ?? 0);
        StatusText = $"离线记录 {SelectedPendingReading.DeviceUid}#{SelectedPendingReading.RecordSeq} 已关联到位点 #{AssignSite.FdiTooth}。";
        await RefreshPendingAsync();
        await QueryAsync();
    }

    private async Task VoidAsync()
    {
        if (SelectedReading is null) return;
        await _sync.VoidReadingAsync(SelectedReading.Id, "用户作废");
        StatusText = $"记录 {SelectedReading.DeviceUid}#{SelectedReading.RecordSeq} 已作废（未物理删除）。";
        await QueryAsync();
    }

    private async Task CreateAssignSiteAsync()
    {
        if (AssignPatient is null) return;
        var site = await _patients.CreateSiteAsync(new ImplantSite
        {
            PatientId = AssignPatient.Id,
            FdiTooth = NewSiteFdi.Trim(),
        });
        NewSiteFdi = "";
        await LoadAssignSitesAsync();
        AssignSite = AssignSites.FirstOrDefault(s => s.Id == site.Id);
    }
}
