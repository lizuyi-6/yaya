using DentalStability.Application.Abstractions;
using DentalStability.Domain;

namespace DentalStability.Application.Services;

public sealed class ConfigService : IConfigService
{
    private readonly ISystemConfigRepository _repo;
    private readonly IAuditService _audit;
    private readonly AppSession _session;

    public ConfigService(ISystemConfigRepository repo, IAuditService audit, AppSession session)
    {
        _repo = repo;
        _audit = audit;
        _session = session;
    }

    public async Task<string?> GetAsync(string key, CancellationToken ct = default)
    {
        var c = await _repo.GetAsync(key, ct);
        return c?.Value;
    }

    public async Task SetAsync(string key, string value, CancellationToken ct = default)
    {
        var old = await _repo.GetAsync(key, ct);
        await _repo.SetAsync(new SystemConfig
        {
            Key = key,
            Value = value,
            UpdatedAt = DateTime.UtcNow,
            UpdatedBy = _session.CurrentUsername,
        }, ct);
        await _audit.LogAsync("config_change", "system_config", key,
            AuditResult.Success, $"old={(old?.Value ?? "<null>")} new={value}", ct);
    }

    public async Task<Dictionary<string, string>> GetAllAsync(CancellationToken ct = default)
    {
        var all = await _repo.GetAllAsync(ct);
        return all.ToDictionary(c => c.Key, c => c.Value ?? string.Empty);
    }
}
