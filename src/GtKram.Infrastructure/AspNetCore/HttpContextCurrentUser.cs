using GtKram.Application.Services;
using GtKram.Application.UseCases.User.Models;
using Microsoft.AspNetCore.Http;
using System.Security.Claims;

namespace GtKram.Infrastructure.AspNetCore;

internal sealed class HttpContextCurrentUser : ICurrentUser
{
    private readonly ClaimsPrincipal? _user;

    public HttpContextCurrentUser(IHttpContextAccessor accessor)
    {
        if (accessor.HttpContext?.User.Identity?.IsAuthenticated == true)
        {
            _user = accessor.HttpContext.User;
        }
    }

    public Guid? Id => 
        _user is not null 
        && Guid.TryParse(_user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public string? Email => _user?.FindFirstValue(ClaimTypes.Email);

    public bool IsAdmin => _user?.IsInRole(Roles.Admin) == true;
}