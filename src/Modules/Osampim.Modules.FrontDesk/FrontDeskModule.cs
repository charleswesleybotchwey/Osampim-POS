using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Infrastructure;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.Payments.Contracts;
using Osampim.Modules.Sales.Events;
using Osampim.Shared.Domain;
using Osampim.Modules.FrontDesk.Endpoints;
using Osampim.Modules.FrontDesk.Persistence;
using Osampim.Modules.FrontDesk.Services;
using Osampim.Shared.Modules;

namespace Osampim.Modules.FrontDesk;

public sealed class FrontDeskModule : IModule
{
    public string Name => "FrontDesk";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<FrontDeskDbContext>(configuration, FrontDeskDbContext.SchemaName);
        services.AddScoped<FrontDeskScope>();
        services.AddScoped<SetupService>();
        services.AddScoped<ReservationService>();
        services.AddScoped<FrontOfficeService>();
        services.AddScoped<DayUseService>();
        services.AddScoped<NightAuditService>();
        services.AddScoped<InvoiceService>();
        services.AddScoped<HousekeepingService>();
        services.AddScoped<GuestLaundryService>();
        services.AddScoped<IRoomChargeDirectory, RoomChargeDirectory>();
        services.AddScoped<IStayKeys, StayKeyDirectory>();
        services.AddScoped<IRoomBlocks, RoomBlocks>();
        services.AddScoped<IGuestDirectory, GuestDirectory>();
        services.AddScoped<GuestStayService>();
        services.AddScoped<Osampim.Shared.Abstractions.ISiteMetricsSource, FrontDeskSiteMetrics>();
        services.AddScoped<IGuestStays>(sp => sp.GetRequiredService<GuestStayService>());
        services.AddScoped<IDomainEventHandler<GatewayChargeSucceeded>, GuestFolioPaymentHandler>();
        services.AddScoped<IOnlineReservations, OnlineReservations>();
        services.AddScoped<IRateOutlook, RateOutlook>();
        services.AddScoped<IFrontOfficeLedger, FrontOfficeLedger>();
        services.AddScoped<IDomainEventHandler<OrderClosed>, PosRoomChargeHandler>();
        services.AddScoped<IModuleSeeder, FrontDeskSeeder>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        FrontDeskEndpoints.Map(endpoints);
        HousekeepingEndpoints.Map(endpoints);
    }
}
