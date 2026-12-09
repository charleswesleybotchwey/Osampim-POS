using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Infrastructure;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.Portal.Endpoints;
using Osampim.Modules.Portal.Persistence;
using Osampim.Modules.Portal.Services;
using Osampim.Shared.Domain;
using Osampim.Shared.Modules;

namespace Osampim.Modules.Portal;

/// <summary>Sprint 4.2: the public booking site, QR menus and table ordering, and channel-manager connections.</summary>
public sealed class PortalModule : IModule
{
    public string Name => "Portal";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<PortalDbContext>(configuration, PortalDbContext.SchemaName);
        services.AddHttpClient("portal-webhooks", c => c.Timeout = TimeSpan.FromSeconds(15));
        services.AddScoped<PortalContext>();
        services.AddScoped<SiteService>();
        services.AddScoped<BookingService>();
        services.AddScoped<EnquiryService>();
        services.AddScoped<QrService>();
        services.AddScoped<StayPortalService>();
        services.AddScoped<Osampim.Shared.Abstractions.ISiteMetricsSource, PortalSiteMetrics>();
        services.AddScoped<ChannelService>();
        services.AddScoped<PortalUpkeep>();
        services.AddScoped<PortalEventsHandler>();
        services.AddScoped<IDomainEventHandler<ReservationChanged>>(sp => sp.GetRequiredService<PortalEventsHandler>());
        services.AddScoped<IDomainEventHandler<InventoryChanged>>(sp => sp.GetRequiredService<PortalEventsHandler>());
        services.AddScoped<IDomainEventHandler<Osampim.Modules.Payments.Contracts.GatewayChargeSucceeded>>(sp => sp.GetRequiredService<PortalEventsHandler>());
        if (configuration.GetValue("Portal:Worker", true)) services.AddHostedService<PortalWorker>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => PortalEndpoints.Map(endpoints);
}
