using GtKram.Application.Services;
using GtKram.Application.UseCases.User.Commands;
using GtKram.Application.UseCases.User.Extensions;
using GtKram.Infrastructure.AspNetCore.Annotations;
using GtKram.Infrastructure.AspNetCore.Extensions;
using GtKram.Infrastructure.AspNetCore.Routing;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System.ComponentModel.DataAnnotations;

namespace GtKram.WebApp.Pages.MyAccount;

[Node("E-Mail-Adresse ändern", FromPage = typeof(IndexModel))]
[Authorize]
public sealed class ChangeEmailModel : PageModel
{
    private readonly IMediator _mediator;
    private readonly ICurrentUser _currentUser;

    [Display(Name = "Aktuelle E-Mail-Adresse")]
    public string? CurrentEmail { get; set; }

    [BindProperty, Display(Name = "Neue E-Mail-Adresse")]
    [RequiredField, EmailLengthField, EmailField]
    public string? NewEmail { get; set; }

    [BindProperty, Display(Name = "Aktuelles Passwort")]
    [RequiredField, PasswordLengthField(MinimumLength = 8)]
    public string? CurrentPassword { get; set; }

    public ChangeEmailModel(IMediator mediator, ICurrentUser currentUser)
    {
        _mediator = mediator;
        _currentUser = currentUser;
    }

    public void OnGet()
    {
        CurrentEmail = _currentUser.Email;
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        CurrentEmail = _currentUser.Email;

        if (!ModelState.IsValid) return Page();

        var callbackUrl = Url.PageLink("/Login/ConfirmChangeEmail", values: new { id = string.Empty, token = string.Empty, email = NewEmail });

        var result = await _mediator.Send(new SendChangeEmailCommand(NewEmail!, CurrentPassword!, callbackUrl!), cancellationToken);

        if (result.IsError)
        {
            ModelState.AddError(result.Errors);
            return Page();
        }       

        return RedirectToPage("Index", new { message = 2 });
    }
}
