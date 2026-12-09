using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Infrastructure;
using Osampim.Modules.Sales.Endpoints;
using Osampim.Modules.Sales.Persistence;
using Osampim.Modules.Sales.Services;
using Osampim.Shared.Modules;

namespace Osampim.Modules.Sales;

public sealed class SalesModule : IModule
{
    public string Name => "Sales";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<SalesDbContext>(configuration, SalesDbContext.SchemaName);
        services.AddScoped<CashSessionService>();
        services.AddScoped<OrderService>();
        services.AddScoped<TableService>();
        services.AddScoped<Osampim.Modules.Sales.Events.IOrderIntake, OrderIntake>();
        services.AddScoped<KitchenService>();
        services.AddScoped<HappyHourService>();
        services.AddScoped<IModuleSeeder, SalesSeeder>();
        services.AddScoped<SalesReportService>();
        services.AddScoped<Osampim.Shared.Abstractions.ISiteMetricsSource, SalesSiteMetrics>();
        services.AddScoped<Osampim.Modules.Sales.Events.ISalesLedger, SalesLedger>();
        services.AddScoped<Osampim.Modules.Sales.Events.IStaffActivitySource, StaffActivitySource>();
        services.AddScoped<Osampim.Modules.Sales.Events.ISalesDocuments, SalesDocuments>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        OrderEndpoints.Map(endpoints);
        CashSessionEndpoints.Map(endpoints);
        ReportEndpoints.Map(endpoints);
    }
}
