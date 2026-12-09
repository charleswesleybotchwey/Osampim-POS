using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Infrastructure;
using Osampim.Modules.Intelligence.Endpoints;
using Osampim.Modules.Intelligence.Persistence;
using Osampim.Modules.Intelligence.Services;
using Osampim.Shared.Modules;

namespace Osampim.Modules.Intelligence;

/// <summary>Sprint 5.2: daily briefs, the management assistant, forecasts, pricing suggestions, till flags and invoice scanning — advice only; people decide.</summary>
public sealed class IntelligenceModule : IModule
{
    public string Name => "Intelligence";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<IntelligenceDbContext>(configuration, IntelligenceDbContext.SchemaName);
        services.AddMemoryCache();
        services.AddSingleton<SecretBox>();
        services.AddSingleton<AiClient>();
        services.AddScoped<IntelContext>();
        services.AddScoped<DailyFigures>();
        services.AddScoped<IntelSettingsService>();
        services.AddScoped<BriefService>();
        services.AddScoped<AssistantService>();
        services.AddScoped<ForecastService>();
        services.AddScoped<PricingService>();
        services.AddScoped<FraudService>();
        services.AddScoped<ScanService>();
        if (configuration.GetValue("Intelligence:Worker", true)) services.AddHostedService<IntelWorker>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => IntelligenceEndpoints.Map(endpoints);
}
