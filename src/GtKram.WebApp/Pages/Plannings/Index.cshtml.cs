using GtKram.Application.UseCases.Bazaar.Models;
using GtKram.Application.UseCases.Bazaar.Queries;
using GtKram.Infrastructure.AspNetCore.Routing;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace GtKram.WebApp.Pages.Plannings;

[Node("Planungen", FromPage = typeof(Pages.IndexModel))]
[Authorize(Roles = "MANAGER,ADMIN")]
public sealed class IndexModel : PageModel
{
    private readonly IMediator _mediator;
    public EventWithPlanningCount[] Items { get; private set; } = [];

    public IndexModel(IMediator mediator)
    {
        _mediator = mediator;
    }

    public async Task OnGetAsync(bool includeAll, CancellationToken cancellationToken)
    {
        Items = await _mediator.Send(new GetEventsWithPlanningCountQuery(includeAll), cancellationToken);
    }
}
