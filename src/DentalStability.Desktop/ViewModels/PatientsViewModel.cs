using System.Collections.ObjectModel;
using System.Windows;
using DentalStability.Application.Services;
using DentalStability.Desktop.Mvvm;
using DentalStability.Domain;

namespace DentalStability.Desktop.ViewModels;

/// <summary>患者管理 + 种植位点管理 (PRD §03.1/§03.2, §15.2 archive instead of delete).</summary>
public sealed class PatientsViewModel : ObservableObject
{
    private readonly IPatientService _patients;

    private string _searchText = "";
    private Patient? _selectedPatient;
    private ImplantSite? _selectedSite;
    private string _editName = "";
    private string _editNo = "";
    private PatientSex _editSex = PatientSex.Unknown;
    private DateTime? _editBirthDate;
    private string _editContact = "";
    private string _editDoctor = "";
    private string _editNote = "";
    private bool _isEditing;
    private long? _editingId;
    private string _statusText = "";

    // site editor
    private string _siteFdi = "";
    private string _siteSystem = "";
    private string _siteModel = "";
    private string _siteDiameter = "";
    private string _siteLength = "";
    private DateTime? _siteImplantedOn;
    private string _siteProbe = "";
    private string _siteNote = "";
    private bool _siteIsEditing;
    private long? _siteEditingId;

