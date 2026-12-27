using FluentMigrator.Runner;
using GtKram.Application.Services;
using GtKram.Infrastructure.Database;
using GtKram.Infrastructure.Email;
using GtKram.Infrastructure.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GtKram.Infrastructure.Worker;

internal sealed class HostedWorker : BackgroundService
{
    private readonly ILogger _logger;
    private readonly IServiceScopeFactory _serviceScopeFactory;

    public HostedWorker(
        ILogger<HostedWorker> logger,
        IServiceScopeFactory serviceScopeFactory)
    {
        _logger = logger;
        _serviceScopeFactory = serviceScopeFactory;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await HandleMigration(stoppingToken);

        await using (var scope = _serviceScopeFactory.CreateAsyncScope())
        {
            var migration = scope.ServiceProvider.GetRequiredService<SqliteMigration>();
            await migration.Execute(stoppingToken);
        }

        await HandleSuperUser();

        while (!stoppingToken.IsCancellationRequested)
        {
            await HandleEmails(stoppingToken);

            await Task.Delay(30000, stoppingToken);
        }
    }

    private async Task HandleMigration(CancellationToken cancellationToken)
    {
        await using var scope = _serviceScopeFactory.CreateAsyncScope();

        var dbContext = scope.ServiceProvider.GetRequiredService<ISqlContext>();
        var connection = await dbContext.GetConnection(cancellationToken);

        var runner = scope.ServiceProvider.GetRequiredService<IMigrationRunner>();
        if (runner.HasMigrationsToApplyUp())
        {
            _logger.LogInformation("Run database migration ...");
            runner.MigrateUp();
        }
    }

    private async Task HandleSuperUser()
    {
        await using var scope = _serviceScopeFactory.CreateAsyncScope();
        var contextInitializer = scope.ServiceProvider.GetRequiredService<DbContextInitializer>();
        await contextInitializer.CreateSuperAdmin();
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
                    _logger.LogError("Update der EmailQueue {Id} fehlgeschlagen: {Error}",
                        model.Id,
                        string.Join(",", result.Errors.Select(e => $"{e.Code}:{e.Description}")));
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
