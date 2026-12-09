using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Infrastructure;
using Osampim.Modules.Inventory.Endpoints;
using Osampim.Modules.Inventory.Handlers;
using Osampim.Modules.Inventory.Persistence;
using Osampim.Modules.Inventory.Services;
using Osampim.Modules.Sales.Events;
using Osampim.Shared.Domain;
using Osampim.Shared.Modules;

namespace Osampim.Modules.Inventory;

public sealed class InventoryModule : IModule
{
    public string Name => "Inventory";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<InventoryDbContext>(configuration, InventoryDbContext.SchemaName);
        services.AddScoped<StockLedger>();
        services.AddScoped<Osampim.Modules.Inventory.Contracts.IStockLedger, StockJournalSource>();
        services.AddScoped<Osampim.Modules.Inventory.Contracts.IStockOutlook, StockOutlook>();
        services.AddScoped<Osampim.Modules.Inventory.Contracts.IPurchaseStock, PurchaseStock>();
        services.AddScoped<InventoryService>();
        services.AddScoped<StockReportService>();
        services.AddScoped<Osampim.Modules.Inventory.Contracts.IStockAvailability, StockAvailability>();
        services.AddScoped<ProductWastageService>();
        services.AddScoped<CrateService>();
        services.AddScoped<Osampim.Modules.Inventory.Contracts.IWastageLedger>(sp => sp.GetRequiredService<ProductWastageService>());
        services.AddScoped<SaleStockHandler>();
        services.AddScoped<IDomainEventHandler<OrderClosed>>(sp => sp.GetRequiredService<SaleStockHandler>());
        services.AddScoped<IDomainEventHandler<OrderRefunded>>(sp => sp.GetRequiredService<SaleStockHandler>());
        services.AddScoped<IModuleSeeder, InventorySeeder>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => InventoryEndpoints.Map(endpoints);
}
