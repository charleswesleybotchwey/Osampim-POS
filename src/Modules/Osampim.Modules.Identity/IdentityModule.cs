using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Infrastructure;
using Osampim.Modules.Identity.Endpoints;
using Osampim.Modules.Identity.Persistence;
using Osampim.Modules.Identity.Services;
using Osampim.Shared.Modules;

namespace Osampim.Modules.Identity;

public sealed class IdentityModule : IModule
{
    public string Name => "Identity";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.Section));
        services.AddModuleDbContext<IdentityDbContext>(configuration, IdentityDbContext.SchemaName);
        services.AddScoped<TokenService>();
        services.AddScoped<Osampim.Shared.Abstractions.ILicenceCounter, UserCounter>();
        services.AddScoped<AuthService>();
        services.AddScoped<Osampim.Shared.Abstractions.IUserDirectory, UserDirectory>();
        services.AddScoped<IModuleSeeder, IdentitySeeder>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        AuthEndpoints.Map(endpoints);
        UserEndpoints.Map(endpoints);
    }
}
