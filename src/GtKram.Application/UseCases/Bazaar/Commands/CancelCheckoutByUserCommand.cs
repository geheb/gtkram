using ErrorOr;
using Mediator;

namespace GtKram.Application.UseCases.Bazaar.Commands;

public record struct CancelCheckoutByUserCommand(Guid CheckoutId) : ICommand<ErrorOr<Success>>;
