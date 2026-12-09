using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Osampim.Infrastructure.Onboarding;
using Osampim.Modules.Organisation.Domain;
using Osampim.Modules.Organisation.Persistence;
using Osampim.Modules.Organisation.Services;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Security;

namespace Osampim.Modules.Organisation.Endpoints;

public sealed record JoinAskRequest(string DeviceName, string? Platform, string DeviceKey);
public sealed record JoinCheckRequest(string DeviceKey);
public sealed record JoinApproveRequest(Guid OutletId, Guid? TerminalId, string? Name, string? Code);
public sealed record JoinRequestDto(Guid Id, string Code, string DeviceName, string Platform, string? IpAddress, DateTimeOffset RequestedAt);

/// <summary>
/// Sprint 5.4 — a till or phone asks to join and a manager approves it, instead of typing a device key. The device makes its own key and
/// sends it with the request; approving puts that key's hash on a new (or an existing) terminal, after which the device signs in with it.
/// </summary>
public static partial class JoinEndpoints
{
    [GeneratedRegex("^[A-Za-z0-9]{24,128}$")] private static partial Regex KeyPattern();
    [GeneratedRegex("^T(\\d{1,4})$")] private static partial Regex TerminalCode();

    public static void Map(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/terminals").WithTags("Organisation");

        // The device asks. Anyone on the network may ask; nothing happens until a manager approves.
        g.MapPost("/join", async (JoinAskRequest req, JoinRequestStore store, OrganisationDbContext db, IInbox inbox, IClock clock, HttpContext http, CancellationToken ct) =>
        {
            if (req.DeviceKey is null || !KeyPattern().IsMatch(req.DeviceKey)) return Results.Problem("The device key is not valid.", statusCode: 400);
            var ip = http.Connection.RemoteIpAddress is { } a ? (a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a).ToString() : null;
            var now = clock.UtcNow;
            var (r, error) = store.Create(req.DeviceName, req.Platform ?? "", ip, TerminalDirectory.HashKey(req.DeviceKey), now);
            if (r is null) return Results.Problem(error, statusCode: 400);
            if (r.RequestedAt == now && await db.Companies.AsNoTracking().OrderBy(x => x.Id).Select(c => (Guid?)c.Id).FirstOrDefaultAsync(ct) is { } companyId)
                await inbox.SendToPermissionAsync(companyId, null, Permissions.TerminalsManage,
                    new InboxItem($"A device wants to join: {r.DeviceName}", $"Code {r.Code}{(ip is null ? "" : $", from {ip}")}. Approve or decline it under Settings → Terminals.", "/settings/terminals", "warning", "devices"), ct);
            return Results.Ok(new { id = r.Id, code = r.Code, waitSeconds = (int)JoinRequestStore.PendingFor.TotalSeconds });
        }).AllowAnonymous().RequireRateLimiting("join");

        // The device checks whether it was let in (with its own key, so nobody else can read its request).
        g.MapPost("/join/{id:guid}/status", async (Guid id, JoinCheckRequest req, JoinRequestStore store, OrganisationDbContext db, IClock clock, CancellationToken ct) =>
        {
            if (req.DeviceKey is null || !KeyPattern().IsMatch(req.DeviceKey)) return Results.NotFound();
            var r = store.Find(id, TerminalDirectory.HashKey(req.DeviceKey), clock.UtcNow);
            if (r is null) return Results.Ok(new { status = "expired" });
            return Results.Ok(new { status = r.Status.ToString().ToLowerInvariant(), terminal = r.TerminalLabel });
        }).AllowAnonymous().RequireRateLimiting("public");

        g.MapGet("/join-requests", (JoinRequestStore store, IClock clock) =>
            Results.Ok(store.Pending(clock.UtcNow).Select(r => new JoinRequestDto(r.Id, r.Code, r.DeviceName, r.Platform, r.IpAddress, r.RequestedAt))))
            .RequireAuthorization(Permissions.TerminalsManage);

        g.MapPost("/join-requests/{id:guid}/approve", async (Guid id, JoinApproveRequest req, JoinRequestStore store, OrganisationDbContext db, ILicenceGuard licence, ICurrentUser user, IClock clock, CancellationToken ct) =>
        {
            var pending = store.Pending(clock.UtcNow).FirstOrDefault(x => x.Id == id);
            if (pending is null) return Results.Problem("That request is no longer waiting (it was answered or it expired). Ask the device to try again.", statusCode: 404);

            Terminal t;
            if (req.TerminalId is { } existingId)
            {
                // Replaces the device behind an existing till (a new PC at the bar keeps the bar's till number and history).
                var existing = await db.Terminals.Include(x => x.Outlet).FirstOrDefaultAsync(x => x.Id == existingId, ct);
                if (existing is null) return Results.Problem("Terminal not found.", statusCode: 404);
                if (!existing.IsActive && await licence.CanAddAsync("terminals", await db.Terminals.CountAsync(x => x.IsActive, ct), ct) is { } full) return Results.Problem(full, statusCode: 402, title: "Licence limit");
                existing.DeviceKeyHash = pending.KeyHash; existing.IsActive = true;
                t = existing;
            }
            else
            {
                if (await licence.CanAddAsync("terminals", await db.Terminals.CountAsync(x => x.IsActive, ct), ct) is { } full) return Results.Problem(full, statusCode: 402, title: "Licence limit");
                var outlet = await db.Outlets.FirstOrDefaultAsync(o => o.Id == req.OutletId, ct);
                if (outlet is null) return Results.Problem("Choose the outlet this device works in.", statusCode: 400);
                var codes = await db.Terminals.Where(x => x.BranchId == outlet.BranchId).Select(x => x.Code).ToListAsync(ct);
                var code = string.IsNullOrWhiteSpace(req.Code) ? NextCode(codes) : req.Code.Trim().ToUpperInvariant();
                if (code.Length > 16) return Results.Problem("The till number can be at most 16 characters.", statusCode: 400);
                if (codes.Contains(code)) return Results.Problem($"Till number {code} is already used in this branch.", statusCode: 409);
                t = new Terminal
                {
                    BranchId = outlet.BranchId, OutletId = outlet.Id, Outlet = outlet, Code = code,
                    Name = string.IsNullOrWhiteSpace(req.Name) ? pending.DeviceName : req.Name.Trim()[..Math.Min(req.Name.Trim().Length, 60)],
                    DeviceKeyHash = pending.KeyHash, Platform = string.IsNullOrEmpty(pending.Platform) ? null : pending.Platform
                };
                db.Terminals.Add(t);
            }
            if (store.Decide(id, true, user.Username, $"{t.Code} · {t.Name}", clock.UtcNow) is null) return Results.Problem("That request was just answered by someone else.", statusCode: 409);
            try { await db.SaveChangesAsync(ct); }
            catch { store.Reopen(id); throw; }
            return Results.Ok(OrganisationEndpoints.ToDto(t));
        }).RequireAuthorization(Permissions.TerminalsManage);

        g.MapPost("/join-requests/{id:guid}/decline", (Guid id, JoinRequestStore store, ICurrentUser user, IClock clock) =>
            store.Decide(id, false, user.Username, null, clock.UtcNow) is null ? Results.Problem("That request is no longer waiting.", statusCode: 404) : Results.NoContent())
            .RequireAuthorization(Permissions.TerminalsManage);
    }

    /// <summary>The next free till number: T01, T02 … (after the highest T-number in the branch).</summary>
    public static string NextCode(IEnumerable<string> codes)
    {
        var used = codes.Select(c => TerminalCode().Match(c)).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value)).DefaultIfEmpty(0).Max();
        return $"T{used + 1:00}";
    }
}
