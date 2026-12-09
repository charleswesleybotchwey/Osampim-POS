using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Modules.Crm.Contracts;
using Osampim.Modules.Crm.Domain;
using Osampim.Modules.Crm.Services;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Crm.Endpoints;

public static class CrmEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/crm").WithTags("CRM");
        string V = Permissions.CrmView, M = Permissions.CrmManage, L = Permissions.LoyaltyManage, C = Permissions.CampaignsSend;

        // Guests (one profile across departments)
        g.MapGet("/guests", async (string? search, Guid? tierId, bool? members, string? sort, int? take, ProfileService s, CancellationToken ct) =>
            Results.Ok(await s.SearchAsync(new GuestListQuery(search, tierId, members, sort, take ?? 100), ct))).RequireAuthorization(V);
        g.MapGet("/guests/card", async (Guid? guestId, string? member, ProfileService s, CancellationToken ct) => (await s.CardAsync(guestId, member, ct)).ToHttp()).RequireAuthorization(V);
        g.MapGet("/guests/{id:guid}", async (Guid id, ProfileService s, CancellationToken ct) => (await s.GetAsync(id, ct)).ToHttp()).RequireAuthorization(V);
        g.MapPost("/guests", async (SaveProfileRequest r, ProfileService s, CancellationToken ct) => (await s.SaveAsync(null, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/guests/quick", async (QuickGuestRequest r, ProfileService s, CancellationToken ct) => (await s.QuickAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.PosSell);
        g.MapPut("/guests/{id:guid}", async (Guid id, SaveProfileRequest r, ProfileService s, CancellationToken ct) => (await s.SaveAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/guests/{id:guid}/consent", async (Guid id, ConsentRequest r, ProfileService s, CancellationToken ct) => (await s.ConsentAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/guests/{id:guid}/enrol", async (Guid id, ProfileService s, CancellationToken ct) => (await s.EnrolAsync(id, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/guests/{id:guid}/tier", async (Guid id, TierOverrideRequest r, ProfileService s, CancellationToken ct) => (await s.TierAsync(id, r, ct)).ToHttp()).RequireAuthorization(L);
        g.MapPost("/guests/{id:guid}/points", async (Guid id, PointsAdjustRequest r, ProfileService s, CancellationToken ct) => (await s.AdjustPointsAsync(id, r, ct)).ToHttp()).RequireAuthorization(L);

        // Loyalty programme
        g.MapGet("/loyalty/settings", async (LoyaltyEngine e, CancellationToken ct) => Results.Ok(await e.SettingsAsync(ct))).RequireAuthorization(V);
        g.MapGet("/loyalty/dashboard", async (LoyaltyService s, CancellationToken ct) => Results.Ok(await s.DashboardAsync(ct))).RequireAuthorization(V);
        g.MapGet("/tiers", async (LoyaltyService s, CancellationToken ct) => Results.Ok(await s.TiersAsync(ct))).RequireAuthorization(V);
        g.MapPost("/tiers", async (SaveTierRequest r, LoyaltyService s, CancellationToken ct) => (await s.SaveTierAsync(null, r, ct)).ToHttp()).RequireAuthorization(L);
        g.MapPut("/tiers/{id:guid}", async (Guid id, SaveTierRequest r, LoyaltyService s, CancellationToken ct) => (await s.SaveTierAsync(id, r, ct)).ToHttp()).RequireAuthorization(L);
        g.MapPost("/upkeep", async (CrmContext c, CrmUpkeep u, CancellationToken ct) => Results.Ok(new { summary = await u.RunAsync(c.CompanyId, ct) })).RequireAuthorization(L);

        // Vouchers and coupons
        g.MapGet("/vouchers", async (VoucherStatus? status, string? search, VoucherService s, CancellationToken ct) => Results.Ok(await s.ListAsync(status, search, ct))).RequireAuthorization(V);
        g.MapGet("/vouchers/lookup", async (string code, VoucherService s, CancellationToken ct) => (await s.GetAsync(null, code, ct)).ToHttp()).RequireAuthorization(V);
        g.MapGet("/vouchers/{id:guid}", async (Guid id, VoucherService s, CancellationToken ct) => (await s.GetAsync(id, null, ct)).ToHttp()).RequireAuthorization(V);
        g.MapPost("/vouchers", async (IssueVoucherRequest r, VoucherService s, CancellationToken ct) => (await s.IssueAsync(r, ct)).ToHttp()).RequireAuthorization(L);
        g.MapPost("/vouchers/{id:guid}/cancel", async (Guid id, CancelRequest r, VoucherService s, CancellationToken ct) => (await s.CancelAsync(id, r, ct)).ToHttp()).RequireAuthorization(L);
        g.MapGet("/coupons", async (VoucherService s, CancellationToken ct) => Results.Ok(await s.CouponsAsync(ct))).RequireAuthorization(V);
        g.MapPost("/coupons", async (SaveCouponRequest r, VoucherService s, CancellationToken ct) => (await s.SaveCouponAsync(null, r, ct)).ToHttp()).RequireAuthorization(L);
        g.MapPut("/coupons/{id:guid}", async (Guid id, SaveCouponRequest r, VoucherService s, CancellationToken ct) => (await s.SaveCouponAsync(id, r, ct)).ToHttp()).RequireAuthorization(L);
        g.MapPost("/coupons/check", async (CouponCheckRequest r, CrmContext c, CrmWallet w, CancellationToken ct) =>
            (await w.QuoteAsync(c.CompanyId, r.Code, r.GuestId, r.Subtotal, null, ct)).ToHttp()).RequireAuthorization(V);
        g.MapGet("/accounts", async (CrmContext c, CancellationToken ct) =>
            Results.Ok((await c.MoneyAccountsAsync(ct)).Select(a => new CrmAccountDto(a.Id, a.Code, a.Name)))).RequireAuthorization(L);

        // Feedback and complaints
        g.MapGet("/feedback", async (FeedbackStatus? status, FeedbackKind? kind, string? department, bool? open, string? search, FeedbackService s, CancellationToken ct) =>
            Results.Ok(await s.ListAsync(status, kind, department, open ?? false, search, ct))).RequireAuthorization(V);
        g.MapGet("/feedback/dashboard", async (FeedbackService s, CancellationToken ct) => Results.Ok(await s.DashboardAsync(ct))).RequireAuthorization(M);
        g.MapGet("/feedback/departments", () => Results.Ok(FeedbackService.Departments)).RequireAuthorization(V);
        g.MapGet("/feedback/{id:guid}", async (Guid id, FeedbackService s, CancellationToken ct) => (await s.GetAsync(id, ct)).ToHttp()).RequireAuthorization(V);
        g.MapPost("/feedback", async (LogFeedbackRequest r, FeedbackService s, CancellationToken ct) => (await s.LogAsync(r, ct)).ToHttp()).RequireAuthorization(V);
        g.MapPost("/feedback/{id:guid}/assign", async (Guid id, AssignFeedbackRequest r, FeedbackService s, CancellationToken ct) => (await s.AssignAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/feedback/{id:guid}/resolve", async (Guid id, ResolveFeedbackRequest r, FeedbackService s, CancellationToken ct) => (await s.ResolveAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapGet("/staff", async (CrmContext c, CancellationToken ct) =>
            Results.Ok((await c.StaffAsync(Permissions.CrmManage, ct)).Select(u => new StaffDto(u.Id, u.Name)).OrderBy(u => u.Name))).RequireAuthorization(M);

        // Campaigns and messages (consent-based)
        g.MapGet("/campaigns", async (CampaignService s, CancellationToken ct) => Results.Ok(await s.ListAsync(ct))).RequireAuthorization(C);
        g.MapGet("/campaigns/{id:guid}", async (Guid id, CampaignService s, CancellationToken ct) => (await s.GetAsync(id, ct)).ToHttp()).RequireAuthorization(C);
        g.MapPost("/campaigns", async (SaveCampaignRequest r, CampaignService s, CancellationToken ct) => (await s.SaveAsync(null, r, ct)).ToHttp()).RequireAuthorization(C);
        g.MapPut("/campaigns/{id:guid}", async (Guid id, SaveCampaignRequest r, CampaignService s, CancellationToken ct) => (await s.SaveAsync(id, r, ct)).ToHttp()).RequireAuthorization(C);
        g.MapGet("/campaigns/{id:guid}/preview", async (Guid id, CampaignService s, CancellationToken ct) => (await s.PreviewAsync(id, ct)).ToHttp()).RequireAuthorization(C);
        g.MapPost("/campaigns/{id:guid}/send", async (Guid id, CampaignService s, CancellationToken ct) => (await s.SendAsync(id, ct)).ToHttp()).RequireAuthorization(C);
        g.MapPost("/campaigns/{id:guid}/on", async (Guid id, CampaignService s, CancellationToken ct) => (await s.SwitchAsync(id, true, ct)).ToHttp()).RequireAuthorization(C);
        g.MapPost("/campaigns/{id:guid}/off", async (Guid id, CampaignService s, CancellationToken ct) => (await s.SwitchAsync(id, false, ct)).ToHttp()).RequireAuthorization(C);
        g.MapPost("/campaigns/{id:guid}/test", async (Guid id, TestMessageRequest r, CampaignService s, CancellationToken ct) => (await s.TestAsync(id, r.To, ct)).ToHttp()).RequireAuthorization(C);
        g.MapGet("/messages", async (Guid? campaignId, MessageStatus? status, CampaignService s, CancellationToken ct) => Results.Ok(await s.MessagesAsync(campaignId, status, ct))).RequireAuthorization(M);
        g.MapPost("/messages/{id:guid}/retry", async (Guid id, CampaignService s, CancellationToken ct) => (await s.RetryAsync(id, ct)).ToHttp()).RequireAuthorization(C);
        g.MapPost("/messages/send-now", async (MessageSender s, CancellationToken ct) => Results.Ok(new { processed = await s.RunAsync(ct) })).RequireAuthorization(C);
        g.MapGet("/messaging/status", async (CampaignService s, CancellationToken ct) => Results.Ok(await s.StatusAsync(ct))).RequireAuthorization(C);

        // Public: the unsubscribe link in marketing e-mails.
        app.MapGet("/api/public/crm/unsubscribe", async (string? t, IServiceProvider sp, CancellationToken ct) =>
        {
            var ok = t is not null && await sp.GetRequiredService<ProfileService>().UnsubscribeAsync(t, ct);
            var text = ok ? "You will not receive any more marketing messages from us. Thank you." : "This link is not valid or has already been used.";
            return Results.Content($"<!DOCTYPE html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><title>Unsubscribe</title></head>" +
                $"<body style=\"font-family:system-ui;max-width:32rem;margin:4rem auto;padding:0 1rem\"><h1>Unsubscribe</h1><p>{text}</p></body></html>", "text/html");
        }).AllowAnonymous().RequireRateLimiting("auth").WithTags("Public");
    }
}

public sealed record TestMessageRequest(string To);
