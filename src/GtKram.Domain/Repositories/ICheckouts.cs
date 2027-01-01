using ErrorOr;
using GtKram.Domain.Models;

namespace GtKram.Domain.Repositories;

public interface ICheckouts
{
    Task<ErrorOr<Guid>> Create(Guid eventId, Guid userId, CancellationToken cancellationToken);
    Task<Checkout[]> GetByEventId(Guid id, CancellationToken cancellationToken);
    Task<Checkout[]> GetByEventId(Guid[] ids, CancellationToken cancellationToken);
    Task<Checkout[]> GetByEventIdAndUserId(Guid eventId, Guid userId, CancellationToken cancellationToken);
    Task<Checkout[]> GetByEventIdAndUserId(Guid[] eventIds, Guid userId, CancellationToken cancellationToken);
    Task<Checkout[]> GetAll(CancellationToken cancellationToken);
    Task<Checkout[]> GetById(Guid[] ids, CancellationToken cancellationToken);
    Task<ErrorOr<Checkout>> Find(Guid id, CancellationToken cancellationToken);
    Task<ErrorOr<Success>> AddArticle(Guid checkoutId, Guid articleId, Guid eventId, CancellationToken cancellationToken);
    Task<ErrorOr<Success>> DeleteArticle(Guid id, Guid articleId, CancellationToken cancellationToken);
    Task<ErrorOr<Success>> SetCompleted(Guid id, CancellationToken cancellationToken);
    Task<ErrorOr<Success>> Delete(Guid id, CancellationToken cancellationToken);
    Task<bool> HasArticle(Guid eventId, Guid articleId, CancellationToken cancellationToken);
}
