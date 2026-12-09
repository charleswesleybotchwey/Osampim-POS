using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Infrastructure;
using Osampim.Modules.Hr.Endpoints;
using Osampim.Modules.Hr.Persistence;
using Osampim.Modules.Hr.Services;
using Osampim.Shared.Modules;

namespace Osampim.Modules.Hr;

public sealed class HrModule : IModule
{
    public string Name => "HR";

    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<HrDbContext>(configuration, HrDbContext.SchemaName);
        services.AddScoped<HrContext>();
        services.AddScoped<Osampim.Shared.Abstractions.ISiteMetricsSource, HrSiteMetrics>();
        services.AddScoped<EmployeeService>();
        services.AddScoped<AttendanceService>();
        services.AddScoped<Osampim.Shared.Abstractions.IStaffClock, StaffClock>();
        services.AddScoped<LeaveService>();
        services.AddScoped<PayrollService>();
        services.AddScoped<PeopleService>();
        services.AddScoped<StaffPortalService>();
        services.AddScoped<IModuleSeeder, HrSeeder>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => HrEndpoints.Map(endpoints);
}
