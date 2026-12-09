using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Infrastructure;
using Osampim.Modules.Payments.Contracts;
using Osampim.Modules.Payments.Endpoints;
using Osampim.Modules.Payments.Persistence;
using Osampim.Modules.Payments.Services;
using Osampim.Modules.Sales.Events;
using Osampim.Shared.Domain;
using Osampim.Shared.Modules;

namespace Osampim.Modules.Payments;

/// <summary>Sprint 4.3: mobile money and card payments through Paystack or Hubtel (verified with the provider), refunds, settlements, GRA E-VAT signing.</summary>
public sealed class PaymentsModule : IModule
{
    public string Name => "Payments";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<PaymentsDbContext>(configuration, PaymentsDbContext.SchemaName);
        services.AddHttpClient("payments", c => c.Timeout = TimeSpan.FromSeconds(configuration.GetValue("Payments:TimeoutSeconds", 20)));
        services.AddScoped<IPaymentProvider, PaystackProvider>();
        services.AddScoped<IPaymentProvider, HubtelProvider>();
        services.AddScoped<IPaymentProvider, SimulatedProvider>();
        services.AddScoped<ProviderRegistry>();
        services.AddScoped<PaymentsContext>();
        services.AddScoped<GatewayService>();
        services.AddScoped<IGatewayCharges>(sp => sp.GetRequiredService<GatewayService>());
        services.AddScoped<EInvoiceService>();
        services.AddScoped<IFiscalReceipts>(sp => sp.GetRequiredService<EInvoiceService>());
        services.AddScoped<PaymentsAdmin>();
        services.AddScoped<Osampim.Shared.Abstractions.ISiteMetricsSource, PaymentsSiteMetrics>();
        services.AddScoped<EInvoiceEventsHandler>();
        services.AddScoped<IDomainEventHandler<OrderClosed>>(sp => sp.GetRequiredService<EInvoiceEventsHandler>());
        services.AddScoped<IDomainEventHandler<OrderRefunded>>(sp => sp.GetRequiredService<EInvoiceEventsHandler>());
        if (configuration.GetValue("Payments:Worker", true)) services.AddHostedService<PaymentsWorker>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => PaymentsEndpoints.Map(endpoints);
}
