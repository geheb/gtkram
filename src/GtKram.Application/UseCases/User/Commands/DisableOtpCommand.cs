using ErrorOr;
using Mediator;

namespace GtKram.Application.UseCases.User.Commands;

public record struct DisableOtpCommand(string Code) : ICommand<ErrorOr<Success>>;
