using System.Data.Common;

namespace GtKram.Application.Services;

public interface ISqlContext : IAsyncDisposable
{
    DbTransaction? Transaction { get; }
    Task<DbConnection> GetConnection(CancellationToken cancellationToken);
    Task<ISqlTransaction> BeginTransaction(CancellationToken cancellationToken);
}
