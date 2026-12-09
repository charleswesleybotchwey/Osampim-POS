using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Infrastructure;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.Payments.Contracts;
using Osampim.Modules.Platform.Endpoints;
using Osampim.Modules.Platform.Persistence;
using Osampim.Modules.Platform.Services;
using Osampim.Modules.Sales.Events;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Domain;
using Osampim.Shared.Modules;

namespace Osampim.Modules.Platform;

/// <summary>Sprint 5.1: licences, white labelling, the public API and webhooks.</summary>
public sealed class PlatformModule : IModule
{
    public string Name => "Platform";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<PlatformDbContext>(configuration, PlatformDbContext.SchemaName);
        services.AddSingleton<LicenceService>();
        services.AddSingleton<ILicenceGuard>(sp => sp.GetRequiredService<LicenceService>());
        services.AddScoped<LicenceUsage>();
        services.AddScoped<LicenceAdmin>();
        services.AddScoped<BrandingService>();
        services.AddScoped<ApiKeyService>();
        services.AddScoped<WebhookService>();
        services.AddScoped<IWebhookPublisher>(sp => sp.GetRequiredService<WebhookService>());
        services.AddScoped<WebhookEventsHandler>();
        services.AddScoped<IDomainEventHandler<ReservationChanged>>(sp => sp.GetRequiredService<WebhookEventsHandler>());
        services.AddScoped<IDomainEventHandler<OrderClosed>>(sp => sp.GetRequiredService<WebhookEventsHandler>());
        services.AddScoped<IDomainEventHandler<OrderRefunded>>(sp => sp.GetRequiredService<WebhookEventsHandler>());
        services.AddScoped<IDomainEventHandler<GatewayChargeSucceeded>>(sp => sp.GetRequiredService<WebhookEventsHandler>());
        if (configuration.GetValue("Platform:Worker", true)) services.AddHostedService<WebhookWorker>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => PlatformEndpoints.Map(endpoints);
}
