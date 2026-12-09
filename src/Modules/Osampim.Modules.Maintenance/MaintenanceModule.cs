using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Infrastructure;
using Osampim.Modules.Maintenance.Endpoints;
using Osampim.Modules.Maintenance.Persistence;
using Osampim.Modules.Maintenance.Services;
using Osampim.Shared.Modules;

namespace Osampim.Modules.Maintenance;

public sealed class MaintenanceModule : IModule
{
    public string Name => "Maintenance";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<MaintenanceDbContext>(configuration, MaintenanceDbContext.SchemaName);
        services.AddScoped<MaintenanceContext>();
        services.AddScoped<AssetService>();
        services.AddScoped<TicketService>();
        services.AddScoped<PlanningService>();
        services.AddScoped<Osampim.Shared.Abstractions.ISiteMetricsSource, MaintenanceSiteMetrics>();
        services.AddScoped<Osampim.Shared.Domain.IDomainEventHandler<Osampim.Modules.FrontDesk.Contracts.GuestIssueReported>, GuestIssueHandler>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => MaintenanceEndpoints.Map(endpoints);
}
