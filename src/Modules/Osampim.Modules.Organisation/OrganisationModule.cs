using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Infrastructure;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Organisation.Endpoints;
using Osampim.Modules.Organisation.Persistence;
using Osampim.Modules.Organisation.Services;
using Osampim.Shared.Modules;

namespace Osampim.Modules.Organisation;

public sealed class OrganisationModule : IModule
{
    public string Name => "Organisation";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<OrganisationDbContext>(configuration, OrganisationDbContext.SchemaName);
        services.AddScoped<TerminalDirectory>();
        services.AddScoped<Osampim.Shared.Abstractions.ILicenceCounter, BranchCounter>();
        services.AddScoped<Osampim.Shared.Abstractions.ILicenceCounter, TerminalCounter>();
        services.AddScoped<Osampim.Shared.Abstractions.ISiteMetricsSource, TerminalSiteMetrics>();
        services.AddScoped<ITerminalDirectory>(sp => sp.GetRequiredService<TerminalDirectory>());
        services.AddScoped<IBranchDirectory>(sp => sp.GetRequiredService<TerminalDirectory>());
        services.AddScoped<OrganisationDirectories>();
        services.AddScoped<ITaxDirectory>(sp => sp.GetRequiredService<OrganisationDirectories>());
        services.AddScoped<ISettingsReader>(sp => sp.GetRequiredService<OrganisationDirectories>());
        services.AddScoped<INumberSequences>(sp => sp.GetRequiredService<OrganisationDirectories>());
        services.AddScoped<IModuleSeeder, OrganisationSeeder>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => OrganisationEndpoints.Map(endpoints);
}
