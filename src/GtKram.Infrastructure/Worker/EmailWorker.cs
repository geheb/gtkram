using GtKram.Infrastructure.Email;
using GtKram.Infrastructure.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GtKram.Infrastructure.Worker;

internal sealed class EmailWorker : BackgroundService
{
    private readonly ILogger _logger;
    private readonly IServiceScopeFactory _serviceScopeFactory;

    public EmailWorker(
        ILogger<EmailWorker> logger,
        IServiceScopeFactory serviceScopeFactory)
    {
        _logger = logger;
        _serviceScopeFactory = serviceScopeFactory;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await HandleEmails(stoppingToken);
            await Task.Delay(30000, stoppingToken);
        }
    }

    internal async Task HandleEmails(CancellationToken cancellationToken)
    {
        await using var scope = _serviceScopeFactory.CreateAsyncScope();

        var emailQueueRepository = scope.ServiceProvider.GetRequiredService<EmailQueues>();
        var smtpDispatcher = scope.ServiceProvider.GetRequiredService<SmtpDispatcher>();

        var models = await emailQueueRepository.GetNotSent(30, cancellationToken);

        foreach (var model in models)
        {
            try
            {
                await smtpDispatcher.Send(
                    model.Recipient,
                    model.Subject,
                    model.Body,
                    model.AttachmentBlob,
                    model.AttachmentName,
                    model.AttachmentMimeType,
                    cancellationToken);

                var result = await emailQueueRepository.UpdateSent(model.Id, cancellationToken);
                if (result.IsError)
                {
                    _logger.LogError("Update der EmailQueue {Id} fehlgeschlagen: {@Errors}",
                        model.Id,
                        result.Errors.Select(e => new { e.Code, e.Description }));
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Emailversand {Id} fehlgeschlagen.", model.Id);
            }
        }
    }
}
