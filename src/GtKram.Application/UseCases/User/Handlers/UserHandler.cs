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
    ICommandHandler<RemoveUserCommand, ErrorOr<Success>>
{
    private readonly UserService _userService;
    private readonly IUsers _users;

    public UserHandler(
        IdentityErrorDescriber errorDescriber,
        UserService userService,
        IUsers users, 
        IEmailValidator emailValidatorService)
    {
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

    public async ValueTask<ErrorOr<Success>> Handle(UpdateUserCommand command, CancellationToken cancellationToken)
    {
        var result = await _users.Update(command.Id, command.Name, command.Roles, cancellationToken);
        return result;
    }

    public async ValueTask<ErrorOr<Success>> Handle(RemoveUserCommand command, CancellationToken cancellationToken)
    {
        var result = await _users.Delete(command.Id, cancellationToken);
        if (result.IsError)
        {
            result = await _users.Disable(command.Id, cancellationToken);
        }
        return result;
    }
}
