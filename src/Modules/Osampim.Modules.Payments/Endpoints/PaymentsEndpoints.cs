using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Osampim.Modules.Payments.Contracts;
using Osampim.Modules.Payments.Dtos;
using Osampim.Modules.Payments.Services;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Payments.Endpoints;

public static class PaymentsEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        MapPublic(app);
        MapStaff(app);
    }

    /// <summary>Which permission starts a charge for each purpose (online-booking deposits are started by the booking site itself).</summary>
    public static string? StartPermission(string purpose) => purpose switch
    {
        ChargePurposes.Order => Permissions.PosSell,
        ChargePurposes.Deposit => Permissions.ReservationsManage,
        ChargePurposes.Folio => Permissions.FolioPost,
        ChargePurposes.Invoice => Permissions.FolioPost,
        ChargePurposes.Event => Permissions.EventsSettle,
        ChargePurposes.Membership => Permissions.MembershipsManage,
        _ => null
    };

    private static void MapPublic(IEndpointRouteBuilder app)
    {
        var p = app.MapGroup("/api/public/payments").AllowAnonymous().WithTags("Public");

        // Provider callbacks. Never trusted on their own: the charge they name is checked with the provider's API.
        p.MapPost("/{provider}", async (string provider, HttpRequest req, GatewayService s, CancellationToken ct) =>
        {
            using var reader = new StreamReader(req.Body);
            var body = await reader.ReadToEndAsync(ct);
            if (body.Length > 64_000) return Results.StatusCode(413);
            await s.HandleCallbackAsync(provider, body, h => req.Headers.TryGetValue(h, out var v) ? v.ToString() : null, ct);
            return Results.Ok();   // providers retry anything else; what we did is in the callback log
        }).RequireRateLimiting("channel");

        // The simulator's payment page (training only: refused unless the simulator is the active gateway).
        p.MapGet("/simulated/pay", (string reference, string? @return, ProviderRegistry providers) =>
        {
            if (providers.Active?.Name != "Simulated") return Results.NotFound();
            var r = WebUtility.HtmlEncode(reference);
            var back = SafeReturn(@return) is { } b ? $"<input type=\"hidden\" name=\"return\" value=\"{WebUtility.HtmlEncode(b)}\">" : "";
            var html = $$"""
                <!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>Simulated payment</title>
                <style>body{font:16px system-ui,sans-serif;max-width:26rem;margin:3rem auto;padding:0 1rem;color:#1d2433}button{font:inherit;padding:.7rem 1.4rem;border:0;border-radius:.4rem;background:#1f6f4a;color:#fff;cursor:pointer}p{color:#5a6475}</style></head>
                <body><h1>Simulated payment</h1><p>Training gateway: no money moves. Reference {{r}}.</p>
                <form method="post" action="/api/public/payments/simulated/pay"><input type="hidden" name="reference" value="{{r}}">{{back}}<button type="submit">Pay</button></form></body></html>
                """;
            return Results.Content(html, "text/html");
        }).RequireRateLimiting("public");
        p.MapPost("/simulated/pay", async (HttpRequest req, ProviderRegistry providers, GatewayService s, CancellationToken ct) =>
        {
            if (providers.Active?.Name != "Simulated" || !req.HasFormContentType) return Results.NotFound();
            var form = await req.ReadFormAsync(ct);
            var status = await s.SimulatePayAsync(form["reference"].ToString(), ct);
            if (status is null) return Results.NotFound();
            return SafeReturn(form["return"].ToString()) is { } back ? Results.Redirect(back) : Results.Content("<!doctype html><p>Paid (simulated). You can close this page.</p>", "text/html");
        }).RequireRateLimiting("public-write");
    }

    /// <summary>Only paths on this server: a payment page must not become a redirect to anywhere.</summary>
    public static string? SafeReturn(string? url) =>
        !string.IsNullOrWhiteSpace(url) && url.StartsWith('/') && !url.StartsWith("//") && !url.Contains('\\') ? url : null;

    private static void MapStaff(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/payments").RequireAuthorization().WithTags("Payments");
        const string V = Permissions.PaymentsView, M = Permissions.PaymentsManage, E = Permissions.EInvoiceManage;

        g.MapGet("/gateway", async (Guid? branchId, GatewayService s, EInvoiceService inv, PaymentsContext ctx, CancellationToken ct) =>
        {
            var i = await s.InfoAsync(ctx.CompanyId, ct);
            var branch = await ctx.BranchAsync(branchId, ct);
            return Results.Ok(new GatewayStatusDto(i.Enabled, i.Provider, i.MobileMoney, i.PaymentLinks, i.Refunds, i.Networks,
                i.ManualMoMoAllowed || ctx.Has(Permissions.PaymentsManualVerify), await inv.ModeAsync(branch, ct)));
        });

        g.MapPost("/charges", async (StartChargeRequest r, GatewayService s, PaymentsContext ctx, CancellationToken ct) =>
        {
            if (StartPermission(r.Purpose) is not { } perm) return Results.Problem(statusCode: 400, title: "This kind of payment cannot be started here.");
            if (!ctx.Has(perm)) return Results.Problem(statusCode: 403, title: "You do not have permission to do that.");
            var branch = await ctx.BranchAsync(r.BranchId, ct);
            return (await s.StartAsync(new StartCharge(r.Id ?? Guid.NewGuid(), ctx.CompanyId, branch, r.Purpose, r.PurposeId, r.PurposeRef ?? "", r.Amount, r.Channel, r.Phone, r.Network,
                r.Email, r.PayerName, ctx.UserId, await ctx.UserNameAsync(ct)), ct)).ToHttp();
        });
        g.MapGet("/charges/{id:guid}", async (Guid id, bool? check, GatewayService s, PaymentsContext ctx, CancellationToken ct) =>
            (check == false ? await s.GetAsync(ctx.CompanyId, id, ct) : await s.CheckAsync(ctx.CompanyId, id, ct)) is { } v ? Results.Ok(v) : Results.NotFound());
        g.MapPost("/charges/{id:guid}/otp", async (Guid id, OtpRequest r, GatewayService s, PaymentsContext ctx, CancellationToken ct) =>
            (await s.SubmitOtpAsync(ctx.CompanyId, id, r.Otp, ct)).ToHttp());
        g.MapGet("/charges/for/{purpose}/{purposeId:guid}", async (string purpose, Guid purposeId, GatewayService s, PaymentsContext ctx, CancellationToken ct) =>
            Results.Ok(await s.ForPurposeAsync(ctx.CompanyId, purpose, purposeId, ct)));
        // Money that reached us but was never recorded against a bill (till closed, network lost): sent back through the provider.
        g.MapPost("/charges/{id:guid}/refund", async (Guid id, ChargeRefundRequest r, GatewayService s, PaymentsContext ctx, CancellationToken ct) =>
        {
            var c = await s.GetAsync(ctx.CompanyId, id, ct);
            if (c is null) return Results.NotFound();
            if (c.ClaimedBy is not null) return Results.Problem(statusCode: 400, title: "This payment is recorded on a bill, deposit or folio: refund it from there.");
            return (await s.RefundAsync(ctx.CompanyId, id, r.Amount, r.Reason, r.RefundId ?? Guid.NewGuid(), ctx.UserId, await ctx.UserNameAsync(ct), ct)).ToHttp();
        }).RequireAuthorization(M);

        g.MapGet("/fiscal/{sourceType}/{sourceId:guid}", async (string sourceType, Guid sourceId, EInvoiceService s, PaymentsContext ctx, CancellationToken ct) =>
            await s.StampAsync(ctx.CompanyId, sourceType, sourceId, ct) is { } stamp ? Results.Ok(stamp) : Results.NoContent());

        g.MapGet("/overview", async (Guid? branchId, PaymentsAdmin a, CancellationToken ct) => Results.Ok(await a.OverviewAsync(branchId, ct))).RequireAuthorization(V);
        g.MapGet("/charges", async (Guid? branchId, string? status, DateOnly? from, DateOnly? to, string? q, PaymentsAdmin a, CancellationToken ct) =>
            Results.Ok(await a.ChargesAsync(branchId, status, from, to, q, ct))).RequireAuthorization(V);
        g.MapGet("/refunds", async (string? status, PaymentsAdmin a, CancellationToken ct) => Results.Ok(await a.RefundsAsync(status, ct))).RequireAuthorization(V);
        g.MapPost("/refunds/{id:guid}/complete", async (Guid id, CompleteRefundRequest r, GatewayService s, PaymentsContext ctx, CancellationToken ct) =>
            (await s.CompleteManualRefundAsync(ctx.CompanyId, id, r.Reference, ct)).ToHttp()).RequireAuthorization(M);
        g.MapGet("/settlements", async (Guid? branchId, PaymentsAdmin a, CancellationToken ct) => Results.Ok(await a.SettlementsAsync(branchId, ct))).RequireAuthorization(V);
        g.MapGet("/settlements/preview", async (Guid? branchId, string? provider, DateOnly upTo, PaymentsAdmin a, CancellationToken ct) =>
            Results.Ok(await a.PreviewAsync(branchId, provider, upTo, ct))).RequireAuthorization(V);
        g.MapPost("/settlements", async (RecordSettlementRequest r, PaymentsAdmin a, CancellationToken ct) =>
            (await a.RecordAsync(r, ct)).ToHttp(v => Results.Created($"/api/payments/settlements/{v.Id}", v))).RequireAuthorization(M);
        g.MapGet("/callbacks", async (PaymentsAdmin a, CancellationToken ct) => Results.Ok(await a.CallbacksAsync(ct))).RequireAuthorization(M);
        g.MapGet("/einvoices", async (Guid? branchId, string? status, PaymentsAdmin a, CancellationToken ct) => Results.Ok(await a.EInvoicesAsync(branchId, status, ct))).RequireAuthorization(V);
        g.MapGet("/einvoices/{id:guid}", async (Guid id, PaymentsAdmin a, CancellationToken ct) => await a.EInvoiceAsync(id, ct) is { } d ? Results.Ok(d) : Results.NotFound())
            .RequireAuthorization(E);
        g.MapPost("/einvoices/{id:guid}/retry", async (Guid id, EInvoiceService s, PaymentsContext ctx, CancellationToken ct) => (await s.RetryAsync(ctx.CompanyId, id, ct)).ToHttp())
            .RequireAuthorization(E);
        g.MapPost("/run-now", async (GatewayService s, EInvoiceService inv, CancellationToken ct) =>
        {
            var (checkedCount, refunds) = await s.PollAsync(ct);
            return Results.Ok(new { @checked = checkedCount, refunds, invoices = await inv.ProcessDueAsync(ct) });
        }).RequireAuthorization(M);
    }
}
