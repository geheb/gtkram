using ErrorOr;
using GtKram.Application.Converter;
using GtKram.Application.Options;
using GtKram.Application.Services;
using GtKram.Infrastructure.Repositories;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using System.Net;
using System.Text;

namespace GtKram.Infrastructure.Email;

internal sealed class EmailService : IEmailService
{
    private readonly TemplateRenderer _templateRenderer;
    private readonly AppSettings _appSettings;
    private readonly EmailQueues _repository;
    private readonly TimeSpan _confirmEmailTimeout;
    private readonly TimeSpan _changeEmailOrPasswordTimeout;

    public EmailService(
        EmailQueues repository,
        IOptions<AppSettings> appSettings,
        IOptions<ConfirmEmailDataProtectionTokenProviderOptions> confirmEmailOptions,
        IOptions<DataProtectionTokenProviderOptions> changeEmailOrPasswordOptions)
    {
        _templateRenderer = new(GetType().Assembly);
        _appSettings = appSettings.Value;
        _repository = repository;
        _confirmEmailTimeout = confirmEmailOptions.Value.TokenLifespan;
        _changeEmailOrPasswordTimeout = changeEmailOrPasswordOptions.Value.TokenLifespan;
    }

    public async Task<ErrorOr<Success>> EnqueueChangeEmail(Domain.Models.User user, string callbackUrl, CancellationToken cancellationToken)
    {
        var dc = new GermanDateTimeConverter();

        var title = "E-Mail-Adresse ändern";
        var templateModel = new
        {
            title = WebUtility.HtmlEncode(title),
            name = WebUtility.HtmlEncode(user.Name.Split(' ')[0]),
            link = WebUtility.HtmlEncode(callbackUrl),
            timeout = dc.Format(_changeEmailOrPasswordTimeout),
            signature = WebUtility.HtmlEncode(_appSettings.Organizer)
        };

        var message = await _templateRenderer.Render("ChangeEmail.html", templateModel);

        var model = new Domain.Models.EmailQueue
        {
            Recipient = user.Email,
            Subject = title,
            Body = message
        };

        return await _repository.Create(model, cancellationToken);
    }

    public async Task<ErrorOr<Success>> EnqueueConfirmRegistration(Domain.Models.User user, string callbackUrl, CancellationToken cancellationToken)
    {
        var dc = new GermanDateTimeConverter();

        var title = "Kontoregistrierung bestätigen";
        var templateModel = new
        {
            title = WebUtility.HtmlEncode(title),
            name = WebUtility.HtmlEncode(user.Name.Split(' ')[0]),
            link = WebUtility.HtmlEncode(callbackUrl),
            timeout = dc.Format(_confirmEmailTimeout),
            signature = WebUtility.HtmlEncode(_appSettings.Organizer)
        };

        var message = await _templateRenderer.Render("ConfirmRegistration.html", templateModel);

        var model = new Domain.Models.EmailQueue
        {
            Recipient = user.Email,
            Subject = title,
            Body = message
        };

        return await _repository.Create(model, cancellationToken);
    }

    public async Task<ErrorOr<Success>> EnqueueResetPassword(Domain.Models.User user, string callbackUrl, CancellationToken cancellationToken)
    {
        var dc = new GermanDateTimeConverter();

        var title = "Passwort zurücksetzen";
        var templateModel = new
        {
            title = WebUtility.HtmlEncode(title),
            name = WebUtility.HtmlEncode(user.Name.Split(' ')[0]),
            link = WebUtility.HtmlEncode(callbackUrl),
            timeout = dc.Format(_changeEmailOrPasswordTimeout),
            signature = WebUtility.HtmlEncode(_appSettings.Organizer)
        };

        var message = await _templateRenderer.Render("ResetPassword.html", templateModel);

        var model = new Domain.Models.EmailQueue
        {
            Recipient = user.Email,
            Subject = title,
            Body = message
        };

        return await _repository.Create(model, cancellationToken);
    }

