using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Infrastructure.Auditing;
using Osampim.Infrastructure.Backups;
using Osampim.Infrastructure.Outbox;
using Osampim.Infrastructure.Persistence;
using Osampim.Infrastructure.Security;
using Osampim.Infrastructure.Sync;
using Osampim.Shared.Abstractions;

namespace Osampim.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddOsampimInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, HttpCurrentUser>();
        services.AddSingleton<IClock>(_ => new SystemClock(configuration["Deployment:TimeZone"] ?? "Africa/Accra"));
        services.AddScoped<IOperationClock, HttpOperationClock>();
        services.AddScoped<AuditInterceptor>();
        services.AddScoped<Osampim.Shared.Abstractions.SiteMetricsCollector>();
        services.AddScoped<IEventBus, ServiceProviderEventBus>();
        services.AddSingleton<BackupStatus>();
        // Sprint 5.4: first-run wizard guard and devices waiting to join.
        services.AddSingleton(sp => new Onboarding.SetupGate(sp.GetService<Microsoft.Extensions.Configuration.IConfiguration>()?["Setup:Code"]));
        services.AddSingleton<Onboarding.JoinRequestStore>();
        services.AddSingleton<BackupService>();
        services.AddHostedService(sp => sp.GetRequiredService<BackupService>());
        services.AddHostedService<OutboxProcessor>();
        services.AddHostedService<IdempotencyCleanupService>();
        services.AddPermissionAuthorization();

        services.AddModuleDbContext<InfrastructureDbContext>(configuration, "infra");
        return services;
    }

    /// <summary>Registers a module DbContext against the single PostgreSQL database with the shared interceptor and per-schema migration history.</summary>
    public static IServiceCollection AddModuleDbContext<TContext>(this IServiceCollection services, IConfiguration configuration, string schema)
        where TContext : DbContext
    {
        var connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("ConnectionStrings:Default is not configured.");

        services.AddDbContext<TContext>((sp, options) =>
        {
            options.UseNpgsql(connectionString, npgsql =>
            {
                npgsql.MigrationsHistoryTable("__ef_migrations_history", schema);
                npgsql.EnableRetryOnFailure(3);
                // Aggregates load several collections (order lines + payments + refunds, folios + postings): one query each, not a cartesian join.
                npgsql.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery);
            });
            options.AddInterceptors(sp.GetRequiredService<AuditInterceptor>());
            // Children of soft-deletable parents (order lines, prices, units…) are only reached through their parent,
            // so the "required end has a query filter" warning does not apply to this model.
            options.ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning));
        });
        return services;
    }
}
