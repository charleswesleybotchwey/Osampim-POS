using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Infrastructure;
using Osampim.Modules.Devices.Endpoints;
using Osampim.Modules.Devices.Persistence;
using Osampim.Modules.Devices.Services;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Shared.Domain;
using Osampim.Shared.Modules;

namespace Osampim.Modules.Devices;

/// <summary>Sprint 5.3: biometric time clocks (ZKTeco push) and room key cards. Scales, label printers and customer displays are driven by the tills themselves.</summary>
public sealed class DevicesModule : IModule
{
    public string Name => "Devices";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<DevicesDbContext>(configuration, DevicesDbContext.SchemaName);
        services.AddScoped<DevicesContext>();
        services.AddScoped<ClockService>();
        services.AddScoped<ClockProtocol>();
        services.AddScoped<KeyService>();
        services.AddScoped<IDomainEventHandler<StayRoomReleased>, KeyExpiryHandler>();
        if (configuration.GetValue("Devices:Worker", true)) services.AddHostedService<DevicesWorker>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => DevicesEndpoints.Map(endpoints);
}
