namespace DentalStability.Infrastructure.Persistence;

public static class AppPaths
{
    public static string DefaultDataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DentalStability");

    public static string DefaultDbPath => Path.Combine(DefaultDataDir, "dentalstability.db");

    public static string DefaultWaveformDir => Path.Combine(DefaultDataDir, "waveforms");

    public static string DefaultBackupDir => Path.Combine(DefaultDataDir, "backups");

    public static string DefaultExportDir => Path.Combine(DefaultDataDir, "exports");

    /// <summary>
    /// Resolve the effective data directory. Order: DENTALSTABILITY_DATA_PATH env var
    /// (used by tests / portable setups), otherwise the per-user LocalAppData folder.
    /// </summary>
    public static string ResolveDataDir()
    {
        var env = Environment.GetEnvironmentVariable("DENTALSTABILITY_DATA_PATH");
        return string.IsNullOrWhiteSpace(env) ? DefaultDataDir : env;
    }
}
