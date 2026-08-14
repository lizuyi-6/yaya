using System.Security.Cryptography;
using DentalStability.Application.Abstractions;
using DentalStability.Domain;
using DentalStability.Protocol;

namespace DentalStability.Application.Services;

public interface ISessionService
{
    /// <summary>Create a session and generate its opaque session token (PRD §19.2).</summary>
    Task<MeasurementSession> CreateSessionAsync(long siteId, long? operatorId, string? deviceUid,
        MeasurementLevel level = MeasurementLevel.Implant, CancellationToken ct = default);
    Task<MeasurementSession?> GetByIdAsync(long id, CancellationToken ct = default);
    Task CompleteAsync(long sessionId, CancellationToken ct = default);
    Task AbortAsync(long sessionId, CancellationToken ct = default);
    Task VoidAsync(long sessionId, string reason, CancellationToken ct = default);
    Task<List<MeasurementSession>> GetBySiteAsync(long siteId, CancellationToken ct = default);
    Task<List<MeasurementSession>> GetRecentAsync(int limit = 20, CancellationToken ct = default);
}

public sealed class SessionService : ISessionService
{
    private readonly ISessionRepository _sessions;
    private readonly IAuditService _audit;
    private readonly IClock _clock;

    public SessionService(ISessionRepository sessions, IAuditService audit, IClock clock)
    {
        _sessions = sessions;
        _audit = audit;
        _clock = clock;
    }

    public async Task<MeasurementSession> CreateSessionAsync(long siteId, long? operatorId, string? deviceUid,
        MeasurementLevel level = MeasurementLevel.Implant, CancellationToken ct = default)
    {
        var session = new MeasurementSession
        {
            SiteId = siteId,
            OperatorId = operatorId,
            DeviceUid = deviceUid,
            Level = level,
            StartedAt = _clock.UtcNow,
            SessionToken = NewSessionToken(),
            Status = SessionStatus.Created,
        };
        session.Id = await _sessions.CreateAsync(session, ct);
        return session;
    }

    public Task<MeasurementSession?> GetByIdAsync(long id, CancellationToken ct = default) =>
        _sessions.GetByIdAsync(id, ct);

    public async Task CompleteAsync(long sessionId, CancellationToken ct = default)
    {
        var session = await GetAsync(sessionId, ct);
        session.Complete(_clock.UtcNow);
        await _sessions.UpdateAsync(session, ct);
    }

    public async Task AbortAsync(long sessionId, CancellationToken ct = default)
    {
        var session = await GetAsync(sessionId, ct);
        session.Abort(_clock.UtcNow);
        await _sessions.UpdateAsync(session, ct);
    }

    public async Task VoidAsync(long sessionId, string reason, CancellationToken ct = default)
    {
        var session = await GetAsync(sessionId, ct);
        session.Void(_clock.UtcNow, reason);
        await _sessions.UpdateAsync(session, ct);
        await _audit.LogAsync("measurement_void", "measurement_session", sessionId.ToString(),
            AuditResult.Success, reason, ct);
    }

    public Task<List<MeasurementSession>> GetBySiteAsync(long siteId, CancellationToken ct = default) =>
        _sessions.GetBySiteAsync(siteId, ct);

    public Task<List<MeasurementSession>> GetRecentAsync(int limit = 20, CancellationToken ct = default) =>
        _sessions.GetRecentAsync(limit, ct);

    private async Task<MeasurementSession> GetAsync(long id, CancellationToken ct) =>
        await _sessions.GetByIdAsync(id, ct) ?? throw new InvalidOperationException("Session not found.");

    /// <summary>16 random bytes → 32 lowercase hex chars. Opaque — carries no meaning to the device.</summary>
    public static string NewSessionToken() =>
        Convert.ToHexString(RandomNumberGenerator.GetBytes(Protocol.ProtocolConstants.SessionTokenLength)).ToLowerInvariant();
}
