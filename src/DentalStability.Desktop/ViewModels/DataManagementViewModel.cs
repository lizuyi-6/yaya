using System.Collections.ObjectModel;
using System.Windows;
using DentalStability.Application.Abstractions;
using DentalStability.Application.Services;
using DentalStability.Desktop.Mvvm;
using DentalStability.Domain;

namespace DentalStability.Desktop.ViewModels;

/// <summary>数据管理 (PRD §18): backup / restore / CSV export / audit log viewer.</summary>
public sealed class DataManagementViewModel : ObservableObject
{
    private readonly IBackupService _backup;
    private readonly IExportService _export;
    private readonly IAuditService _audit;

    private string _statusText = "";
    private string _backupPath = "";

    public DataManagementViewModel(IBackupService backup, IExportService export, IAuditService audit)
    {
        _backup = backup;
        _export = export;
        _audit = audit;
        AuditEntries = new ObservableCollection<AuditLog>();
        BackupCommand = new AsyncRelayCommand(BackupAsync);
        RestoreCommand = new AsyncRelayCommand(RestoreAsync);
        VerifyCommand = new AsyncRelayCommand(VerifyAsync);
        ExportPatientsCommand = new AsyncRelayCommand(ExportPatientsAsync);
        ExportReadingsCommand = new AsyncRelayCommand(ExportReadingsAsync);
        RefreshAuditCommand = new AsyncRelayCommand(RefreshAuditAsync);
    }

    public ObservableCollection<AuditLog> AuditEntries { get; }
    public string StatusText { get => _statusText; private set => SetProperty(ref _statusText, value); }
    public string BackupPath { get => _backupPath; set => SetProperty(ref _backupPath, value); }

    public AsyncRelayCommand BackupCommand { get; }
    public AsyncRelayCommand RestoreCommand { get; }
    public AsyncRelayCommand VerifyCommand { get; }
    public AsyncRelayCommand ExportPatientsCommand { get; }
    public AsyncRelayCommand ExportReadingsCommand { get; }
    public AsyncRelayCommand RefreshAuditCommand { get; }

    public async Task InitializeAsync() => await RefreshAuditAsync();

    private async Task BackupAsync()
    {
        var path = await _backup.CreateBackupAsync();
        StatusText = $"备份完成并校验通过：{path}";
        await RefreshAuditAsync();
    }

    private async Task RestoreAsync()
    {
        if (string.IsNullOrWhiteSpace(BackupPath))
            throw new InvalidOperationException("请先选择（或输入）备份文件路径。");
        await _backup.RestoreAsync(BackupPath);
        StatusText = "恢复完成：数据库已替换并通过完整性校验。";
        await RefreshAuditAsync();
    }

    private async Task VerifyAsync()
    {
        if (string.IsNullOrWhiteSpace(BackupPath))
            throw new InvalidOperationException("请先选择（或输入）备份文件路径。");
        bool ok = await _backup.VerifyBackupAsync(BackupPath);
        StatusText = ok ? "备份文件校验通过。" : "备份文件校验失败：不是有效的数据库备份。";
    }

    private async Task ExportPatientsAsync()
    {
        var path = await _export.ExportPatientsCsvAsync();
        StatusText = $"患者数据已导出（已记录审计）：{path}";
        await RefreshAuditAsync();
    }

    private async Task ExportReadingsAsync()
    {
        var path = await _export.ExportReadingsCsvAsync(null);
        StatusText = $"检测数据已导出（已记录审计）：{path}";
        await RefreshAuditAsync();
    }

    private async Task RefreshAuditAsync()
    {
        var entries = await _audit.QueryAsync(limit: 300);
        WinApp.Current.Dispatcher.Invoke(() =>
        {
            AuditEntries.Clear();
            foreach (var e in entries) AuditEntries.Add(e);
        });
    }
}
