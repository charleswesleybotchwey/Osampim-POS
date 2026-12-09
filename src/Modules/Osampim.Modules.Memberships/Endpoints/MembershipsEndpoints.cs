using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Osampim.Modules.Memberships.Domain;
using Osampim.Modules.Memberships.Services;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Memberships.Endpoints;

public static class MembershipsEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        const string V = Permissions.MembershipsView, M = Permissions.MembershipsManage;
        var g = app.MapGroup("/api/memberships").RequireAuthorization().WithTags("Memberships");
        g.MapGet("/summary", async (MembershipService s, CancellationToken ct) => Results.Ok(await s.SummaryAsync(ct))).RequireAuthorization(V);
        g.MapGet("/plans", async (MembershipService s, CancellationToken ct) => Results.Ok(await s.PlansAsync(ct))).RequireAuthorization(V);
        g.MapPost("/plans", async (SavePlanRequest r, MembershipService s, CancellationToken ct) => (await s.SavePlanAsync(null, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPut("/plans/{id:guid}", async (Guid id, SavePlanRequest r, MembershipService s, CancellationToken ct) => (await s.SavePlanAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapGet("/accounts", async (MembershipService s, CancellationToken ct) => Results.Ok(await s.MoneyAccountsAsync(ct))).RequireAuthorization(V);

        g.MapGet("/members", async (string? search, MemberStatus? status, Guid? planId, MembershipService s, CancellationToken ct) =>
            Results.Ok(await s.ListAsync(search, status, planId, ct))).RequireAuthorization(V);
        g.MapGet("/members/{id:guid}", async (Guid id, MembershipService s, CancellationToken ct) => await s.GetAsync(id, ct) is { } m ? Results.Ok(m) : Results.NotFound()).RequireAuthorization(V);
        g.MapPost("/members", async (JoinRequest r, MembershipService s, CancellationToken ct) => (await s.JoinAsync(r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPut("/members/{id:guid}", async (Guid id, UpdateMemberRequest r, MembershipService s, CancellationToken ct) => (await s.UpdateAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/members/{id:guid}/cancel", async (Guid id, CancelMemberRequest r, MembershipService s, CancellationToken ct) => (await s.CancelAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/members/{id:guid}/renew", async (Guid id, MembershipService s, CancellationToken ct) => (await s.RenewAsync(id, ct)).ToHttp()).RequireAuthorization(M);

        g.MapPost("/invoices/{id:guid}/void", async (Guid id, MembershipService s, CancellationToken ct) => (await s.VoidInvoiceAsync(id, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/payments", async (PayRequest r, MembershipService s, CancellationToken ct) => (await s.PayAsync(r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/invoices/{id:guid}/charge", async (Guid id, ChargeRequest r, MembershipService s, CancellationToken ct) => (await s.ChargeAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapGet("/invoices/{id:guid}/charges", async (Guid id, MembershipService s, CancellationToken ct) => Results.Ok(await s.ChargesAsync(id, ct))).RequireAuthorization(V);
        g.MapPost("/invoices/{id:guid}/charges/{chargeId:guid}/check", async (Guid id, Guid chargeId, MembershipService s, CancellationToken ct) =>
            (await s.CheckChargeAsync(id, chargeId, ct)).ToHttp()).RequireAuthorization(M);

        g.MapPost("/check-in", async (CheckInRequest r, MembershipService s, CancellationToken ct) => (await s.CheckInAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.MembershipsCheckIn);
        // Sprint 5.5: facilities, the facility desk and day passes.
        static bool AtDesk(ICurrentUser u) => u.Has(Permissions.MembershipsCheckIn) || u.Has(Permissions.MembershipsDayPass) || u.Has(Permissions.MembershipsView);
        g.MapGet("/facilities", async (FacilityService s, CancellationToken ct) => Results.Ok(await s.ListAsync(false, ct))).RequireAuthorization(V);
        g.MapPost("/facilities", async (SaveFacilityRequest r, FacilityService s, CancellationToken ct) => (await s.SaveAsync(null, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPut("/facilities/{id:guid}", async (Guid id, SaveFacilityRequest r, FacilityService s, CancellationToken ct) => (await s.SaveAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapGet("/facilities/staff-options", async (FacilityService s, CancellationToken ct) => Results.Ok(await s.StaffOptionsAsync(ct))).RequireAuthorization(M);
        g.MapGet("/desk", async (FacilityService s, ICurrentUser u, CancellationToken ct) => AtDesk(u) ? Results.Ok(await s.DeskAsync(ct)) : Results.Forbid());
        g.MapGet("/day-passes", async (DateOnly? on, FacilityService s, ICurrentUser u, CancellationToken ct) => AtDesk(u) ? Results.Ok(await s.PassesAsync(on, ct)) : Results.Forbid());
        g.MapPost("/day-passes", async (SellDayPassRequest r, FacilityService s, CancellationToken ct) => (await s.SellAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.MembershipsDayPass);
        g.MapPost("/day-passes/{id:guid}/void", async (Guid id, VoidDayPassRequest r, FacilityService s, CancellationToken ct) => (await s.VoidAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/run", async (MembershipUpkeep u, Osampim.Shared.Abstractions.ICurrentUser user, CancellationToken ct) => Results.Ok(await u.RunAsync(user.CompanyId, ct))).RequireAuthorization(M);
    }
}
