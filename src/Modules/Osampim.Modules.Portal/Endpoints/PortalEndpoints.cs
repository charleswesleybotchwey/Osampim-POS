using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.Portal.Domain;
using Osampim.Modules.Portal.Dtos;
using Osampim.Modules.Portal.Services;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Portal.Endpoints;

public static class PortalEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        MapPublic(app);
        MapStaff(app);
        MapChannelApi(app);
    }

    /// <summary>The booking site and QR menus: no sign-in, rate-limited per address, and never more than the code or link in hand allows.</summary>
    private static void MapPublic(IEndpointRouteBuilder app)
    {
        var p = app.MapGroup("/api/public").AllowAnonymous().WithTags("Public");
        p.MapGet("/site", async (string? branch, SiteService s, CancellationToken ct) => (await s.PublicAsync(branch, ct)).ToHttp()).RequireRateLimiting("public");
        p.MapGet("/rooms", async (string? branch, DateOnly arrival, DateOnly departure, int? adults, int? children, BookingService s, CancellationToken ct) =>
            (await s.SearchAsync(branch, arrival, departure, adults ?? 2, children ?? 0, ct)).ToHttp()).RequireRateLimiting("public");
        p.MapPost("/bookings", async (PublicBookingRequest r, BookingService s, CancellationToken ct) =>
            (await s.CreateAsync(r, ct)).ToHttp(v => Results.Created($"/api/public/bookings/{v.Token}", v))).RequireRateLimiting("public-write");
        p.MapGet("/bookings/{token}", async (string token, BookingService s, CancellationToken ct) => (await s.ViewAsync(token, ct)).ToHttp()).RequireRateLimiting("public");
        p.MapPost("/bookings/{token}/cancel", async (string token, PublicCancelRequest r, BookingService s, CancellationToken ct) => (await s.CancelAsync(token, r, ct)).ToHttp())
            .RequireRateLimiting("public-write");
        p.MapPost("/bookings/{token}/pay", async (string token, PublicPayRequest r, BookingService s, CancellationToken ct) => (await s.PayAsync(token, r, ct)).ToHttp())
            .RequireRateLimiting("public-write");
        p.MapGet("/bookings/{token}/pay/{chargeId:guid}", async (string token, Guid chargeId, BookingService s, CancellationToken ct) => (await s.PayStatusAsync(token, chargeId, ct)).ToHttp())
            .RequireRateLimiting("public");
        p.MapPost("/bookings/{token}/pay/{chargeId:guid}/otp", async (string token, Guid chargeId, PublicOtpRequest r, BookingService s, CancellationToken ct) =>
            (await s.PayOtpAsync(token, chargeId, r, ct)).ToHttp()).RequireRateLimiting("public-write");
        p.MapPost("/enquiries", async (PublicEnquiryRequest r, EnquiryService s, CancellationToken ct) =>
            (await s.CreateAsync(r, ct)).ToHttp(() => Results.Accepted())).RequireRateLimiting("public-write");
        p.MapGet("/images/{id:guid}", async (Guid id, HttpContext http, SiteService s, CancellationToken ct) =>
        {
            var img = await s.ImageAsync(id, ct);
            if (img is null) return Results.NotFound();
            http.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            http.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(img.Bytes, img.ContentType);
        }).RequireRateLimiting("public-assets");
        p.MapGet("/qr/{token}", async (string token, QrService s, CancellationToken ct) => (await s.PublicAsync(token, ct)).ToHttp()).RequireRateLimiting("public");
        p.MapPost("/qr/{token}/requests", async (string token, PublicRequestInput r, QrService s, CancellationToken ct) =>
            (await s.SubmitAsync(token, r, ct)).ToHttp(v => Results.Created($"/api/public/qr/{token}/requests/{v.Id}", v))).RequireRateLimiting("public-write");
        // The in-house guest's stay page (Sprint 4.4): the link given at check-in is the only key.
        p.MapGet("/stay/{token}", async (string token, StayPortalService s, CancellationToken ct) => (await s.ViewAsync(token, ct)).ToHttp()).RequireRateLimiting("public");
        p.MapPost("/stay/{token}/requests", async (string token, GuestRequestInput r, StayPortalService s, CancellationToken ct) => (await s.RequestAsync(token, r, ct)).ToHttp())
            .RequireRateLimiting("public-write");
        p.MapPost("/stay/{token}/requests/{id:guid}/cancel", async (string token, Guid id, StayPortalService s, CancellationToken ct) => (await s.CancelRequestAsync(token, id, ct)).ToHttp())
            .RequireRateLimiting("public-write");
        p.MapPut("/stay/{token}/dnd", async (string token, PublicDndRequest r, StayPortalService s, CancellationToken ct) => (await s.DoNotDisturbAsync(token, r.On, ct)).ToHttp())
            .RequireRateLimiting("public-write");
        p.MapPost("/stay/{token}/pay", async (string token, PublicPayRequest r, StayPortalService s, CancellationToken ct) => (await s.PayAsync(token, r, ct)).ToHttp())
            .RequireRateLimiting("public-write");
        p.MapGet("/stay/{token}/pay/{chargeId:guid}", async (string token, Guid chargeId, StayPortalService s, CancellationToken ct) => (await s.PayStatusAsync(token, chargeId, ct)).ToHttp())
            .RequireRateLimiting("public");
        p.MapPost("/stay/{token}/pay/{chargeId:guid}/otp", async (string token, Guid chargeId, PublicOtpRequest r, StayPortalService s, CancellationToken ct) =>
            (await s.PayOtpAsync(token, chargeId, r, ct)).ToHttp()).RequireRateLimiting("public-write");
        p.MapGet("/stay/{token}/menu", async (string token, StayPortalService s, CancellationToken ct) => (await s.MenuAsync(token, ct)).ToHttp()).RequireRateLimiting("public");
        p.MapPost("/stay/{token}/orders", async (string token, PublicRoomServiceRequest r, StayPortalService s, CancellationToken ct) => (await s.OrderAsync(token, r, ct)).ToHttp())
            .RequireRateLimiting("public-write");
        p.MapGet("/qr/{token}/requests/{id:guid}", async (string token, Guid id, string? k, QrService s, CancellationToken ct) => (await s.StatusAsync(token, id, k, ct)).ToHttp())
            .RequireRateLimiting("public");
    }

    private static void MapStaff(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/portal").RequireAuthorization().WithTags("Online");
        const string V = Permissions.PortalView, M = Permissions.PortalManage, Q = Permissions.PortalQrManage, E = Permissions.PortalEnquiries, S = Permissions.PosSell;

        g.MapGet("/overview", async (Guid? branchId, PortalUpkeep u, CancellationToken ct) => Results.Ok(await u.OverviewAsync(branchId, ct))).RequireAuthorization(V);
        g.MapPost("/run-now", async (PortalUpkeep u, CancellationToken ct) => Results.Ok(await u.RunAsync(ct))).RequireAuthorization(M);

        g.MapGet("/site", async (Guid? branchId, SiteService s, CancellationToken ct) => Results.Ok(await s.GetAsync(branchId, ct))).RequireAuthorization(V);
        g.MapPut("/site", async (SaveSiteRequest r, SiteService s, CancellationToken ct) => (await s.SaveAsync(r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapGet("/images", async (SiteService s, CancellationToken ct) => Results.Ok(await s.ImagesAsync(ct)));
        g.MapPost("/images", async (UploadImageRequest r, SiteService s, CancellationToken ct) => (await s.UploadAsync(r, ct)).ToHttp());

        g.MapGet("/guide", async (Guid? branchId, StayPortalService s, CancellationToken ct) => Results.Ok(await s.GuideAsync(branchId, ct))).RequireAuthorization(V);
        g.MapPost("/guide", async (SaveGuideEntryRequest r, StayPortalService s, CancellationToken ct) => (await s.SaveGuideAsync(null, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPut("/guide/{id:guid}", async (Guid id, SaveGuideEntryRequest r, StayPortalService s, CancellationToken ct) => (await s.SaveGuideAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapDelete("/guide/{id:guid}", async (Guid id, StayPortalService s, CancellationToken ct) => (await s.DeleteGuideAsync(id, ct)).ToHttp()).RequireAuthorization(M);

        g.MapGet("/qr", async (Guid outletId, QrService s, CancellationToken ct) => (await s.PointsAsync(outletId, ct)).ToHttp()).RequireAuthorization(Q);
        g.MapPost("/qr/generate", async (GenerateQrRequest r, QrService s, CancellationToken ct) => (await s.GenerateAsync(r, ct)).ToHttp()).RequireAuthorization(Q);
        g.MapPost("/qr/pickup", async (AddPickupRequest r, QrService s, CancellationToken ct) => (await s.AddPickupAsync(r, ct)).ToHttp()).RequireAuthorization(Q);
        g.MapPut("/qr/{id:guid}", async (Guid id, UpdateQrRequest r, QrService s, CancellationToken ct) => (await s.UpdateAsync(id, r, ct)).ToHttp()).RequireAuthorization(Q);
        g.MapPost("/qr/{id:guid}/rotate", async (Guid id, QrService s, CancellationToken ct) => (await s.RotateAsync(id, ct)).ToHttp()).RequireAuthorization(Q);
        g.MapDelete("/qr/{id:guid}", async (Guid id, QrService s, CancellationToken ct) => (await s.DeleteAsync(id, ct)).ToHttp()).RequireAuthorization(Q);

        g.MapGet("/requests", async (Guid outletId, RequestStatus? status, QrService s, CancellationToken ct) => (await s.RequestsAsync(outletId, status, ct)).ToHttp()).RequireAuthorization(S);
        g.MapGet("/requests/{id:guid}/bills", async (Guid id, QrService s, CancellationToken ct) => (await s.BillsAsync(id, ct)).ToHttp()).RequireAuthorization(S);
        g.MapPost("/requests/{id:guid}/accept", async (Guid id, AcceptRequest r, QrService s, CancellationToken ct) => (await s.AcceptAsync(id, r, ct)).ToHttp()).RequireAuthorization(S);
        g.MapPost("/requests/{id:guid}/reject", async (Guid id, RejectRequest r, QrService s, CancellationToken ct) => (await s.RejectAsync(id, r, ct)).ToHttp()).RequireAuthorization(S);
        g.MapPost("/requests/{id:guid}/done", async (Guid id, QrService s, CancellationToken ct) => (await s.DoneAsync(id, ct)).ToHttp()).RequireAuthorization(S);

        g.MapGet("/bookings", async (Guid? branchId, BookingState? state, BookingService s, CancellationToken ct) => Results.Ok(await s.ListAsync(branchId, state, ct))).RequireAuthorization(V);
        g.MapPost("/bookings/{id:guid}/release", async (Guid id, BookingService s, CancellationToken ct) => (await s.ReleaseAsync(id, ct)).ToHttp())
            .RequireAuthorization(Permissions.ReservationsManage);

        g.MapGet("/enquiries", async (Guid? branchId, EnquiryStatus? status, EnquiryService s, CancellationToken ct) => Results.Ok(await s.ListAsync(branchId, status, ct))).RequireAuthorization(E);
        g.MapPut("/enquiries/{id:guid}", async (Guid id, UpdateEnquiryRequest r, EnquiryService s, CancellationToken ct) => (await s.UpdateAsync(id, r, ct)).ToHttp()).RequireAuthorization(E);

        g.MapGet("/channels", async (Guid? branchId, ChannelService s, CancellationToken ct) => Results.Ok(await s.ListAsync(branchId, ct))).RequireAuthorization(M);
        g.MapPost("/channels", async (Guid? branchId, SaveChannelRequest r, ChannelService s, CancellationToken ct) => (await s.CreateAsync(branchId, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPut("/channels/{id:guid}", async (Guid id, SaveChannelRequest r, ChannelService s, CancellationToken ct) => (await s.UpdateAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/channels/{id:guid}/rotate", async (Guid id, ChannelService s, CancellationToken ct) => (await s.RotateAsync(id, ct)).ToHttp()).RequireAuthorization(M);
        g.MapGet("/channels/{id:guid}/mappings", async (Guid id, ChannelService s, CancellationToken ct) => (await s.MappingsAsync(id, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPut("/channels/{id:guid}/mappings", async (Guid id, List<SaveMappingRequest> r, ChannelService s, CancellationToken ct) => (await s.SaveMappingsAsync(id, r, ct)).ToHttp())
            .RequireAuthorization(M);
        g.MapGet("/channels/{id:guid}/activity", async (Guid id, ChannelService s, CancellationToken ct) => (await s.ActivityAsync(id, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/channels/{id:guid}/push", async (Guid id, PushNowRequest r, ChannelService s, CancellationToken ct) => (await s.PushNowAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/channels/{id:guid}/test", async (Guid id, ChannelService s, CancellationToken ct) => (await s.TestAsync(id, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/pushes/{id:guid}/retry", async (Guid id, ChannelService s, CancellationToken ct) => (await s.RetryAsync(id, ct)).ToHttp()).RequireAuthorization(M);
    }

    /// <summary>What a channel manager calls, with the key it was given in the X-Api-Key header.</summary>
    private static void MapChannelApi(IEndpointRouteBuilder app)
    {
        var c = app.MapGroup("/api/channel/v1").AllowAnonymous().WithTags("Channel API").RequireRateLimiting("channel");
        static IResult Denied() => Results.Problem(detail: "Send a valid API key in the X-Api-Key header.", statusCode: StatusCodes.Status401Unauthorized, title: "unauthorized",
            extensions: new Dictionary<string, object?> { ["code"] = "unauthorized" });

        c.MapGet("/products", async (HttpContext http, ChannelService s, CancellationToken ct) =>
            await s.AuthenticateAsync(http.Request.Headers["X-Api-Key"], ct) is { } conn ? Results.Ok(await s.ProductsAsync(conn, ct)) : Denied());
        c.MapGet("/ari", async (DateOnly? from, DateOnly? to, HttpContext http, ChannelService s, CancellationToken ct) =>
            await s.AuthenticateAsync(http.Request.Headers["X-Api-Key"], ct) is { } conn ? (await s.AriForAsync(conn, from, to, ct)).ToHttp() : Denied());
        c.MapPost("/reservations", async (ChannelReservationInput r, HttpContext http, ChannelService s, CancellationToken ct) =>
            await s.AuthenticateAsync(http.Request.Headers["X-Api-Key"], ct) is { } conn ? (await s.ReservationAsync(conn, r, ct)).ToHttp() : Denied());
    }
}
