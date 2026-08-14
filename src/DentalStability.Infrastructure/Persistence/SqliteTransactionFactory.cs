using System.Data.Common;
using DentalStability.Application.Abstractions;

namespace DentalStability.Infrastructure.Persistence;

public sealed class SqliteTransactionFactory : ITransactionFactory
{
    private readonly SqliteConnectionFactory _factory;

    public SqliteTransactionFactory(SqliteConnectionFactory factory) => _factory = factory;

    public async Task<ITransaction> BeginAsync(CancellationToken ct = default)
    {
        var conn = await _factory.OpenAsync(ct);
        var tx = (Microsoft.Data.Sqlite.SqliteTransaction)await conn.BeginTransactionAsync(ct);
        return new SqliteTransactionHandle(conn, tx);
    }

    private sealed class SqliteTransactionHandle : ITransaction
    {
        private Microsoft.Data.Sqlite.SqliteConnection _conn;
        private Microsoft.Data.Sqlite.SqliteTransaction _tx;
        private bool _finished;

        public SqliteTransactionHandle(Microsoft.Data.Sqlite.SqliteConnection conn, Microsoft.Data.Sqlite.SqliteTransaction tx)
        {
            _conn = conn;
            _tx = tx;
        }

        public DbConnection Connection => _conn;

        public async Task CommitAsync(CancellationToken ct = default)
        {
            if (_finished) return;
            await _tx.CommitAsync(ct);
            _finished = true;
        }

        public async Task RollbackAsync(CancellationToken ct = default)
        {
            if (_finished) return;
            await _tx.RollbackAsync(ct);
            _finished = true;
        }

        public async ValueTask DisposeAsync()
        {
            if (!_finished)
            {
                try { await _tx.RollbackAsync(); } catch { /* already rolled back */ }
            }
            await _tx.DisposeAsync();
            await _conn.DisposeAsync();
        }
    }
}
