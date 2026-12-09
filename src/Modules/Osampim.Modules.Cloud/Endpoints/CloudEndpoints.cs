using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Osampim.Modules.Cloud.Dtos;
using Osampim.Modules.Cloud.Services;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Cloud.Endpoints;

public static class CloudEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        // Property servers reporting to the hub: no user, the site key is the credential.
        var i = app.MapGroup("/api/cloud/ingest").AllowAnonymous().WithTags("Cloud").RequireRateLimiting("cloud");
        i.MapPost("/hello", async (HttpContext http, HubService s, CancellationToken ct) =>
            await Site(http, s, ct) is { } site ? Results.Ok(await s.HelloAsync(site, ct)) : Unauthorized());
        i.MapPost("/heartbeat", async (HeartbeatRequest r, HttpContext http, HubService s, CancellationToken ct) =>
            await Site(http, s, ct) is { } site ? (await s.HeartbeatAsync(site, r, ct)).ToHttp() : Unauthorized());
        i.MapPost("/snapshots", async (SnapshotBatch r, HttpContext http, HubService s, CancellationToken ct) =>
            await Site(http, s, ct) is { } site ? (await s.SnapshotsAsync(site, r, ct)).ToHttp() : Unauthorized());

        // Owners on the hub.
        var g = app.MapGroup("/api/cloud").RequireAuthorization().WithTags("Cloud");
        g.MapGet("/overview", async (DateOnly? date, HubService s, CancellationToken ct) => (await s.OverviewAsync(date, ct)).ToHttp()).RequireAuthorization(Permissions.CloudView);
        g.MapGet("/sites/{id:guid}", async (Guid id, DateOnly? from, DateOnly? to, HubService s, CancellationToken ct) => (await s.SiteAsync(id, from, to, ct)).ToHttp())
            .RequireAuthorization(Permissions.CloudView);
        g.MapGet("/alerts", async (bool? open, Guid? siteId, HubService s, CancellationToken ct) => (await s.AlertsAsync(open ?? true, siteId, ct)).ToHttp()).RequireAuthorization(Permissions.CloudView);
        g.MapPost("/alerts/{id:guid}/ack", async (Guid id, HubService s, CancellationToken ct) => (await s.AcknowledgeAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.CloudView);
        g.MapGet("/sites", async (HubService s, CancellationToken ct) => (await s.SitesAsync(ct)).ToHttp()).RequireAuthorization(Permissions.CloudManage);
        g.MapPost("/sites", async (SaveSiteRequest r, HubService s, CancellationToken ct) => (await s.AddSiteAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.CloudManage);
        g.MapPut("/sites/{id:guid}", async (Guid id, SaveSiteRequest r, HubService s, CancellationToken ct) => (await s.RenameAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.CloudManage);
        g.MapPost("/sites/{id:guid}/key", async (Guid id, HubService s, CancellationToken ct) => (await s.NewKeyAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.CloudManage);
        g.MapPost("/sites/{id:guid}/revoke", async (Guid id, HubService s, CancellationToken ct) => (await s.RevokeAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.CloudManage);

        // Sprint 5.1: every branch on this server side by side.
        app.MapGet("/api/reports/group", async (DateOnly? from, DateOnly? to, string? format, GroupReportService s, CancellationToken ct) =>
        {
            var r = await s.ReportAsync(from, to, ct);
            if (!r.IsSuccess) return r.ToHttp();
            return format == "csv" ? Results.File(System.Text.Encoding.UTF8.GetBytes(GroupReportService.Csv(r.Value)), "text/csv", $"group-{r.Value.From:yyyyMMdd}-{r.Value.To:yyyyMMdd}.csv")
                : Results.Ok(r.Value);
        }).RequireAuthorization(Permissions.ReportsView).WithTags("Reports");

        // This property's link to its hub.
        g.MapGet("/link", async (LinkService s, CancellationToken ct) => Results.Ok(await s.GetAsync(ct))).RequireAuthorization(Permissions.CloudManage);
        g.MapPut("/link", async (LinkRequest r, LinkService s, CancellationToken ct) => (await s.LinkAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.CloudManage);
        g.MapDelete("/link", async (LinkService s, CancellationToken ct) => (await s.UnlinkAsync(ct)).ToHttp()).RequireAuthorization(Permissions.CloudManage);
        g.MapPost("/link/push", async (LinkService s, CancellationToken ct) => (await s.PushNowAsync(ct)).ToHttp()).RequireAuthorization(Permissions.CloudManage);
    }

    private static async Task<Osampim.Modules.Cloud.Domain.CloudSite?> Site(HttpContext http, HubService s, CancellationToken ct) =>
        await s.AuthenticateAsync(http.Request.Headers.Authorization.ToString(), http.Connection.RemoteIpAddress?.ToString(), ct);

    private static IResult Unauthorized() => Results.Problem("The site key was not accepted. Get the current key from the hub (Cloud → Properties).", statusCode: 401);
}
