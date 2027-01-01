using GtKram.Application.UseCases.Bazaar.Commands;
using GtKram.Application.UseCases.Bazaar.Models;
using GtKram.Application.UseCases.Bazaar.Queries;
using GtKram.Infrastructure.AspNetCore.Routing;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace GtKram.WebApp.Pages.Bazaars;

[Node("Kinderbasare", FromPage = typeof(Pages.IndexModel))]
[Authorize(Roles = "MANAGER,ADMIN")]
public sealed class IndexModel : PageModel
{
    private readonly IMediator _mediator;

    public EventWithRegistrationCount[] Items { get; private set; } = [];

    public IndexModel(IMediator mediator)
    {
        _mediator = mediator;
    }

    public async Task OnGetAsync(bool includeAll, CancellationToken cancellationToken)
    {
        Items = await _mediator.Send(new GetEventsWithRegistrationCountQuery(includeAll), cancellationToken);
    }

    public async Task<IActionResult> OnPostDeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var result = await _mediator.Send(new DeleteEventCommand(id), cancellationToken);
        return new JsonResult(!result.IsError);
    }
}
