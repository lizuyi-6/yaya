using System.Globalization;
using Microsoft.Data.Sqlite;

namespace DentalStability.Infrastructure.Persistence;

/// <summary>Shared SQLite helpers for repositories.</summary>
internal static class Sql
{
    public static string D(DateTime d) => d.ToString("o");
    public static DateTime? Td(string? s) =>
        string.IsNullOrEmpty(s) ? null : DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
    public static DateTime Tr(string s) => Td(s) ?? throw new InvalidOperationException("Expected non-null timestamp.");

    public static void P(SqliteCommand cmd, string name, object? value) =>
        cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);

    public static async Task<SqliteConnection> GetConnectionAsync(
        SqliteConnectionFactory factory, System.Data.Common.DbConnection? conn, CancellationToken ct) =>
        conn as SqliteConnection ?? await factory.OpenAsync(ct);

    /// <summary>Use the given connection, or open (and dispose) a fresh one.</summary>
    public static async Task UseConnectionAsync(
        SqliteConnectionFactory factory,
        System.Data.Common.DbConnection? conn,
        Func<SqliteConnection, Task> action,
        CancellationToken ct)
    {
        if (conn is SqliteConnection shared)
        {
            await action(shared);
            return;
        }
        await using var own = await factory.OpenAsync(ct);
        await action(own);
    }
}
