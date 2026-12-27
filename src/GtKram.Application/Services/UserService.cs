using ErrorOr;
using GtKram.Application.UseCases.User.Commands;
using GtKram.Application.UseCases.User.Extensions;
using GtKram.Domain.Models;
using GtKram.Domain.Repositories;
using Microsoft.AspNetCore.Identity;
using System.Web;

namespace GtKram.Application.Services;

internal sealed class UserService
{
    private readonly IdentityErrorDescriber _errorDescriber;
    private readonly IEmailService _emailService;
    private readonly ICurrentUser _currentUser;
    private readonly IUsers _users;
    private readonly IUserAuthenticator _userAuthenticator;
    private readonly IEmailValidator _emailValidator;

    public UserService(
        IdentityErrorDescriber errorDescriber,
        IEmailService emailService,
        ICurrentUser currentUser,
        IUsers users, 
        IUserAuthenticator userAuthenticator,
        IEmailValidator emailValidator)
    {
        _errorDescriber = errorDescriber;
        _emailService = emailService;
        _currentUser = currentUser;
        _users = users;
        _userAuthenticator = userAuthenticator;
        _emailValidator = emailValidator;
    }

    public async ValueTask<ErrorOr<Guid>> Create(CreateUserCommand command, CancellationToken cancellationToken)
    {
        if (!await _emailValidator.Validate(command.Email, cancellationToken))
        {
            return _errorDescriber.InvalidEmail(command.Email).ToError();
        }

        var roles = command.Roles;
        if (!_currentUser.IsAdmin
            && command.Roles.Contains(UserRoleType.Administrator))
        {
            return Domain.Errors.Identity.Forbidden;
        }

        var idResult = await _users.Create(command.Name, command.Email, roles, cancellationToken);
        if (idResult.IsError)
        {
            return idResult;
        }

        var result = await EnqueueConfirmRegistration(idResult.Value, command.CallbackUrl, cancellationToken);
        if (result.IsError)
        {
            return result.Errors;
        }

        return idResult;
    }

    public async ValueTask<ErrorOr<Success>> Update(Guid id, string? newName, UserRoleType[]? newRoles, CancellationToken cancellationToken)
    {
        var resultUser = await _users.FindById(id, cancellationToken);
        if (resultUser.IsError)
        {
            return resultUser.Errors;
        }

        var isTargetAdmin = resultUser.Value.Roles.Contains(UserRoleType.Administrator);

        if (!_currentUser.IsAdmin)
        {
            if (isTargetAdmin || newRoles?.Contains(UserRoleType.Administrator) == true)
            {
                return Domain.Errors.Identity.Forbidden;
            }
        }

        return await _users.Update(id, newName, newRoles, cancellationToken);
    }

    public async ValueTask<ErrorOr<Success>> Remove(Guid id, CancellationToken cancellationToken)
    {
        var resultUser = await _users.FindById(id, cancellationToken);
        if (resultUser.IsError)
        {
            return resultUser.Errors;
        }

        if (!_currentUser.IsAdmin
            && resultUser.Value.Roles.Contains(UserRoleType.Administrator))
        {
            return Domain.Errors.Identity.Forbidden;
        }

        var result = await _users.Delete(id, cancellationToken);
        if (result.IsError)
        {
            result = await _users.Disable(id, cancellationToken);
        }

        return result;
    }

    public async ValueTask<ErrorOr<Success>> EnqueueConfirmRegistration(Guid userId, string callbackUrl, CancellationToken cancellationToken)
    {
        var resultUser = await _users.FindById(userId, cancellationToken);
        if (resultUser.IsError)
        {
            return resultUser.Errors;
        }

        var resultToken = await _userAuthenticator.CreateConfirmRegistrationToken(userId, cancellationToken);
        if (resultToken.IsError)
        {
            return resultToken.Errors;
        }

        var uriBuilder = new UriBuilder(callbackUrl);
        var query = HttpUtility.ParseQueryString(uriBuilder.Query);
        query["id"] = resultUser.Value.Id.ToString();
        query["token"] = resultToken.Value;
        uriBuilder.Query = query.ToString();

        var result = await _emailService.EnqueueConfirmRegistration(
            resultUser.Value,
            uriBuilder.ToString(),
            cancellationToken);

        return result;
    }
}