    public PatientsViewModel(IPatientService patients)
    {
        _patients = patients;
        Patients = new ObservableCollection<Patient>();
        Sites = new ObservableCollection<ImplantSite>();
        SearchCommand = new AsyncRelayCommand(SearchAsync);
        SelectPatientCommand = new RelayCommand(p => { SelectedPatient = p as Patient; });
        NewPatientCommand = new RelayCommand(_ => NewPatient());
        SavePatientCommand = new AsyncRelayCommand(SavePatientAsync, () => !string.IsNullOrWhiteSpace(EditName) && !string.IsNullOrWhiteSpace(EditNo));
        ArchivePatientCommand = new AsyncRelayCommand(ArchiveAsync, () => SelectedPatient is not null && !SelectedPatient.IsArchived);
        NewSiteCommand = new RelayCommand(_ => NewSite());
        SaveSiteCommand = new AsyncRelayCommand(SaveSiteAsync, () => SelectedPatient is not null && !string.IsNullOrWhiteSpace(SiteFdi));
        RefreshCommand = new AsyncRelayCommand(SearchAsync);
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
                if (value is not null)
                {
                    _editingId = value.Id;
                    EditName = value.Name;
                    EditNo = value.PatientNo;
                    EditSex = value.Sex;
                    EditBirthDate = value.BirthDate;
                    EditContact = value.Contact ?? "";
                    EditDoctor = value.AttendingDoctor ?? "";
                    EditNote = value.Note ?? "";
                    IsEditing = false;
                }
                ArchivePatientCommand.RaiseCanExecuteChanged();
                SaveSiteCommand.RaiseCanExecuteChanged();
                _ = LoadSitesAsync();
            }
        }
    }

    public ImplantSite? SelectedSite { get => _selectedSite; set => SetProperty(ref _selectedSite, value); }

    public string EditName { get => _editName; set { SetProperty(ref _editName, value); SavePatientCommand.RaiseCanExecuteChanged(); } }
    public string EditNo { get => _editNo; set { SetProperty(ref _editNo, value); SavePatientCommand.RaiseCanExecuteChanged(); } }
    public PatientSex EditSex { get => _editSex; set => SetProperty(ref _editSex, value); }
    public DateTime? EditBirthDate { get => _editBirthDate; set => SetProperty(ref _editBirthDate, value); }
    public string EditContact { get => _editContact; set => SetProperty(ref _editContact, value); }
    public string EditDoctor { get => _editDoctor; set => SetProperty(ref _editDoctor, value); }
    public string EditNote { get => _editNote; set => SetProperty(ref _editNote, value); }
    public bool IsEditing { get => _isEditing; private set => SetProperty(ref _isEditing, value); }

    public string SiteFdi { get => _siteFdi; set { SetProperty(ref _siteFdi, value); SaveSiteCommand.RaiseCanExecuteChanged(); } }
    public string SiteSystem { get => _siteSystem; set => SetProperty(ref _siteSystem, value); }
    public string SiteModel { get => _siteModel; set => SetProperty(ref _siteModel, value); }
    public string SiteDiameter { get => _siteDiameter; set => SetProperty(ref _siteDiameter, value); }
    public string SiteLength { get => _siteLength; set => SetProperty(ref _siteLength, value); }
    public DateTime? SiteImplantedOn { get => _siteImplantedOn; set => SetProperty(ref _siteImplantedOn, value); }
    public string SiteProbe { get => _siteProbe; set => SetProperty(ref _siteProbe, value); }
    public string SiteNote { get => _siteNote; set => SetProperty(ref _siteNote, value); }
    public bool SiteIsEditing { get => _siteIsEditing; private set => SetProperty(ref _siteIsEditing, value); }

    public string StatusText { get => _statusText; private set => SetProperty(ref _statusText, value); }

    public AsyncRelayCommand SearchCommand { get; }
    public RelayCommand SelectPatientCommand { get; }
    public RelayCommand NewPatientCommand { get; }
    public AsyncRelayCommand SavePatientCommand { get; }
    public AsyncRelayCommand ArchivePatientCommand { get; }
    public RelayCommand NewSiteCommand { get; }
    public AsyncRelayCommand SaveSiteCommand { get; }
    public AsyncRelayCommand RefreshCommand { get; }

    public async Task InitializeAsync() => await SearchAsync();

    private async Task SearchAsync()
    {
        var list = await _patients.SearchAsync(SearchText, includeArchived: true);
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
        });
    }

    private void NewPatient()
    {
        _editingId = null;
        EditName = ""; EditNo = ""; EditSex = PatientSex.Unknown; EditBirthDate = null;
        EditContact = ""; EditDoctor = ""; EditNote = "";
        IsEditing = true;
    }

    private async Task SavePatientAsync()
    {
        if (IsEditing && _editingId is null)
        {
            var p = new Patient { PatientNo = EditNo.Trim(), Name = EditName.Trim(), Sex = EditSex, BirthDate = EditBirthDate, Contact = NullIfEmpty(EditContact), AttendingDoctor = NullIfEmpty(EditDoctor), Note = NullIfEmpty(EditNote) };
            await _patients.CreateAsync(p);
            StatusText = $"患者「{p.Name}」已创建。";
        }
        else if (SelectedPatient is not null)
        {
            SelectedPatient.Name = EditName.Trim();
            SelectedPatient.PatientNo = EditNo.Trim();
            SelectedPatient.Sex = EditSex;
            SelectedPatient.BirthDate = EditBirthDate;
            SelectedPatient.Contact = NullIfEmpty(EditContact);
            SelectedPatient.AttendingDoctor = NullIfEmpty(EditDoctor);
            SelectedPatient.Note = NullIfEmpty(EditNote);
            await _patients.UpdateAsync(SelectedPatient);
            StatusText = $"患者「{SelectedPatient.Name}」已保存。";
        }
        IsEditing = false;
        await SearchAsync();
    }

    private async Task ArchiveAsync()
    {
        if (SelectedPatient is null) return;
        await _patients.ArchiveAsync(SelectedPatient.Id);
        StatusText = $"患者「{SelectedPatient.Name}」已归档（未物理删除，可追溯）。";
        await SearchAsync();
    }

    private void NewSite()
    {
        _siteEditingId = null;
        SiteFdi = ""; SiteSystem = ""; SiteModel = ""; SiteDiameter = ""; SiteLength = "";
        SiteImplantedOn = null; SiteProbe = ""; SiteNote = "";
        SiteIsEditing = true;
    }

    private async Task SaveSiteAsync()
    {
        if (SelectedPatient is null) return;
        if (SiteIsEditing && _siteEditingId is null)
        {
            var site = new ImplantSite
            {
                PatientId = SelectedPatient.Id,
                FdiTooth = SiteFdi.Trim(),
                ImplantSystem = NullIfEmpty(SiteSystem),
                ImplantModel = NullIfEmpty(SiteModel),
                DiameterMm = ParseDouble(SiteDiameter),
                LengthMm = ParseDouble(SiteLength),
                ImplantedOn = SiteImplantedOn,
                ProbeType = NullIfEmpty(SiteProbe),
                Note = NullIfEmpty(SiteNote),
            };
            await _patients.CreateSiteAsync(site);
            StatusText = $"位点 #{site.FdiTooth} 已创建。";
        }
        SiteIsEditing = false;
        await LoadSitesAsync();
    }

    private static string? NullIfEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static double? ParseDouble(string s) =>
        double.TryParse(s?.Trim(), out var v) ? v : null;
}
