using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Infrastructure;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Accounting.Endpoints;
using Osampim.Modules.Accounting.Persistence;
using Osampim.Modules.Accounting.Services;
using Osampim.Modules.Sales.Events;
using Osampim.Shared.Domain;
using Osampim.Shared.Modules;

namespace Osampim.Modules.Accounting;

public sealed class AccountingModule : IModule
{
    public string Name => "Accounting";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<AccountingDbContext>(configuration, AccountingDbContext.SchemaName);
        services.AddScoped<LedgerService>();
        services.AddScoped<IJournalPoster>(sp => sp.GetRequiredService<LedgerService>());
        services.AddScoped<ChartService>();
        services.AddScoped<PayablesService>();
        services.AddScoped<IPayablesGateway, PayablesGateway>();
        services.AddScoped<TreasuryService>();
        services.AddScoped<StatementService>();
        services.AddScoped<BudgetService>();
        services.AddScoped<YearEndService>();
        services.AddSingleton(new AutoPostOptions(TimeSpan.FromSeconds(Math.Max(0, configuration.GetValue<int?>("Accounting:StockLagSeconds") ?? 120))));
        services.AddScoped<AutoPostService>();
        services.AddScoped<IDomainEventHandler<OrderClosed>>(sp => sp.GetRequiredService<AutoPostService>());
        services.AddScoped<IDomainEventHandler<OrderPaymentReversed>>(sp => sp.GetRequiredService<AutoPostService>());
        services.AddScoped<IDomainEventHandler<OrderRefunded>>(sp => sp.GetRequiredService<AutoPostService>());
        services.AddScoped<IDomainEventHandler<CashSessionClosed>>(sp => sp.GetRequiredService<AutoPostService>());
        if (configuration.GetValue("Accounting:AutoPost", true)) services.AddHostedService<AutoPostWorker>();
        services.AddScoped<IModuleSeeder, AccountingSeeder>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => AccountingEndpoints.Map(endpoints);
}
