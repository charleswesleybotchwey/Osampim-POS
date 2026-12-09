using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Osampim.Modules.Devices.Services;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Devices.Endpoints;

public static class DevicesEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        MapClockProtocol(app);
        const string M = Permissions.DevicesManage, K = Permissions.KeysIssue;
        var g = app.MapGroup("/api/devices").RequireAuthorization().WithTags("Devices");

        g.MapGet("/clocks", async (ClockService s, CancellationToken ct) => Results.Ok(await s.ListAsync(ct))).RequireAuthorization(M);
        g.MapPut("/clocks/{id:guid}", async (Guid id, SaveClockRequest r, ClockService s, CancellationToken ct) => (await s.SaveAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/clocks/{id:guid}/accept", async (Guid id, ClockService s, CancellationToken ct) => (await s.SetStatusAsync(id, true, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/clocks/{id:guid}/disable", async (Guid id, ClockService s, CancellationToken ct) => (await s.SetStatusAsync(id, false, ct)).ToHttp()).RequireAuthorization(M);
        g.MapDelete("/clocks/{id:guid}", async (Guid id, ClockService s, CancellationToken ct) => (await s.DeleteAsync(id, ct)).ToHttp()).RequireAuthorization(M);
        g.MapGet("/clocks/{id:guid}/commands", async (Guid id, ClockService s, CancellationToken ct) => Results.Ok(await s.CommandsAsync(id, ct))).RequireAuthorization(M);
        g.MapGet("/staff", async (ClockService s, CancellationToken ct) => Results.Ok(await s.StaffAsync(ct))).RequireAuthorization(M);
        g.MapPut("/staff/{number}/pin", async (string number, SetPinRequest r, ClockService s, CancellationToken ct) => (await s.SetPinAsync(number, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/staff/sync", async (ClockService s, CancellationToken ct) => Results.Ok(await s.SyncAsync(ct))).RequireAuthorization(M);
        g.MapGet("/punches", async (DateOnly? day, ClockService s, CancellationToken ct) => Results.Ok(await s.PunchesAsync(day, ct))).RequireAuthorization(M);

        g.MapGet("/keys/in-house", async (Guid? branchId, KeyService s, CancellationToken ct) => Results.Ok(await s.InHouseAsync(branchId, ct))).RequireAuthorization(K);
        g.MapGet("/keys/stay/{stayId:guid}", async (Guid stayId, KeyService s, CancellationToken ct) => (await s.StayAsync(stayId, ct)).ToHttp()).RequireAuthorization(K);
        g.MapPost("/keys/stay/{stayId:guid}", async (Guid stayId, IssueKeysRequest r, KeyService s, CancellationToken ct) => (await s.IssueAsync(stayId, r, ct)).ToHttp()).RequireAuthorization(K);
        g.MapPost("/keys/{id:guid}/close", async (Guid id, CloseKeyRequest r, KeyService s, CancellationToken ct) => (await s.CloseAsync(id, r, ct)).ToHttp()).RequireAuthorization(K);
        g.MapGet("/keys", async (DateOnly? from, DateOnly? to, string? status, Guid? branchId, KeyService s, CancellationToken ct) =>
            Results.Ok(await s.LogAsync(from, to, status, branchId, ct))).RequireAuthorization(K);
    }

    /// <summary>The ZKTeco push protocol. Clocks cannot log in: they are known by serial number and must be accepted under Settings → Devices first.</summary>
    private static void MapClockProtocol(IEndpointRouteBuilder app)
    {
        var p = app.MapGroup("/iclock").AllowAnonymous().RequireRateLimiting("clocks").ExcludeFromDescription();
        static string? Ip(HttpContext h) => h.Connection.RemoteIpAddress is { } a ? (a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a).ToString() : null;
        static IResult Send(ClockProtocol.Reply r) => Results.Text(r.Body, "text/plain", System.Text.Encoding.UTF8, r.Status);
        static async Task<string?> BodyAsync(HttpRequest req, CancellationToken ct)
        {
            if (req.ContentLength > 1_000_000) return null;
            using var reader = new StreamReader(req.Body);
            var buffer = new char[1_000_001];
            var read = 0;
            int n;
            while (read < buffer.Length && (n = await reader.ReadAsync(buffer.AsMemory(read), ct)) > 0) read += n;
            return read > 1_000_000 ? null : new string(buffer, 0, read);
        }

        foreach (var path in new[] { "/cdata", "/cdata.aspx" })
        {
            p.MapGet(path, async (HttpContext h, ClockProtocol s, CancellationToken ct) => Send(await s.HandshakeAsync(h.Request.Query["SN"], Ip(h), ct)));
            p.MapPost(path, async (HttpContext h, ClockProtocol s, CancellationToken ct) =>
            {
                var body = await BodyAsync(h.Request, ct);
                if (body is null) return Results.StatusCode(413);
                return Send(await s.UploadAsync(h.Request.Query["SN"], Ip(h), h.Request.Query["table"], h.Request.Query["Stamp"], body, ct));
            });
        }
        foreach (var path in new[] { "/getrequest", "/getrequest.aspx" })
            p.MapGet(path, async (HttpContext h, ClockProtocol s, CancellationToken ct) => Send(await s.CommandsAsync(h.Request.Query["SN"], Ip(h), ct)));
        foreach (var path in new[] { "/devicecmd", "/devicecmd.aspx" })
            p.MapPost(path, async (HttpContext h, ClockProtocol s, CancellationToken ct) =>
            {
                var body = await BodyAsync(h.Request, ct);
                if (body is null) return Results.StatusCode(413);
                return Send(await s.ResultsAsync(h.Request.Query["SN"], Ip(h), body, ct));
            });
    }
}
