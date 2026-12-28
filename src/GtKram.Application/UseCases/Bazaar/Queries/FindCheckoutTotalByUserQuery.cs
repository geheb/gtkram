using ErrorOr;
using GtKram.Application.UseCases.Bazaar.Models;
using Mediator;

namespace GtKram.Application.UseCases.Bazaar.Queries;

public record struct FindCheckoutTotalByUserQuery(Guid CheckoutId) : IQuery<ErrorOr<CheckoutTotal>>;