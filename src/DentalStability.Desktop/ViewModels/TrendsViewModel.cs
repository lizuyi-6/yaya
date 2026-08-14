using System.Collections.ObjectModel;
using System.Windows;
using DentalStability.Application.Services;
using DentalStability.Desktop.Mvvm;
using DentalStability.Domain;

namespace DentalStability.Desktop.ViewModels;

/// <summary>
/// 趋势分析 (PRD §16): stability and frequency over time for one
/// patient + implant site, orientation-aware when direction data exists.
/// No clinical verdict is derived — raw values only.
/// </summary>
public sealed class TrendsViewModel : ObservableObject
{
    private readonly ISyncService _sync;
    private readonly IPatientService _patients;

    private Patient? _selectedPatient;
    private ImplantSite? _selectedSite;
    private List<ChartPoint> _stabilitySeries = new();
    private List<ChartPoint> _frequencySeries = new();
    private List<TrendPoint> _detailPoints = new();
    private string _statusText = "请选择患者与种植位点";

    public TrendsViewModel(ISyncService sync, IPatientService patients)
    {
        _sync = sync;
        _patients = patients;
        Patients = new ObservableCollection<Patient>();
        Sites = new ObservableCollection<ImplantSite>();
        QueryCommand = new AsyncRelayCommand(QueryAsync, () => SelectedSite is not null);
    }

    public ObservableCollection<Patient> Patients { get; }
    public ObservableCollection<ImplantSite> Sites { get; }

    public Patient? SelectedPatient
    {
        get => _selectedPatient;
        set { if (SetProperty(ref _selectedPatient, value)) _ = LoadSitesAsync(); }
    }

    public ImplantSite? SelectedSite
    {
        get => _selectedSite;
        set { SetProperty(ref _selectedSite, value); QueryCommand.RaiseCanExecuteChanged(); }
    }

    public List<ChartPoint> StabilitySeries { get => _stabilitySeries; private set => SetProperty(ref _stabilitySeries, value); }
    public List<ChartPoint> FrequencySeries { get => _frequencySeries; private set => SetProperty(ref _frequencySeries, value); }
    public List<TrendPoint> DetailPoints { get => _detailPoints; private set => SetProperty(ref _detailPoints, value); }
    public string StatusText { get => _statusText; private set => SetProperty(ref _statusText, value); }

    public AsyncRelayCommand QueryCommand { get; }

    public async Task InitializeAsync()
    {
        var list = await _patients.SearchAsync(null, includeArchived: true);
        WinApp.Current.Dispatcher.Invoke(() =>
        {
            Patients.Clear();
            foreach (var p in list) Patients.Add(p);
        });
    }

    private async Task LoadSitesAsync()
    {
        var list = SelectedPatient is null ? new List<ImplantSite>() : await _patients.GetSitesAsync(SelectedPatient.Id);
        WinApp.Current.Dispatcher.Invoke(() =>
        {
            Sites.Clear();
            foreach (var s in list) Sites.Add(s);
            SelectedSite = null;
        });
    }

    private async Task QueryAsync()
    {
        if (SelectedSite is null) return;
        var points = await _sync.GetTrendAsync(SelectedSite.Id);
        DetailPoints = points;
        StabilitySeries = points
            .Where(p => p.StabilityIndex.HasValue)
            .Select(p => new ChartPoint(p.TimeUtc, p.StabilityIndex!.Value, p.Orientation, $"{p.TimeUtc:g} · {p.StabilityIndex:F1}"))
            .ToList();
        FrequencySeries = points
            .Select(p => new ChartPoint(p.TimeUtc, p.FrequencyHz, p.Orientation, $"{p.TimeUtc:g} · {p.FrequencyHz:F1} Hz"))
            .ToList();
        StatusText = points.Count == 0
            ? "该位点暂无有效测量记录"
            : $"位点 #{SelectedSite.FdiTooth} 共 {points.Count} 次有效测量";
    }
}
