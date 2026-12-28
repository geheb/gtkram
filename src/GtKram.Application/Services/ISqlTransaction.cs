namespace GtKram.Application.Services;

public interface ISqlTransaction : IAsyncDisposable
{
    Task Commit(CancellationToken cancellationToken);
}
