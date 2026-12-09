using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Infrastructure;
using Osampim.Modules.Automation.Endpoints;
using Osampim.Modules.Automation.Persistence;
using Osampim.Modules.Automation.Services;
using Osampim.Modules.Crm.Contracts;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.Payments.Contracts;
using Osampim.Modules.Sales.Events;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Domain;
using Osampim.Shared.Modules;

namespace Osampim.Modules.Automation;

/// <summary>Sprint 5.3: the notification inbox, managers' when–if–then rules with follow-up tasks, and custom fields.</summary>
public sealed class AutomationModule : IModule
{
    public string Name => "Automation";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<AutomationDbContext>(configuration, AutomationDbContext.SchemaName);
        services.AddScoped<AutomationContext>();
        services.AddScoped<InboxService>();
        services.AddScoped<IInbox>(sp => sp.GetRequiredService<InboxService>());
        services.AddScoped<MyInboxService>();
        services.AddScoped<RuleEngine>();
        services.AddScoped<RuleService>();
        services.AddScoped<FieldService>();
        services.AddScoped<AutomationHandlers>();
        services.AddScoped<IDomainEventHandler<OrderClosed>>(sp => sp.GetRequiredService<AutomationHandlers>());
        services.AddScoped<IDomainEventHandler<OrderRefunded>>(sp => sp.GetRequiredService<AutomationHandlers>());
        services.AddScoped<IDomainEventHandler<OrderVoided>>(sp => sp.GetRequiredService<AutomationHandlers>());
        services.AddScoped<IDomainEventHandler<OrderPaymentReversed>>(sp => sp.GetRequiredService<AutomationHandlers>());
        services.AddScoped<IDomainEventHandler<CashSessionClosed>>(sp => sp.GetRequiredService<AutomationHandlers>());
        services.AddScoped<IDomainEventHandler<ReservationChanged>>(sp => sp.GetRequiredService<AutomationHandlers>());
        services.AddScoped<IDomainEventHandler<StayRoomReleased>>(sp => sp.GetRequiredService<AutomationHandlers>());
        services.AddScoped<IDomainEventHandler<GuestIssueReported>>(sp => sp.GetRequiredService<AutomationHandlers>());
        services.AddScoped<IDomainEventHandler<GatewayChargeSucceeded>>(sp => sp.GetRequiredService<AutomationHandlers>());
        services.AddScoped<IDomainEventHandler<CouponRedeemed>>(sp => sp.GetRequiredService<AutomationHandlers>());
        services.AddScoped<IDomainEventHandler<ClockWentOffline>>(sp => sp.GetRequiredService<AutomationHandlers>());
        services.AddScoped<IDomainEventHandler<KeyCardLost>>(sp => sp.GetRequiredService<AutomationHandlers>());
        if (configuration.GetValue("Automation:Worker", true)) services.AddHostedService<AutomationWorker>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => AutomationEndpoints.Map(endpoints);
}
