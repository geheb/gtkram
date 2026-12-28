using ErrorOr;
using Mediator;

namespace GtKram.Application.UseCases.User.Commands;

public record struct ChangePasswordCommand(string CurrentPassword, string NewPassword) : ICommand<ErrorOr<Success>>;