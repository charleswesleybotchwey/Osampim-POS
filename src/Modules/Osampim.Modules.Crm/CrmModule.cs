using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Infrastructure;
using Osampim.Modules.Crm.Contracts;
using Osampim.Modules.Crm.Endpoints;
using Osampim.Modules.Crm.Persistence;
using Osampim.Modules.Crm.Services;
using Osampim.Shared.Domain;
using Osampim.Shared.Modules;

namespace Osampim.Modules.Crm;

public sealed class CrmModule : IModule
{
    public string Name => "Crm";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<CrmDbContext>(configuration, CrmDbContext.SchemaName);
        services.AddHttpClient("crm-messaging", c => c.Timeout = TimeSpan.FromSeconds(20));
        services.AddScoped<CrmContext>();
        services.AddScoped<LoyaltyEngine>();
        services.AddScoped<ProfileService>();
        services.AddScoped<LoyaltyService>();
        services.AddScoped<VoucherService>();
        services.AddScoped<FeedbackService>();
        services.AddScoped<CampaignService>();
        services.AddScoped<AudienceBuilder>();
        services.AddScoped<MessageSender>();
        services.AddScoped<CrmUpkeep>();
        services.AddScoped<CrmWallet>();
        services.AddScoped<ITransactionalMessages, TransactionalMessages>();
        services.AddScoped<ICoupons>(sp => sp.GetRequiredService<CrmWallet>());
        services.AddScoped<ILoyaltyWallet>(sp => sp.GetRequiredService<CrmWallet>());
        services.AddScoped<CrmEventsHandler>();
        services.AddScoped<IDomainEventHandler<CustomerActivity>>(sp => sp.GetRequiredService<CrmEventsHandler>());
        services.AddScoped<IDomainEventHandler<CouponRedeemed>>(sp => sp.GetRequiredService<CrmEventsHandler>());
        if (configuration.GetValue("Crm:Worker", true)) services.AddHostedService<CrmWorker>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => CrmEndpoints.Map(endpoints);
}
