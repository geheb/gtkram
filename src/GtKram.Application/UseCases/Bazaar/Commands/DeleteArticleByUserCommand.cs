using ErrorOr;
using Mediator;

namespace GtKram.Application.UseCases.Bazaar.Commands;

public record struct DeleteArticleByUserCommand(Guid ArticleId) : ICommand<ErrorOr<Success>>;