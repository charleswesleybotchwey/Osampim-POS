using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Infrastructure;
using Osampim.Modules.Memberships.Endpoints;
using Osampim.Modules.Memberships.Persistence;
using Osampim.Modules.Memberships.Services;
using Osampim.Modules.Payments.Contracts;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Domain;
using Osampim.Shared.Modules;

namespace Osampim.Modules.Memberships;

/// <summary>Sprint 5.1: guest memberships — gym, pool, spa and club plans with renewals, payments and door check-in.</summary>
public sealed class MembershipsModule : IModule
{
    public string Name => "Memberships";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<MembershipsDbContext>(configuration, MembershipsDbContext.SchemaName);
        services.AddScoped<MembershipLedger>();
        services.AddScoped<MembershipService>();
        services.AddScoped<FacilityService>();
        services.AddScoped<MembershipUpkeep>();
        services.AddScoped<IMemberLookup, MemberLookup>();
        services.AddScoped<ISiteMetricsSource, MembershipSiteMetrics>();
        services.AddScoped<IDomainEventHandler<GatewayChargeSucceeded>, MembershipPaymentHandler>();
        if (configuration.GetValue("Memberships:Worker", true)) services.AddHostedService<MembershipWorker>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => MembershipsEndpoints.Map(endpoints);
}
