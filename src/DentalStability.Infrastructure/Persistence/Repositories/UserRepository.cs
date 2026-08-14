using DentalStability.Application.Abstractions;
using DentalStability.Domain;
using Microsoft.Data.Sqlite;

namespace DentalStability.Infrastructure.Persistence.Repositories;

public sealed class UserRepository : IUserRepository
{
    private readonly SqliteConnectionFactory _factory;

    public UserRepository(SqliteConnectionFactory factory) => _factory = factory;

    public async Task<User?> GetByUsernameAsync(string username, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM users WHERE username = $u;";
        Sql.P(cmd, "$u", username);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? Map(reader) : null;
    }

    public async Task<User?> GetByIdAsync(long id, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM users WHERE id = $id;";
        Sql.P(cmd, "$id", id);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? Map(reader) : null;
    }

    public async Task<List<User>> GetAllAsync(CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM users ORDER BY username;";
        var list = new List<User>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) list.Add(Map(reader));
        return list;
    }

    public async Task<long> CreateAsync(User user, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO users (username, display_name, role, password_hash, password_salt, is_active, created_at)
            VALUES ($u, $d, $r, $h, $s, $a, $c);
            SELECT last_insert_rowid();
            """;
        Sql.P(cmd, "$u", user.Username);
        Sql.P(cmd, "$d", user.DisplayName);
        Sql.P(cmd, "$r", (int)user.Role);
        Sql.P(cmd, "$h", user.PasswordHash);
        Sql.P(cmd, "$s", user.PasswordSalt);
        Sql.P(cmd, "$a", user.IsActive ? 1 : 0);
        Sql.P(cmd, "$c", Sql.D(user.CreatedAt));
        var id = await cmd.ExecuteScalarAsync(ct);
        user.Id = Convert.ToInt64(id!);
        return user.Id;
    }

    public async Task UpdateAsync(User user, CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE users SET display_name=$d, role=$r, password_hash=$h, password_salt=$s, is_active=$a
            WHERE id=$id;
            """;
        Sql.P(cmd, "$d", user.DisplayName);
        Sql.P(cmd, "$r", (int)user.Role);
        Sql.P(cmd, "$h", user.PasswordHash);
        Sql.P(cmd, "$s", user.PasswordSalt);
        Sql.P(cmd, "$a", user.IsActive ? 1 : 0);
        Sql.P(cmd, "$id", user.Id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    internal static User Map(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(r.GetOrdinal("id")),
        Username = r.GetString(r.GetOrdinal("username")),
        DisplayName = r.GetString(r.GetOrdinal("display_name")),
        Role = (UserRole)r.GetInt32(r.GetOrdinal("role")),
        PasswordHash = r.GetString(r.GetOrdinal("password_hash")),
        PasswordSalt = r.GetString(r.GetOrdinal("password_salt")),
        IsActive = r.GetInt32(r.GetOrdinal("is_active")) != 0,
        CreatedAt = Sql.Tr(r.GetString(r.GetOrdinal("created_at"))),
    };
}
