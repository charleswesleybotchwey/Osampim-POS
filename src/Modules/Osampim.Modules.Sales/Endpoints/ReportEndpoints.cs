using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Osampim.Modules.Sales.Services;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Reporting;
using Osampim.Shared.Security;

namespace Osampim.Modules.Sales.Endpoints;

public static class ReportEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/reports/sales").WithTags("Reports").RequireAuthorization(Permissions.ReportsView);

        g.MapGet("/summary", async (DateOnly? from, DateOnly? to, Guid? outletId, SalesReportService svc, IClock clock, CancellationToken ct) =>
            Period(from, to, clock) is { Period: { } p } ? Results.Ok(await svc.SummaryAsync(p, outletId, ct)) : Bad(from, to, clock));

        g.MapGet("/products", async (DateOnly? from, DateOnly? to, Guid? outletId, SalesReportService svc, IClock clock, CancellationToken ct) =>
            Period(from, to, clock) is { Period: { } p } ? Results.Ok(await svc.ProductsAsync(p, outletId, ct)) : Bad(from, to, clock));

        g.MapGet("/cashiers", async (DateOnly? from, DateOnly? to, Guid? outletId, SalesReportService svc, IClock clock, CancellationToken ct) =>
            Period(from, to, clock) is { Period: { } p } ? Results.Ok(await svc.CashiersAsync(p, outletId, ct)) : Bad(from, to, clock));
    }

    private static (ReportPeriod? Period, string? Error) Period(DateOnly? from, DateOnly? to, IClock clock) => ReportPeriod.Resolve(from, to, clock.UtcNow, clock.TimeZone);
    private static IResult Bad(DateOnly? from, DateOnly? to, IClock clock) => Results.Problem(Period(from, to, clock).Error, statusCode: 400);
}
