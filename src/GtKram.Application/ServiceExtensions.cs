using GtKram.Application.Options;
using GtKram.Application.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GtKram.Application;

public static class ServiceExtensions
{
    public static void AddApplication(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<AppSettings>(config.GetSection("App"));
        services.AddMediatorHandler();
        services.AddScoped<UserService>();
    }

    public static void AddMediatorHandler(this IServiceCollection services)
    {
        services.AddMediator(options =>
        {
            options.Namespace = "GtKram.Application.MediatorGenerated";
            options.ServiceLifetime = ServiceLifetime.Scoped;
            options.PipelineBehaviors = [typeof(TransactionBehavior<,>)];
        });
    }
}
