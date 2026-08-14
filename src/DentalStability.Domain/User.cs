namespace DentalStability.Domain;

/// <summary>System user. Passwords are stored PBKDF2-hashed — never in clear text.</summary>
public sealed class User
{
    public long Id { get; set; }
    public required string Username { get; set; }
    public required string DisplayName { get; set; }
    public UserRole Role { get; set; } = UserRole.Operator;
    public required string PasswordHash { get; set; }
    public required string PasswordSalt { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public void Disable() => IsActive = false;
    public void Enable() => IsActive = true;
}
