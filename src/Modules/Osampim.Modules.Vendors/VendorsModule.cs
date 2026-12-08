using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Infrastructure;
using Osampim.Modules.Vendors.Endpoints;
using Osampim.Modules.Vendors.Persistence;
using Osampim.Modules.Vendors.Services;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Modules;

namespace Osampim.Modules.Vendors;

public sealed class VendorsModule : IModule
{
    public string Name => "Vendors";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<VendorsDbContext>(configuration, VendorsDbContext.SchemaName);
        services.AddScoped<VendorContext>();
        services.AddScoped<VendorService>();
        services.AddScoped<StatementService>();
        services.AddScoped<IOutletScope, OutletScope>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => VendorsEndpoints.Map(endpoints);
}
