using System.Collections.ObjectModel;
using System.Windows;
using DentalStability.Application.Abstractions;
using DentalStability.Application.Services;
using DentalStability.Desktop.Mvvm;
using DentalStability.Domain;

namespace DentalStability.Desktop.ViewModels;

/// <summary>
/// 设置: hospital name, BLE integration placeholders (SC-08 config entry),
/// user management (admin only). Clinical thresholds intentionally absent —
/// nothing here pretends an unvalidated clinical conclusion exists (SC-12).
/// </summary>
public sealed class SettingsViewModel : ObservableObject
{
    private readonly IConfigService _config;
    private readonly IAuthService _auth;
    private readonly AppSession _session;

    private string _hospitalName = "";
    private string _bleServiceUuid = "";
    private string _bleRxUuid = "";
    private string _bleTxUuid = "";
    private string _bleMtu = "";
    private string _dataPath = "";
    private string _statusText = "";

    private string _newUsername = "";
    private string _newDisplayName = "";
    private string _newPassword = "";
    private UserRole _newRole = UserRole.Operator;
    private User? _selectedUser;

    public SettingsViewModel(IConfigService config, IAuthService auth, AppSession session)
    {
        _config = config;
        _auth = auth;
        _session = session;
        Users = new ObservableCollection<User>();
        SaveCommand = new AsyncRelayCommand(SaveAsync);
        CreateUserCommand = new AsyncRelayCommand(CreateUserAsync,
            () => !string.IsNullOrWhiteSpace(NewUsername) && !string.IsNullOrWhiteSpace(NewPassword));
        ToggleUserCommand = new AsyncRelayCommand(ToggleUserAsync, () => SelectedUser is not null);
        RefreshUsersCommand = new AsyncRelayCommand(RefreshUsersAsync);
    }

    public ObservableCollection<User> Users { get; }

    public string HospitalName { get => _hospitalName; set => SetProperty(ref _hospitalName, value); }
    public string BleServiceUuid { get => _bleServiceUuid; set => SetProperty(ref _bleServiceUuid, value); }
    public string BleRxUuid { get => _bleRxUuid; set => SetProperty(ref _bleRxUuid, value); }
    public string BleTxUuid { get => _bleTxUuid; set => SetProperty(ref _bleTxUuid, value); }
    public string BleMtu { get => _bleMtu; set => SetProperty(ref _bleMtu, value); }
    public string DataPath { get => _dataPath; private set => SetProperty(ref _dataPath, value); }
    public string StatusText { get => _statusText; private set => SetProperty(ref _statusText, value); }

    public string NewUsername { get => _newUsername; set { SetProperty(ref _newUsername, value); CreateUserCommand.RaiseCanExecuteChanged(); } }
    public string NewDisplayName { get => _newDisplayName; set => SetProperty(ref _newDisplayName, value); }
    public string NewPassword { get => _newPassword; set { SetProperty(ref _newPassword, value); CreateUserCommand.RaiseCanExecuteChanged(); } }
    public UserRole NewRole { get => _newRole; set => SetProperty(ref _newRole, value); }
    public User? SelectedUser { get => _selectedUser; set { SetProperty(ref _selectedUser, value); ToggleUserCommand.RaiseCanExecuteChanged(); } }

    public bool IsAdmin => _session.CurrentUser?.Role == UserRole.Admin;

    public AsyncRelayCommand SaveCommand { get; }
    public AsyncRelayCommand CreateUserCommand { get; }
    public AsyncRelayCommand ToggleUserCommand { get; }
    public AsyncRelayCommand RefreshUsersCommand { get; }

    public async Task InitializeAsync()
    {
        HospitalName = await _config.GetAsync(SystemConfig.KeyHospitalName) ?? "";
        BleServiceUuid = await _config.GetAsync(SystemConfig.KeyBleServiceUuid) ?? "";
        BleRxUuid = await _config.GetAsync(SystemConfig.KeyBleRxUuid) ?? "";
        BleTxUuid = await _config.GetAsync(SystemConfig.KeyBleTxUuid) ?? "";
        BleMtu = await _config.GetAsync(SystemConfig.KeyBleMtu) ?? "";
        DataPath = Infrastructure.Persistence.AppPaths.ResolveDataDir() + "\\dentalstability.db";
        await RefreshUsersAsync();
    }

    private async Task SaveAsync()
    {
        await _config.SetAsync(SystemConfig.KeyHospitalName, HospitalName.Trim());
        await _config.SetAsync(SystemConfig.KeyBleServiceUuid, BleServiceUuid.Trim());
        await _config.SetAsync(SystemConfig.KeyBleRxUuid, BleRxUuid.Trim());
        await _config.SetAsync(SystemConfig.KeyBleTxUuid, BleTxUuid.Trim());
        await _config.SetAsync(SystemConfig.KeyBleMtu, BleMtu.Trim());
        StatusText = "设置已保存（config_change 已记录审计）。";
    }

    private async Task RefreshUsersAsync()
    {
        var list = await _auth.ListUsersAsync();
        WinApp.Current.Dispatcher.Invoke(() =>
        {
            Users.Clear();
            foreach (var u in list) Users.Add(u);
        });
    }

    private async Task CreateUserAsync()
    {
        if (!IsAdmin) throw new InvalidOperationException("只有管理员可以创建用户。");
        await _auth.CreateUserAsync(NewUsername.Trim(), NewDisplayName.Trim(), NewPassword, NewRole);
        NewUsername = ""; NewDisplayName = ""; NewPassword = "";
        StatusText = "用户已创建。";
        await RefreshUsersAsync();
    }

    private async Task ToggleUserAsync()
    {
        if (!IsAdmin) throw new InvalidOperationException("只有管理员可以启用/禁用用户。");
        if (SelectedUser is null) return;
        await _auth.SetUserActiveAsync(SelectedUser.Id, !SelectedUser.IsActive);
        StatusText = SelectedUser.IsActive ? "用户已禁用。" : "用户已启用。";
        await RefreshUsersAsync();
    }
}
