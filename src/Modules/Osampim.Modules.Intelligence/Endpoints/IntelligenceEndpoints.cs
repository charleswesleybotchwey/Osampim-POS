using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Intelligence.Services;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Intelligence.Endpoints;

public static class IntelligenceEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        const string V = Permissions.IntelligenceView, M = Permissions.IntelligenceManage, F = Permissions.IntelligenceFlags, R = Permissions.RatesManage, X = Permissions.ExpenseCreate;
        var g = app.MapGroup("/api/intelligence").RequireAuthorization().WithTags("Intelligence");

        g.MapGet("/settings", async (IntelSettingsService s, CancellationToken ct) => Results.Ok(await s.GetAsync(ct))).RequireAuthorization(M);
        g.MapPut("/settings", async (SaveAiSettingsRequest r, IntelSettingsService s, CancellationToken ct) => (await s.SaveAsync(r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/settings/test", async (IntelSettingsService s, CancellationToken ct) => Results.Ok(await s.TestAsync(ct))).RequireAuthorization(M);
        g.MapGet("/status", async (IntelContext c, CancellationToken ct) =>
        {
            var s = await IntelContext.SettingsAsync(c.Db, c.CompanyId, ct);
            return Results.Ok(new { aiReady = IntelContext.Ai(s, c.Secrets) is not null, provider = s.Provider });
        }).RequireAuthorization(V);

        g.MapGet("/briefs", async (Guid? branchId, IntelContext c, CancellationToken ct) =>
        {
            var b = await c.BranchAsync(branchId, ct);
            return Results.Ok((await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
                c.Db.Briefs.Where(x => x.CompanyId == c.CompanyId && x.BranchId == b).OrderByDescending(x => x.Date).Take(14), ct)).Select(BriefService.Dto));
        }).RequireAuthorization(V);
        g.MapPost("/run", async (Guid? branchId, IntelContext c, IServiceProvider sp, CancellationToken ct) =>
        {
            var b = await c.BranchAsync(branchId, ct);
            var s = await IntelContext.SettingsAsync(c.Db, c.CompanyId, ct);
            return Results.Ok(await new MorningRun(sp).RunAsync(c.CompanyId, b, c.Today, true, ct));
        }).RequireAuthorization(M);

        g.MapPost("/ask", async (AskRequest r, AssistantService s, CancellationToken ct) => Results.Ok(await s.AskAsync(r, ct))).RequireAuthorization(V);
        g.MapGet("/ask/history", async (AssistantService s, CancellationToken ct) => Results.Ok(await s.HistoryAsync(ct))).RequireAuthorization(V);

        g.MapGet("/forecast/demand", async (Guid? branchId, ForecastService s, CancellationToken ct) => Results.Ok(await s.DemandAsync(branchId, ct))).RequireAuthorization(V);
        g.MapGet("/forecast/occupancy", async (Guid? branchId, ForecastService s, CancellationToken ct) => Results.Ok(await s.OccupancyAsync(branchId, ct))).RequireAuthorization(V);
        g.MapGet("/forecast/purchasing", async (Guid? branchId, ForecastService s, CancellationToken ct) => Results.Ok(await s.PurchasingAsync(branchId, ct))).RequireAuthorization(V);

        g.MapGet("/pricing", async (Guid? branchId, bool? decided, IntelContext c, PricingService s, CancellationToken ct) =>
            Results.Ok(await s.ListAsync(c.CompanyId, await c.BranchAsync(branchId, ct), decided != true, ct))).RequireAuthorization(V);
        g.MapPost("/pricing/refresh", async (Guid? branchId, IntelContext c, PricingService s, CancellationToken ct) =>
            Results.Ok(new { added = await s.RefreshAsync(c.CompanyId, await c.BranchAsync(branchId, ct), c.Today, ct) })).RequireAuthorization(R);
        g.MapPost("/pricing/{id:guid}/apply", async (Guid id, ApplyPriceRequest? r, IntelContext c, PricingService s, CancellationToken ct) =>
            (await s.DecideAsync(c.CompanyId, id, true, r?.Rate, await c.NameAsync(ct), ct)).ToHttp()).RequireAuthorization(R);
        g.MapPost("/pricing/{id:guid}/dismiss", async (Guid id, IntelContext c, PricingService s, CancellationToken ct) =>
            (await s.DecideAsync(c.CompanyId, id, false, null, await c.NameAsync(ct), ct)).ToHttp()).RequireAuthorization(R);

        g.MapGet("/flags", async (Guid? branchId, bool? all, IntelContext c, FraudService s, CancellationToken ct) =>
            Results.Ok(await s.ListAsync(c.CompanyId, await c.BranchAsync(branchId, ct), all != true, ct))).RequireAuthorization(F);
        g.MapPost("/flags/scan", async (DateOnly? date, Guid? branchId, IntelContext c, FraudService s, CancellationToken ct) =>
        {
            var d = date ?? c.Today.AddDays(-1);
            if (d > c.Today || d < c.Today.AddDays(-92)) return Results.Problem("Choose a day within the last three months.", statusCode: 400);
            return Results.Ok(new { added = await s.ScanAsync(c.CompanyId, await c.BranchAsync(branchId, ct), d, ct) });
        }).RequireAuthorization(F);
        g.MapPost("/flags/{id:guid}/review", async (Guid id, ReviewFlagRequest r, IntelContext c, FraudService s, CancellationToken ct) =>
            (await s.ReviewAsync(c.CompanyId, id, r, await c.NameAsync(ct), ct)).ToHttp()).RequireAuthorization(F);

        g.MapGet("/scans", async (ScanService s, CancellationToken ct) => Results.Ok(await s.ListAsync(ct))).RequireAuthorization(X);
        g.MapGet("/scans/options", async (IPayablesGateway p, CancellationToken ct) => Results.Ok(new
        {
            suppliers = (await p.SuppliersAsync(ct)).Where(s => s.IsActive).Select(s => new { s.Id, s.Code, s.Name }),
            accounts = (await p.AccountsAsync(ct)).Where(a => a.Type is "Expense" or "Asset" && a.SubType is not ("Cash" or "Bank" or "MobileMoney" or "PettyCash" or "Receivable")).Select(a => new { a.Id, a.Code, a.Name, a.Type })
        })).RequireAuthorization(X);
        g.MapPost("/scans", async (ScanUpload r, Guid? branchId, ScanService s, CancellationToken ct) => (await s.UploadAsync(r, branchId, ct)).ToHttp())
            .RequireAuthorization(X).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(12 * 1024 * 1024));
        g.MapGet("/scans/{id:guid}", async (Guid id, ScanService s, CancellationToken ct) => await s.GetAsync(id, ct) is { } d ? Results.Ok(d) : Results.NotFound()).RequireAuthorization(X);
        g.MapGet("/scans/{id:guid}/file", async (Guid id, HttpContext http, ScanService s, CancellationToken ct) =>
        {
            if (await s.FileAsync(id, ct) is not { } f) return Results.NotFound();
            http.Response.Headers["X-Content-Type-Options"] = "nosniff";
            http.Response.Headers.ContentSecurityPolicy = "default-src 'none'; img-src 'self' data:; style-src 'unsafe-inline'; sandbox";
            return Results.File(f.Bytes, f.Type);
        }).RequireAuthorization(X);
        g.MapPost("/scans/{id:guid}/bill", async (Guid id, ScanBillRequest r, ScanService s, CancellationToken ct) => (await s.BillAsync(id, r, ct)).ToHttp()).RequireAuthorization(X);
        g.MapPost("/scans/{id:guid}/discard", async (Guid id, ScanService s, CancellationToken ct) => (await s.DiscardAsync(id, ct)).ToHttp()).RequireAuthorization(X);
    }
}

public sealed record ApplyPriceRequest(decimal? Rate);
