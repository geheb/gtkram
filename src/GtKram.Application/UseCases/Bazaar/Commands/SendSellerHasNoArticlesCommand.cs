using ErrorOr;
using Mediator;

namespace GtKram.Application.UseCases.Bazaar.Commands;

public record struct SendSellerHasNoArticlesCommand : ICommand<ErrorOr<Success>>;
