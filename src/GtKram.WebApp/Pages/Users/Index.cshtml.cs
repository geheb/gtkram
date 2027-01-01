using GtKram.Application.UseCases.User.Commands;
using GtKram.Application.UseCases.User.Queries;
using GtKram.Domain.Models;
using GtKram.Infrastructure.AspNetCore.Routing;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace GtKram.WebApp.Pages.Users;

[Node("Benutzer", FromPage = typeof(Pages.IndexModel))]
[Authorize(Roles = "MANAGER,ADMIN", Policy = Policies.TwoFactorAuth)]
public sealed class IndexModel : PageModel
{
    private readonly IMediator _mediator;

    public User[] Items { get; private set; } = [];
    public int UsersConfirmed { get; set; }
    public int UsersNotConfirmed { get; set; }
    public int UsersLocked { get; set; }

    public IndexModel(IMediator mediator)
    {
        _mediator = mediator;
    }

    public async Task OnGetAsync(int filter, CancellationToken cancellationToken)
    {
        var items = await _mediator.Send(new GetAllUsersQuery(), cancellationToken);

        Items = filter switch
        {
            1 => items.Where(u => !u.IsEmailConfirmed).ToArray(),
            2 => items.Where(u => u.LockoutEndDate.HasValue).ToArray(),
            _ => items
        };

        UsersConfirmed = Items.Count(u => u.IsEmailConfirmed);
        UsersNotConfirmed = Items.Count(u => !u.IsEmailConfirmed);
        UsersLocked = Items.Count(u => u.LockoutEndDate.HasValue);
    }

    public async Task<IActionResult> OnPostConfirmEmail(Guid id, CancellationToken cancellationToken)
    {
        var callbackUrl = Url.PageLink("/Login/ConfirmRegistration", values: new { id, token = string.Empty });
        var result = await _mediator.Send(new SendConfirmRegistrationCommand(id, callbackUrl!), cancellationToken);
        return new JsonResult(!result.IsError);
    }

    public async Task<IActionResult> OnPostResetTwoFactorAsync(Guid id, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(new ResetOtpCommand(id), cancellationToken);
        return new JsonResult(!result.IsError);
    }
}
