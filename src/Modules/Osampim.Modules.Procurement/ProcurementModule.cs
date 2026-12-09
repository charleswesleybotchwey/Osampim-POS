using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Infrastructure;
using Osampim.Modules.Procurement.Endpoints;
using Osampim.Modules.Procurement.Persistence;
using Osampim.Modules.Procurement.Services;
using Osampim.Shared.Modules;

namespace Osampim.Modules.Procurement;

public sealed class ProcurementModule : IModule
{
    public string Name => "Procurement";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<ProcurementDbContext>(configuration, ProcurementDbContext.SchemaName);
        services.AddScoped<ProcurementContext>();
        services.AddScoped<RequisitionService>();
        services.AddScoped<OrderService>();
        services.AddScoped<SourcingService>();
        services.AddScoped<SettlementService>();
        services.AddScoped<InsightService>();
        services.AddScoped<Osampim.Modules.Inventory.Contracts.IOpenOrders, OpenOrders>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => ProcurementEndpoints.Map(endpoints);
}
