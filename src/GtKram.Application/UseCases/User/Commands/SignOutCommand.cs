using ErrorOr;
using Mediator;

namespace GtKram.Application.UseCases.User.Commands;

public record struct SignOutCommand : ICommand<ErrorOr<Success>>;
