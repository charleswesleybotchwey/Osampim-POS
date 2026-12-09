using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Infrastructure;
using Osampim.Modules.Cloud.Endpoints;
using Osampim.Modules.Cloud.Persistence;
using Osampim.Modules.Cloud.Services;
using Osampim.Shared.Modules;

namespace Osampim.Modules.Cloud;

/// <summary>Sprint 4.5: the owners' cloud hub (Deployment:Mode = Cloud) and each property's link to it.</summary>
public sealed class CloudModule : IModule
{
    public string Name => "Cloud";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<CloudDbContext>(configuration, CloudDbContext.SchemaName);
        services.AddHttpClient("cloud", c => c.Timeout = TimeSpan.FromSeconds(configuration.GetValue("Cloud:TimeoutSeconds", 60)));
        services.AddScoped<CloudContext>();
        services.AddScoped<HubService>();
        services.AddScoped<LinkService>();
        services.AddMemoryCache();
        services.AddScoped<GroupReportService>();
        if (configuration.GetValue("Cloud:Worker", true)) services.AddHostedService<CloudWorker>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => CloudEndpoints.Map(endpoints);
}
