using DentalStability.Application.Abstractions;
using DentalStability.Domain;

namespace DentalStability.Application.Services;

public sealed record AuthResult(bool Success, User? User, string? Error);

public interface IAuthService
{
    Task<AuthResult> LoginAsync(string username, string password, CancellationToken ct = default);
    Task LogoutAsync();
    /// <summary>Seed the initial admin account if no user exists yet.</summary>
    Task EnsureSeedAsync(CancellationToken ct = default);
    Task<List<User>> ListUsersAsync(CancellationToken ct = default);
    Task<long> CreateUserAsync(string username, string displayName, string password, UserRole role, CancellationToken ct = default);
    Task SetUserActiveAsync(long userId, bool active, CancellationToken ct = default);
}

public sealed class AuthService : IAuthService
{
    private readonly IUserRepository _users;
    private readonly IAuditService _audit;
    private readonly AppSession _session;

    public AuthService(IUserRepository users, IAuditService audit, AppSession session)
    {
        _users = users;
        _audit = audit;
        _session = session;
    }

    public async Task<AuthResult> LoginAsync(string username, string password, CancellationToken ct = default)
    {
        var user = await _users.GetByUsernameAsync(username, ct);
        if (user is null || !user.IsActive || !PasswordHasher.Verify(password, user.PasswordSalt, user.PasswordHash))
        {
            await _audit.LogAsync("login", "user", null, AuditResult.Failure,
                $"Failed login attempt for '{username}'", ct);
            return new AuthResult(false, null, "用户名或密码错误");
        }

        _session.SignIn(user);
        await _audit.LogAsync("login", "user", user.Id.ToString(), AuditResult.Success, null, ct);
        return new AuthResult(true, user, null);
    }

    public async Task LogoutAsync()
    {
        if (_session.CurrentUser is { } u)
            await _audit.LogAsync("logout", "user", u.Id.ToString());
        _session.SignOut();
    }

    public async Task EnsureSeedAsync(CancellationToken ct = default)
    {
        if (await _users.GetByUsernameAsync("admin", ct) is not null) return;

        var (hash, salt) = PasswordHasher.Hash("admin123");
        var admin = new User
        {
            Username = "admin",
            DisplayName = "系统管理员",
            Role = UserRole.Admin,
            PasswordHash = hash,
            PasswordSalt = salt,
            IsActive = true,
        };
        await _users.CreateAsync(admin, ct);
        // Development baseline note: default credentials are documented in README and
        // must be changed before any real clinical deployment.
    }

    public Task<List<User>> ListUsersAsync(CancellationToken ct = default) => _users.GetAllAsync(ct);

    public async Task<long> CreateUserAsync(string username, string displayName, string password, UserRole role, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            throw new ArgumentException("Username and password are required.");
        if (await _users.GetByUsernameAsync(username, ct) is not null)
            throw new InvalidOperationException($"User '{username}' already exists.");

        var (hash, salt) = PasswordHasher.Hash(password);
        var user = new User
        {
            Username = username.Trim(),
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? username.Trim() : displayName,
            Role = role,
            PasswordHash = hash,
            PasswordSalt = salt,
        };
        var id = await _users.CreateAsync(user, ct);
        await _audit.LogAsync("user_create", "user", id.ToString(), AuditResult.Success, $"username={user.Username}", ct);
        return id;
    }

    public async Task SetUserActiveAsync(long userId, bool active, CancellationToken ct = default)
    {
        var user = await _users.GetByIdAsync(userId, ct)
            ?? throw new InvalidOperationException("User not found.");
        if (active) user.Enable(); else user.Disable();
        await _users.UpdateAsync(user, ct);
        await _audit.LogAsync("user_enable_disable", "user", userId.ToString(),
            AuditResult.Success, $"active={active}", ct);
    }
}
