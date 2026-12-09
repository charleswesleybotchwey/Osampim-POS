using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Infrastructure;
using Osampim.Modules.Catalogue.Contracts;
using Osampim.Modules.Catalogue.Endpoints;
using Osampim.Modules.Catalogue.Persistence;
using Osampim.Modules.Catalogue.Services;
using Osampim.Shared.Modules;

namespace Osampim.Modules.Catalogue;

public sealed class CatalogueModule : IModule
{
    public string Name => "Catalogue";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<CatalogueDbContext>(configuration, CatalogueDbContext.SchemaName);
        services.AddScoped<ICatalogueReader, CatalogueReader>();
        services.AddScoped<IMenuReader, MenuReader>();
        services.AddScoped<IModuleSeeder, CatalogueSeeder>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => CatalogueEndpoints.Map(endpoints);
}
