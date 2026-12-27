using ErrorOr;
using Mediator;

namespace GtKram.Application.UseCases.Bazaar.Commands;

public record struct CreateCheckoutByUserCommand(Guid EventId) : ICommand<ErrorOr<Guid>>;