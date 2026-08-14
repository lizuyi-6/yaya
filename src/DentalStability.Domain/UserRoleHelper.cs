namespace DentalStability.Domain;

public sealed record UserRoleOption(UserRole Value, string Label);

/// <summary>Display options for the role selector.</summary>
public static class UserRoleHelper
{
    public static IReadOnlyList<UserRoleOption> All { get; } = new[]
    {
        new UserRoleOption(UserRole.Admin, "管理员"),
        new UserRoleOption(UserRole.Doctor, "医生"),
        new UserRoleOption(UserRole.Operator, "操作员"),
        new UserRoleOption(UserRole.Research, "研发/维护"),
    };
}
