using System.Data.Common;
using DentalStability.Domain;

namespace DentalStability.Application.Abstractions;

/// <summary>Clock abstraction so receive/sync times are testable.</summary>
public interface IClock
{
    DateTime UtcNow { get; }
}

public sealed class SystemClock : IClock
{
    public DateTime UtcNow => DateTime.UtcNow;
}

/// <summary>
/// Database transaction. The sync engine commits records inside one transaction and
/// sends the SYNC_ACK only AFTER <see cref="CommitAsync"/> has returned (PRD §05.3).
/// </summary>
public interface ITransaction : IAsyncDisposable
{
    /// <summary>The connection repositories must use while the transaction is open.</summary>
    DbConnection Connection { get; }

    Task CommitAsync(CancellationToken ct = default);
    Task RollbackAsync(CancellationToken ct = default);
}

public interface ITransactionFactory
{
    Task<ITransaction> BeginAsync(CancellationToken ct = default);
}
