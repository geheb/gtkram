using ErrorOr;
using Mediator;

namespace GtKram.Application.UseCases.User.Commands;

public record struct UpdateCurrentUserCommand(string? Name) : ICommand<ErrorOr<Success>>;
