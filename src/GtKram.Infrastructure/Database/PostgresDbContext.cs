using GtKram.Application.Services;
using Microsoft.Extensions.Configuration;
using Npgsql;
using System.Data.Common;

namespace GtKram.Infrastructure.Database;

internal sealed class PostgresDbContext : ISqlContext
{
    private NpgsqlConnection? _connection;
    private readonly string _connectionString;

    public DbTransaction? Transaction { get; private set; }

    public PostgresDbContext(IConfiguration configuration) =>
        _connectionString = configuration.GetConnectionString("gtkram")!;

    public async Task<DbConnection> GetConnection(CancellationToken cancellationToken)
    {
        if (_connection is null)
        {
            var connection = new NpgsqlConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);
            _connection = connection;
        }

        return _connection;
    }

    public async Task<ISqlTransaction> BeginTransaction(CancellationToken cancellationToken)
    {
        var connection = await GetConnection(cancellationToken);
        Transaction = await connection.BeginTransactionAsync(cancellationToken);
        return new PostgresTransaction(this);
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }
    }

    private readonly struct PostgresTransaction : ISqlTransaction
    {
        private readonly PostgresDbContext _context;

        public PostgresTransaction(PostgresDbContext context) =>
            _context = context;

        public Task Commit(CancellationToken cancellationToken) =>
            _context.Transaction!.CommitAsync(cancellationToken);

        public async ValueTask DisposeAsync()
        {
            var transaction = _context.Transaction;
            _context.Transaction = null;
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }
        }
    }
}
