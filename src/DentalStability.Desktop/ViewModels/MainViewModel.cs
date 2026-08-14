using System.Collections.ObjectModel;
using DentalStability.Application.Services;
using DentalStability.Desktop.Mvvm;
using DentalStability.Domain;

namespace DentalStability.Desktop.ViewModels;

/// <summary>
/// Application shell: login gate + left navigation. The UI never talks to
/// BLE/SQLite directly — every page VM depends only on application services.
/// </summary>
public sealed class MainViewModel : ObservableObject
{
    private readonly AppSession _session;
    private readonly IAuthService _auth;
    private readonly LoginViewModel _login;
    private ObservableObject _currentPage;
    private bool _isAuthenticated;
    private string? _statusText;
    private string _userInfo = "";

    public MainViewModel(
        AppSession session,
        IAuthService auth,
        LoginViewModel login,
        DashboardViewModel dashboard,
        MeasurementViewModel measurement,
        PatientsViewModel patients,
        HistoryViewModel history,
        TrendsViewModel trends,
        DevicesViewModel devices,
        DataManagementViewModel data,
        SettingsViewModel settings)
    {
        _session = session;
        _auth = auth;
        _login = login;
        Dashboard = dashboard;
        Measurement = measurement;
        Patients = patients;
        History = history;
        Trends = trends;
        Devices = devices;
        Data = data;
        Settings = settings;

        _currentPage = login;
        IsAuthenticated = false;

        NavCommand = new RelayCommand(o => Navigate((string)o!));
        LogoutCommand = new AsyncRelayCommand(LogoutAsync);
    }

    public ObservableObject CurrentPage { get => _currentPage; private set => SetProperty(ref _currentPage, value); }

    public bool IsAuthenticated { get => _isAuthenticated; private set => SetProperty(ref _isAuthenticated, value); }

    public string? StatusText { get => _statusText; set => SetProperty(ref _statusText, value); }

    public string UserInfo { get => _userInfo; private set => SetProperty(ref _userInfo, value); }

    public DashboardViewModel Dashboard { get; }
    public MeasurementViewModel Measurement { get; }
    public PatientsViewModel Patients { get; }
    public HistoryViewModel History { get; }
    public TrendsViewModel Trends { get; }
    public DevicesViewModel Devices { get; }
    public DataManagementViewModel Data { get; }
    public SettingsViewModel Settings { get; }

    public RelayCommand NavCommand { get; }
    public AsyncRelayCommand LogoutCommand { get; }

    public async Task AfterLoginAsync()
    {
        var user = _session.CurrentUser;
        UserInfo = $"{user?.DisplayName} ({RoleName(user?.Role)})";
        IsAuthenticated = true;
        Navigate("dashboard");
        await Dashboard.RefreshAsync();
    }

    private async Task LogoutAsync()
    {
        await _auth.LogoutAsync();
        IsAuthenticated = false;
        UserInfo = "";
        CurrentPage = _login;
    }

    private void Navigate(string page)
    {
        CurrentPage = page switch
        {
            "dashboard" => Dashboard,
            "measurement" => Measurement,
            "patients" => Patients,
            "history" => History,
            "trends" => Trends,
            "devices" => Devices,
            "data" => Data,
            "settings" => Settings,
            _ => Dashboard,
        };
    }

    private static string RoleName(UserRole? role) => role switch
    {
        UserRole.Admin => "管理员",
        UserRole.Doctor => "医生",
        UserRole.Operator => "操作员",
        UserRole.Research => "研发/维护",
        _ => "未登录",
    };
}
