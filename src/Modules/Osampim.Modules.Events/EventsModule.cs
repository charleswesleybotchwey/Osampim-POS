using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Infrastructure;
using Osampim.Modules.Events.Endpoints;
using Osampim.Modules.Events.Persistence;
using Osampim.Modules.Events.Services;
using Osampim.Shared.Modules;

namespace Osampim.Modules.Events;

public sealed class EventsModule : IModule
{
    public string Name => "Events";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<EventsDbContext>(configuration, EventsDbContext.SchemaName);
        services.AddScoped<EventsContext>();
        services.AddScoped<EventService>();
        services.AddScoped<Osampim.Shared.Abstractions.ISiteMetricsSource, EventsSiteMetrics>();
        services.AddScoped<SetupService>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => EventsEndpoints.Map(endpoints);
}
