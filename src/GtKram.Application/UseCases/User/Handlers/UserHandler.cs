using ErrorOr;
using GtKram.Application.Services;
using GtKram.Application.UseCases.User.Commands;
using GtKram.Application.UseCases.User.Queries;
using GtKram.Domain.Repositories;
using Mediator;
using Microsoft.AspNetCore.Identity;

namespace GtKram.Application.UseCases.User.Handlers;

internal sealed class UserHandler :
    IQueryHandler<GetAllUsersQuery, Domain.Models.User[]>,
    IQueryHandler<FindUserByIdQuery, ErrorOr<Domain.Models.User>>,
    ICommandHandler<CreateUserCommand, ErrorOr<Guid>>,
    ICommandHandler<UpdateUserCommand, ErrorOr<Success>>,
    ICommandHandler<UpdateCurrentUserCommand, ErrorOr<Success>>,
    ICommandHandler<RemoveUserCommand, ErrorOr<Success>>
{
    private readonly ICurrentUser _currentUser;
    private readonly UserService _userService;
    private readonly IUsers _users;

    public UserHandler(
        IdentityErrorDescriber errorDescriber,
        ICurrentUser currentUser,
        UserService userService,
        IUsers users, 
        IEmailValidator emailValidatorService)
    {
        _currentUser = currentUser;
        _userService = userService;
        _users = users;
    }

    public async ValueTask<Domain.Models.User[]> Handle(GetAllUsersQuery query, CancellationToken cancellationToken)
    {
        var users = await _users.GetAll(cancellationToken);
        return query.Role is not null ? [.. users.Where(u => u.Roles.Contains(query.Role.Value))] : users;
    }

    public async ValueTask<ErrorOr<Domain.Models.User>> Handle(FindUserByIdQuery query, CancellationToken cancellationToken)
    {
        var result = await _users.FindById(query.Id, cancellationToken);
        return result;
    }

    public ValueTask<ErrorOr<Guid>> Handle(CreateUserCommand command, CancellationToken cancellationToken) =>
        _userService.Create(command, cancellationToken);

    public ValueTask<ErrorOr<Success>> Handle(UpdateUserCommand command, CancellationToken cancellationToken) =>
        _userService.Update(command.Id, command.Name, command.Roles, cancellationToken);

    public async ValueTask<ErrorOr<Success>> Handle(UpdateCurrentUserCommand command, CancellationToken cancellationToken)
    {
        var currentUserId = _currentUser.Id;
        if (currentUserId is null)
        {
            return Domain.Errors.Identity.Unauthorized;
        }
        return await _userService.Update(currentUserId.Value, command.Name, null, cancellationToken);
    }

    public ValueTask<ErrorOr<Success>> Handle(RemoveUserCommand command, CancellationToken cancellationToken) =>
        _userService.Remove(command.Id, cancellationToken);
}
