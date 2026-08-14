using System.Windows;
using DentalStability.Application.Abstractions;
using DentalStability.Application.Services;
using DentalStability.Desktop.ViewModels;
using DentalStability.Infrastructure.Backup;
using DentalStability.Infrastructure.Persistence;
using DentalStability.Infrastructure.Persistence.Repositories;
using DentalStability.Infrastructure.Reporting;
using Microsoft.Extensions.DependencyInjection;

namespace DentalStability.Desktop;

public partial class App : System.Windows.Application
{
    public static IServiceProvider Services { get; private set; } = null!;

    protected override async void OnStartup(System.Windows.StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(args.Exception.Message, "未处理的异常", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        var services = new ServiceCollection();
        ConfigureServices(services);
        Services = services.BuildServiceProvider();

        // Migrate + seed on startup (idempotent).
        try
        {
            await Services.GetRequiredService<DatabaseInitializer>().MigrateAsync();
            await Services.GetRequiredService<IAuthService>().EnsureSeedAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show("数据库初始化失败：" + ex.Message, "启动失败", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        var window = new MainWindow { DataContext = Services.GetRequiredService<MainViewModel>() };
        MainWindow = window;
        window.Show();
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        string dataDir = AppPaths.ResolveDataDir();
        var factory = new SqliteConnectionFactory(dataDir);

        // Persistence
        services.AddSingleton(factory);
        services.AddSingleton<DatabaseInitializer>();
        services.AddSingleton<ITransactionFactory, SqliteTransactionFactory>();
        services.AddSingleton<IUserRepository, UserRepository>();
        services.AddSingleton<IPatientRepository, PatientRepository>();
        services.AddSingleton<IImplantSiteRepository, ImplantSiteRepository>();
        services.AddSingleton<ISessionRepository, SessionRepository>();
        services.AddSingleton<IReadingRepository, ReadingRepository>();
        services.AddSingleton<IDeviceRepository, DeviceRepository>();
        services.AddSingleton<IDeviceSyncStateRepository, DeviceSyncStateRepository>();
        services.AddSingleton<IWaveformAttachmentRepository, WaveformAttachmentRepository>();
        services.AddSingleton<IReportRepository, ReportRepository>();
        services.AddSingleton<IAuditLogRepository, AuditLogRepository>();
        services.AddSingleton<ISystemConfigRepository, SystemConfigRepository>();

        // Application services
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<AppSession>();
        services.AddSingleton<IAuditService, AuditService>();
        services.AddSingleton<IConfigService, ConfigService>();
        services.AddSingleton<IAuthService, AuthService>();
        services.AddSingleton<IPatientService, PatientService>();
        services.AddSingleton<ISessionService, SessionService>();
        services.AddSingleton<ISyncService, SyncService>();
        services.AddSingleton<IDeviceService>(sp => new DeviceService(
            sp.GetRequiredService<ISyncService>(),
            sp.GetRequiredService<IDeviceRepository>(),
            sp.GetRequiredService<IDeviceSyncStateRepository>(),
            sp.GetRequiredService<IWaveformAttachmentRepository>(),
            sp.GetRequiredService<IReadingRepository>(),
            sp.GetRequiredService<IAuditService>(),
            sp.GetRequiredService<IClock>(),
            AppPaths.DefaultWaveformDir));
        services.AddSingleton<IBackupService>(sp => new BackupService(
            factory, sp.GetRequiredService<IAuditService>(), AppPaths.DefaultBackupDir));
        services.AddSingleton<IExportService>(sp => new CsvExportService(
            sp.GetRequiredService<IPatientRepository>(),
            sp.GetRequiredService<IReadingRepository>(),
            sp.GetRequiredService<ISessionRepository>(),
            sp.GetRequiredService<IImplantSiteRepository>(),
            sp.GetRequiredService<IAuditService>(),
            AppPaths.DefaultExportDir));

        // ViewModels
        services.AddSingleton<LoginViewModel>();
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<MeasurementViewModel>();
        services.AddSingleton<PatientsViewModel>();
        services.AddSingleton<HistoryViewModel>();
        services.AddSingleton<TrendsViewModel>();
        services.AddSingleton<DevicesViewModel>();
        services.AddSingleton<DataManagementViewModel>();
        services.AddSingleton<SettingsViewModel>();
    }
}