    public async Task<ErrorOr<Success>> EnqueueAcceptSeller(Domain.Models.Event @event, string email, string name, CancellationToken cancellationToken)
    {
        var editEndDate = @event.EditArticleEnd ?? @event.Start;
        var pickUpStart = @event.PickUpLabelsStart?? @event.Start;
        var pickUpEnd = @event.PickUpLabelsEnd ?? @event.Start;
        var dc = new GermanDateTimeConverter();

        var title = $"Zusage zum {@event.Name}";
        var templateModel = new
        {
            title = WebUtility.HtmlEncode(title),
            name = WebUtility.HtmlEncode(name.Split(' ')[0]),
            eventname = WebUtility.HtmlEncode(@event.Name),
            date = dc.FormatFull(@event.Start, @event.End),
            address = WebUtility.HtmlEncode(@event.Address),
            editenddate = dc.FormatFull(editEndDate, editEndDate),
            appurl = WebUtility.HtmlEncode(_appSettings.PublicUrl),
            signature = WebUtility.HtmlEncode(_appSettings.Organizer),
            pickupdate = dc.FormatFull(pickUpStart, pickUpEnd),
        };

        var message = await _templateRenderer.Render("AcceptSeller.html", templateModel);
        var calendarEvent = new CalendarEvent().Create("Abholung der Etiketten", @event.Address, pickUpStart, pickUpEnd);

        var model = new Domain.Models.EmailQueue
        {
            Recipient = email,
            Subject = title,
            Body = message,
            AttachmentBlob = Encoding.UTF8.GetBytes(calendarEvent),
            AttachmentName = "event.ics",
            AttachmentMimeType = CalendarEvent.MimeType
        };

        return await _repository.Create(model, cancellationToken);
    }

    public async Task<ErrorOr<Success>> EnqueueDenySeller(Domain.Models.Event @event, string email, string name, CancellationToken cancellationToken)
    {
        var dc = new GermanDateTimeConverter();

        var title = $"Absage zum {@event.Name}";
        var templateModel = new
        {
            title = WebUtility.HtmlEncode(title),
            name = WebUtility.HtmlEncode(name.Split(' ')[0]),
            eventname = WebUtility.HtmlEncode(@event.Name),
            date = dc.FormatFull(@event.Start, @event.End),
            address = WebUtility.HtmlEncode(@event.Address),
            signature = WebUtility.HtmlEncode(_appSettings.Organizer),
        };

        var message = await _templateRenderer.Render("DenySeller.html", templateModel);

        var model = new Domain.Models.EmailQueue
        {
            Recipient = email,
            Subject = title,
            Body = message
        };

        return await _repository.Create(model, cancellationToken);
    }

    public async Task<ErrorOr<Success>> EnqueueSellerHasNoArticles(Domain.Models.Event @event, string email, string name, CancellationToken cancellationToken)
    {
        var editEndDate = @event.EditArticleEnd ?? @event.Start;
        var pickUpStart = @event.PickUpLabelsStart ?? @event.Start;
        var pickUpEnd = @event.PickUpLabelsEnd ?? @event.Start;
        var dc = new GermanDateTimeConverter();

        var title = $"Teilnahme am {@event.Name}";
        var templateModel = new
        {
            title = WebUtility.HtmlEncode(title),
            name = WebUtility.HtmlEncode(name.Split(' ')[0]),
            eventname = WebUtility.HtmlEncode(@event.Name),
            date = dc.FormatFull(@event.Start, @event.End),
            address = WebUtility.HtmlEncode(@event.Address),
            editenddate = dc.FormatFull(editEndDate, editEndDate),
            appurl = WebUtility.HtmlEncode(_appSettings.PublicUrl),
            signature = WebUtility.HtmlEncode(_appSettings.Organizer),
            pickupdate = dc.FormatFull(pickUpStart, pickUpEnd),
        };

        var message = await _templateRenderer.Render("SellerHasNoArticles.html", templateModel);

        var model = new Domain.Models.EmailQueue
        {
            Recipient = email,
            Subject = title,
            Body = message,
        };

        return await _repository.Create(model, cancellationToken);
    }
}
