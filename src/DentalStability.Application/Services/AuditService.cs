using DentalStability.Application.Abstractions;
using DentalStability.Domain;

namespace DentalStability.Application.Services;

public sealed class AuditService : IAuditService
{
    private readonly IAuditLogRepository _repo;
    private readonly AppSession _session;
    private readonly IClock _clock;

    public AuditService(IAuditLogRepository repo, AppSession session, IClock clock)
    {
        _repo = repo;
        _session = session;
        _clock = clock;
    }

    public async Task LogAsync(string action, string objectType, string? objectId = null,
        AuditResult result = AuditResult.Success, string? details = null, CancellationToken ct = default)
    {
        var entry = new AuditLog
        {
            UserId = _session.CurrentUser?.Id,
            Username = _session.CurrentUsername,
            Action = action,
            ObjectType = objectType,
            ObjectId = objectId,
            Timestamp = _clock.UtcNow,
            Result = result,
            Details = details,
        };
        await _repo.InsertAsync(entry, ct);
    }

    public Task<List<AuditLog>> QueryAsync(string? action = null, DateTime? fromUtc = null, int limit = 200,
        CancellationToken ct = default) =>
        _repo.QueryAsync(action, fromUtc, limit, ct);
}
