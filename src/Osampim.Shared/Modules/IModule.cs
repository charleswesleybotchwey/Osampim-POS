using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Osampim.Shared.Modules;

/// <summary>
/// A business module of the monolith. The host discovers modules, registers their services, and maps their endpoints
/// under /api. Modules must not reference each other's DbContexts or entities — only *.Contracts.
/// </summary>
public interface IModule
{
    string Name { get; }
    void ConfigureServices(IServiceCollection services, IConfiguration configuration);
    void MapEndpoints(IEndpointRouteBuilder endpoints);
}

/// <summary>Optional: a module that seeds reference data on first run.</summary>
public interface IModuleSeeder
{
    /// <summary>Lower runs first. Identity seeds before Organisation, etc.</summary>
    int Order { get; }
    Task SeedAsync(IServiceProvider scopedServices, CancellationToken ct);
}
