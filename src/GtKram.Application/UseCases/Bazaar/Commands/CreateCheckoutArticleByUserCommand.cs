using ErrorOr;
using Mediator;

namespace GtKram.Application.UseCases.Bazaar.Commands;

public record struct CreateCheckoutArticleByUserCommand(
    Guid CheckoutId, 
    Guid SellerArticleId) : ICommand<ErrorOr<Success>>;
