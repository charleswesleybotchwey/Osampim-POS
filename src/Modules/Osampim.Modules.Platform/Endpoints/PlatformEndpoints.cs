using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Osampim.Modules.Catalogue.Contracts;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Platform.Services;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Platform.Endpoints;

public static class PlatformEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        // Branding: read by the app before sign-in and by guests' pages.
        app.MapGet("/api/branding", async (BrandingService s, CancellationToken ct) => Results.Ok(await s.GetAsync(ct))).AllowAnonymous().WithTags("Platform");
        app.MapGet("/api/branding/logo", async (HttpContext http, BrandingService s, CancellationToken ct) =>
        {
            if (await s.LogoAsync(ct) is not { } logo) return Results.NotFound();
            http.Response.Headers.CacheControl = "public, max-age=86400";
            http.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(logo.Bytes, logo.Type);
        }).AllowAnonymous().WithTags("Platform");

        var g = app.MapGroup("/api/platform").RequireAuthorization().WithTags("Platform");
        g.MapGet("/licence", async (LicenceAdmin s, CancellationToken ct) => Results.Ok(await s.GetAsync(ct)));
        g.MapPut("/licence", async (InstallLicenceRequest r, LicenceAdmin s, CancellationToken ct) => (await s.InstallAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.LicenceManage);
        g.MapPut("/branding", async (SaveBrandingRequest r, BrandingService s, CancellationToken ct) => (await s.SaveAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.BrandingManage);

        g.MapGet("/api-keys", async (ApiKeyService s, CancellationToken ct) => Results.Ok(await s.ListAsync(ct))).RequireAuthorization(Permissions.ApiManage);
        g.MapPost("/api-keys", async (CreateApiKeyRequest r, ApiKeyService s, CancellationToken ct) => (await s.CreateAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.ApiManage);
        g.MapPost("/api-keys/{id:guid}/revoke", async (Guid id, ApiKeyService s, CancellationToken ct) => (await s.RevokeAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.ApiManage);
        g.MapGet("/webhooks", async (WebhookService s, CancellationToken ct) => Results.Ok(await s.ListAsync(ct))).RequireAuthorization(Permissions.ApiManage);
        g.MapPost("/webhooks", async (SaveWebhookRequest r, WebhookService s, CancellationToken ct) => (await s.CreateAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.ApiManage);
        g.MapPut("/webhooks/{id:guid}", async (Guid id, SaveWebhookRequest r, WebhookService s, CancellationToken ct) => (await s.UpdateAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.ApiManage);
        g.MapDelete("/webhooks/{id:guid}", async (Guid id, WebhookService s, CancellationToken ct) => (await s.DeleteAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.ApiManage);
        g.MapGet("/webhooks/{id:guid}/deliveries", async (Guid id, WebhookService s, CancellationToken ct) => (await s.DeliveriesAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.ApiManage);
        g.MapPost("/webhooks/{id:guid}/test", async (Guid id, WebhookService s, CancellationToken ct) => (await s.TestAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.ApiManage);
        g.MapPost("/webhooks/deliveries/{id:guid}/retry", async (Guid id, WebhookService s, CancellationToken ct) => (await s.RetryAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.ApiManage);
        g.MapPost("/webhooks/run", async (WebhookService s, CancellationToken ct) => Results.Ok(new { sent = await s.SendDueAsync(ct) })).RequireAuthorization(Permissions.ApiManage);

        MapPublicApi(app);
    }

    /// <summary>
    /// The public API, version 1: for booking engines, websites, accounting and BI tools. Key in "Authorization: Bearer osp_…" (or X-Api-Key),
    /// each endpoint needing a scope; JSON in camelCase; rate limit per key (RateLimits:Api, 300/min).
    /// </summary>
    private static void MapPublicApi(IEndpointRouteBuilder app)
    {
        var v1 = app.MapGroup("/api/v1").AllowAnonymous().WithTags("Public API v1").RequireRateLimiting("api");
        v1.MapGet("/me", (HttpContext http) => Caller(http) is { } c ? Results.Ok(new { c.Name, c.Scopes, c.CompanyId, c.BranchId }) : Results.Unauthorized()).AddEndpointFilter(Need(null));
        v1.MapGet("/outlets", async (HttpContext http, IBranchDirectory branches, CancellationToken ct) =>
            Results.Ok((await branches.ListOutletsAsync(await BranchAsync(http, branches, ct), ct)).Where(o => o.IsActive).Select(o => new { id = o.OutletId, o.Code, o.Name, o.Type })))
            .AddEndpointFilter(Need("catalogue.read"));
        v1.MapGet("/outlets/{id:guid}/menu", async (Guid id, HttpContext http, IBranchDirectory branches, IMenuReader menu, IClock clock, CancellationToken ct) =>
        {
            var c = Caller(http)!;
            var outlet = (await branches.ListOutletsAsync(await BranchAsync(http, branches, ct), ct)).FirstOrDefault(o => o.OutletId == id && o.IsActive);
            return outlet is null ? Results.NotFound() : Results.Ok(await menu.MenuAsync(c.CompanyId, id, false, clock.UtcNow, ct));
        }).AddEndpointFilter(Need("catalogue.read"));
        v1.MapGet("/room-types", async (HttpContext http, IOnlineReservations online, CancellationToken ct) =>
        {
            var c = Caller(http)!;
            return Results.Ok(new { roomTypes = await online.RoomTypesAsync(c.CompanyId, ct), ratePlans = await online.RatePlansAsync(c.CompanyId, ct) });
        }).AddEndpointFilter(Need("rooms.read"));
        v1.MapGet("/availability", async (DateOnly arrival, DateOnly departure, int? adults, int? children, HttpContext http, IBranchDirectory branches, IOnlineReservations online, CancellationToken ct) =>
            (await online.SearchAsync(Caller(http)!.CompanyId, await BranchAsync(http, branches, ct), new OnlineSearch(arrival, departure, adults ?? 2, children ?? 0), ct)).ToHttp())
            .AddEndpointFilter(Need("rooms.read"));
        v1.MapPost("/reservations", async (OnlineBookingRequest r, HttpContext http, IBranchDirectory branches, IOnlineReservations online, CancellationToken ct) =>
            (await online.BookAsync(Caller(http)!.CompanyId, await BranchAsync(http, branches, ct), r, ct)).ToHttp())
            .AddEndpointFilter(Need("reservations.write"));
        v1.MapGet("/reservations/{id:guid}", async (Guid id, HttpContext http, IOnlineReservations online, CancellationToken ct) =>
            await online.ViewAsync(Caller(http)!.CompanyId, id, ct) is { } v ? Results.Ok(v) : Results.NotFound()).AddEndpointFilter(Need("reservations.read"));
        v1.MapGet("/members/{code}", async (string code, HttpContext http, IServiceProvider sp, CancellationToken ct) =>
            sp.GetService(typeof(IMemberLookup)) is IMemberLookup lookup && await lookup.FindAsync(Caller(http)!.CompanyId, code, ct) is { } m ? Results.Ok(m) : Results.NotFound())
            .AddEndpointFilter(Need("memberships.read"));
        v1.MapGet("/reports/daily", async (DateOnly from, DateOnly to, HttpContext http, IBranchDirectory branches, SiteMetricsCollector collector, IClock clock, CancellationToken ct) =>
        {
            if (to < from || to.DayNumber - from.DayNumber > 30) return Results.Problem("Ask for 1 to 31 days.", statusCode: 400);
            var c = Caller(http)!;
            var branch = await BranchAsync(http, branches, ct);
            var days = new List<object>();
            for (var d = from; d <= to; d = d.AddDays(1))
            {
                var m = await collector.CollectAsync(c.CompanyId, branch, d, clock.TimeZone, clock.UtcNow, ct);
                days.Add(new { date = d, metrics = m.Metrics.Where(kv => !kv.Key.StartsWith("now.", StringComparison.Ordinal)).ToDictionary(kv => kv.Key, kv => kv.Value), breakdowns = m.Breakdowns });
            }
            return Results.Ok(new { branchId = branch, days });
        }).AddEndpointFilter(Need("reports.read"));
    }

    internal static ApiCaller? Caller(HttpContext http) => http.Items["api-caller"] as ApiCaller;

    private static async Task<Guid> BranchAsync(HttpContext http, IBranchDirectory branches, CancellationToken ct) =>
        Caller(http)!.BranchId ?? (await branches.GetDefaultAsync(ct))?.BranchId ?? throw new InvalidOperationException("No branch is set up.");

    /// <summary>Checks the key and its scope before the endpoint runs.</summary>
    private static Func<EndpointFilterInvocationContext, EndpointFilterDelegate, ValueTask<object?>> Need(string? scope) => async (ctx, next) =>
    {
        var http = ctx.HttpContext;
        var header = http.Request.Headers.Authorization.ToString();
        var key = header.StartsWith("Bearer ", StringComparison.Ordinal) ? header[7..].Trim() : http.Request.Headers["X-Api-Key"].ToString().Trim();
        var keys = http.RequestServices.GetService(typeof(ApiKeyService)) as ApiKeyService;
        var caller = keys is null ? null : await keys.AuthenticateAsync(key, http.RequestAborted);
        if (caller is null) return Results.Problem("Send a current API key: Authorization: Bearer osp_…", statusCode: 401);
        if (scope is not null && !caller.Scopes.Contains(scope)) return Results.Problem($"This key may not do that (needs {scope}).", statusCode: 403);
        http.Items["api-caller"] = caller;
        return await next(ctx);
    };
}
