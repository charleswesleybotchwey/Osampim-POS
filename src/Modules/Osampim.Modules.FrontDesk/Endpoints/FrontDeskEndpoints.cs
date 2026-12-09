using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Osampim.Modules.FrontDesk.Domain;
using Osampim.Modules.FrontDesk.Dtos;
using Osampim.Modules.FrontDesk.Services;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.FrontDesk.Endpoints;

public static class FrontDeskEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/frontdesk").WithTags("Front desk");

        // Sprint 5.6: day use (rooms by the hour)
        g.MapGet("/day-use", async (DayUseService s, CancellationToken ct) => Results.Ok(await s.BoardAsync(ct))).RequireAuthorization(Permissions.FrontDeskView);
        g.MapPost("/day-use", async (StartDayUseRequest r, DayUseService s, CancellationToken ct) => (await s.StartAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.CheckIn);
        g.MapPost("/day-use/{id:guid}/extend", async (Guid id, ExtendDayUseRequest r, DayUseService s, CancellationToken ct) => (await s.ExtendAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.CheckIn);
        g.MapPost("/day-use/{id:guid}/end", async (Guid id, DayUseService s, CancellationToken ct) => (await s.EndAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.CheckOut);
        g.MapPost("/day-use/{id:guid}/void", async (Guid id, VoidDayUseRequest r, DayUseService s, CancellationToken ct) => (await s.VoidAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.FolioAdjust);
        g.MapGet("/day-use/packages", async (DayUseService s, CancellationToken ct) => Results.Ok(await s.PackagesAsync(ct))).RequireAuthorization(Permissions.FrontDeskView);
        g.MapPost("/day-use/packages", async (SaveDayUsePackageRequest r, DayUseService s, CancellationToken ct) => (await s.SavePackageAsync(null, r, ct)).ToHttp()).RequireAuthorization(Permissions.RatesManage);
        g.MapPut("/day-use/packages/{id:guid}", async (Guid id, SaveDayUsePackageRequest r, DayUseService s, CancellationToken ct) => (await s.SavePackageAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.RatesManage);
        g.MapDelete("/day-use/packages/{id:guid}", async (Guid id, DayUseService s, CancellationToken ct) => (await s.DeletePackageAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.RatesManage);
        string V = Permissions.FrontDeskView;

        // Room types & rooms
        g.MapGet("/room-types", async (SetupService s, CancellationToken ct) => Results.Ok(await s.RoomTypesAsync(ct))).RequireAuthorization(V);
        g.MapPost("/room-types", async (SaveRoomTypeRequest r, SetupService s, CancellationToken ct) => (await s.SaveRoomTypeAsync(null, r, ct)).ToHttp()).RequireAuthorization(Permissions.RoomsManage);
        g.MapPut("/room-types/{id:guid}", async (Guid id, SaveRoomTypeRequest r, SetupService s, CancellationToken ct) => (await s.SaveRoomTypeAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.RoomsManage);
        g.MapGet("/rooms", async (SetupService s, CancellationToken ct) => Results.Ok(await s.RoomsAsync(ct))).RequireAuthorization(V);
        g.MapPost("/rooms", async (SaveRoomRequest r, SetupService s, CancellationToken ct) => (await s.SaveRoomAsync(null, r, ct)).ToHttp()).RequireAuthorization(Permissions.RoomsManage);
        g.MapPost("/rooms/bulk", async (BulkRoomsRequest r, SetupService s, CancellationToken ct) => (await s.BulkRoomsAsync(r, ct)).ToHttp(n => Results.Ok(new { added = n }))).RequireAuthorization(Permissions.RoomsManage);
        g.MapPut("/rooms/{id:guid}", async (Guid id, SaveRoomRequest r, SetupService s, CancellationToken ct) => (await s.SaveRoomAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.RoomsManage);
        g.MapPut("/rooms/{id:guid}/housekeeping", async (Guid id, SetHousekeepingRequest r, SetupService s, CancellationToken ct) => (await s.SetHousekeepingAsync(id, r.Status, ct)).ToHttp()).RequireAuthorization(Permissions.RoomsManage);
        g.MapGet("/rooms/{id:guid}/blocks", async (Guid id, SetupService s, CancellationToken ct) => Results.Ok(await s.BlocksAsync(id, ct))).RequireAuthorization(V);
        g.MapPost("/rooms/{id:guid}/blocks", async (Guid id, SaveBlockRequest r, SetupService s, CancellationToken ct) => (await s.AddBlockAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.RoomsManage);
        g.MapDelete("/blocks/{id:guid}", async (Guid id, SetupService s, CancellationToken ct) => (await s.RemoveBlockAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.RoomsManage);

        // Rate plans, corporates, guests
        g.MapGet("/rate-plans", async (SetupService s, CancellationToken ct) => Results.Ok(await s.RatePlansAsync(ct))).RequireAuthorization(V);
        g.MapPost("/rate-plans", async (SaveRatePlanRequest r, SetupService s, CancellationToken ct) => (await s.SaveRatePlanAsync(null, r, ct)).ToHttp()).RequireAuthorization(Permissions.RatesManage);
        g.MapPut("/rate-plans/{id:guid}", async (Guid id, SaveRatePlanRequest r, SetupService s, CancellationToken ct) => (await s.SaveRatePlanAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.RatesManage);
        g.MapGet("/corporates", async (SetupService s, CancellationToken ct) => Results.Ok(await s.CorporatesAsync(ct))).RequireAuthorization(V);
        g.MapPost("/corporates", async (SaveCorporateRequest r, SetupService s, CancellationToken ct) => (await s.SaveCorporateAsync(null, r, ct)).ToHttp()).RequireAuthorization(Permissions.ReservationsManage);
        g.MapPut("/corporates/{id:guid}", async (Guid id, SaveCorporateRequest r, SetupService s, CancellationToken ct) => (await s.SaveCorporateAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.ReservationsManage);
        g.MapGet("/guests", async (string? search, int? take, SetupService s, CancellationToken ct) => Results.Ok(await s.GuestsAsync(search, take ?? 50, ct))).RequireAuthorization(V);
        g.MapPost("/guests", async (SaveGuestRequest r, SetupService s, CancellationToken ct) => (await s.SaveGuestAsync(null, r, ct)).ToHttp()).RequireAuthorization(Permissions.ReservationsManage);
        g.MapPut("/guests/{id:guid}", async (Guid id, SaveGuestRequest r, SetupService s, CancellationToken ct) => (await s.SaveGuestAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.ReservationsManage);

        // Availability, quote, calendar
        g.MapGet("/availability", async (DateOnly? from, DateOnly? to, ReservationService s, IClock clock, CancellationToken ct) =>
        {
            var start = from ?? DateOnly.FromDateTime(clock.Now.DateTime);
            return Results.Ok(await s.AvailabilityAsync(start, to ?? start.AddDays(14), ct));
        }).RequireAuthorization(V);
        g.MapPost("/quote", async (QuoteRequest r, Guid? corporateAccountId, ReservationService s, CancellationToken ct) => (await s.QuoteAsync(r, corporateAccountId, ct)).ToHttp()).RequireAuthorization(V);
        g.MapGet("/calendar", async (DateOnly? from, int? days, ReservationService s, IClock clock, CancellationToken ct) =>
            Results.Ok(await s.CalendarAsync(from ?? DateOnly.FromDateTime(clock.Now.DateTime), days ?? 14, ct))).RequireAuthorization(V);

        // Reservations
        g.MapGet("/reservations", async (DateOnly? from, DateOnly? to, ReservationStatus? status, string? search, string? view, int? page, int? pageSize, ReservationService s, CancellationToken ct) =>
            Results.Ok(await s.ListAsync(from, to, status, search, view, new PageRequest(page ?? 1, pageSize ?? 50), ct))).RequireAuthorization(V);
        g.MapGet("/reservations/{id:guid}", async (Guid id, ReservationService s, CancellationToken ct) => await s.GetAsync(id, ct) is { } r ? Results.Ok(r) : Results.NotFound()).RequireAuthorization(V);
        g.MapPut("/reservations/{id:guid}", async (Guid id, SaveReservationRequest r, ReservationService s, CancellationToken ct) => (await s.UpsertAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.ReservationsManage);
        g.MapPost("/reservations/{id:guid}/confirm", async (Guid id, ReservationService s, CancellationToken ct) => (await s.ConfirmAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.ReservationsManage);
        g.MapGet("/reservations/{id:guid}/cancellation", async (Guid id, ReservationService s, CancellationToken ct) => (await s.CancellationPreviewAsync(id, ct)).ToHttp()).RequireAuthorization(V);
        g.MapPost("/reservations/{id:guid}/cancel", async (Guid id, CancelReservationRequest r, ReservationService s, CancellationToken ct) => (await s.CancelAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.ReservationsManage);
        g.MapPost("/reservations/{id:guid}/no-show", async (Guid id, NoShowRequest r, ReservationService s, CancellationToken ct) => (await s.NoShowAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.ReservationsManage);
        g.MapPost("/reservations/{id:guid}/deposits", async (Guid id, AddDepositRequest r, ReservationService s, CancellationToken ct) => (await s.AddDepositAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.ReservationsManage);
        g.MapPost("/reservations/{id:guid}/refunds", async (Guid id, RefundDepositRequest r, ReservationService s, CancellationToken ct) => (await s.RefundDepositAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.FolioAdjust);
        g.MapPut("/reservations/{id:guid}/rooms/{lineId:guid}/room", async (Guid id, Guid lineId, AssignRoomRequest r, ReservationService s, CancellationToken ct) =>
            (await s.AssignRoomAsync(id, lineId, r.RoomId, ct)).ToHttp()).RequireAuthorization(Permissions.ReservationsManage);

        // Front office: stays, folios
        g.MapGet("/business-date", async (FrontOfficeService s, CancellationToken ct) => Results.Ok(await s.BusinessDateAsync(ct))).RequireAuthorization(V);
        g.MapPost("/reservations/{id:guid}/check-in", async (Guid id, CheckInRequest r, FrontOfficeService s, GuestStayService guest, CancellationToken ct) =>
        {
            var done = await s.CheckInAsync(id, r, ct);
            if (done.IsSuccess) await guest.OnCheckedInAsync(done.Value.Select(x => x.Id).ToList(), ct);
            return done.ToHttp();
        }).RequireAuthorization(Permissions.CheckIn);
        g.MapGet("/stays", async (StayStatus? status, Guid? reservationId, FrontOfficeService s, CancellationToken ct) =>
            Results.Ok(await s.StaysAsync(reservationId is null ? status ?? StayStatus.InHouse : null, ct, reservationId: reservationId))).RequireAuthorization(V);
        // Guest stay page (Sprint 4.4): the guest's link, and their requests
        g.MapGet("/stays/{id:guid}/guest-link", async (Guid id, bool? renew, GuestStayService s, CancellationToken ct) => (await s.LinkAsync(id, renew == true, ct)).ToHttp()).RequireAuthorization(Permissions.CheckIn);
        g.MapPost("/stays/{id:guid}/guest-link/send", async (Guid id, GuestStayService s, CancellationToken ct) => (await s.SendLinkAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.CheckIn);
        g.MapGet("/stay-requests", async (string? status, GuestStayService s, CancellationToken ct) => Results.Ok(await s.ListAsync(status, ct))).RequireAuthorization(Permissions.FrontDeskView);
        g.MapPut("/stay-requests/{id:guid}", async (Guid id, UpdateStayRequest r, GuestStayService s, CancellationToken ct) => (await s.UpdateAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.FrontDeskView);
        g.MapPost("/stays/{id:guid}/move", async (Guid id, MoveRoomRequest r, FrontOfficeService s, CancellationToken ct) => (await s.MoveAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.RoomMove);
        g.MapPut("/stays/{id:guid}/departure", async (Guid id, ChangeDepartureRequest r, FrontOfficeService s, CancellationToken ct) => (await s.ChangeDepartureAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.CheckIn);
        g.MapPut("/stays/{id:guid}/charges", async (Guid id, SetChargesRequest r, FrontOfficeService s, CancellationToken ct) => (await s.SetChargesAsync(id, r.AllowCharges, ct)).ToHttp()).RequireAuthorization(Permissions.CheckIn);
        g.MapPost("/stays/{id:guid}/check-out", async (Guid id, CheckOutRequest r, FrontOfficeService s, CancellationToken ct) => (await s.CheckOutAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.CheckOut);
        g.MapGet("/folios", async (FrontOfficeService s, CancellationToken ct) => Results.Ok(await s.OpenFoliosAsync(ct))).RequireAuthorization(V);
        g.MapGet("/folios/{id:guid}", async (Guid id, FrontOfficeService s, CancellationToken ct) => await s.FolioDtoAsync(id, ct) is { } f ? Results.Ok(f) : Results.NotFound()).RequireAuthorization(V);
        g.MapPost("/folios/{id:guid}/charges", async (Guid id, PostChargeRequest r, FrontOfficeService s, CancellationToken ct) => (await s.PostChargeAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.FolioPost);
        g.MapPost("/folios/{id:guid}/payments", async (Guid id, FolioPaymentRequest r, FrontOfficeService s, CancellationToken ct) => (await s.PaymentAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.FolioPost);
        g.MapPost("/folios/{id:guid}/refunds", async (Guid id, FolioPaymentRequest r, FrontOfficeService s, CancellationToken ct) => (await s.RefundAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.FolioAdjust);
        g.MapPost("/folios/{id:guid}/postings/{postingId:guid}/reverse", async (Guid id, Guid postingId, ReversePostingRequest r, FrontOfficeService s, CancellationToken ct) =>
            (await s.ReverseAsync(id, postingId, r, ct)).ToHttp()).RequireAuthorization(Permissions.FolioAdjust);
        g.MapPost("/folios/{id:guid}/adjustments", async (Guid id, AdjustmentRequest r, FrontOfficeService s, CancellationToken ct) => (await s.AdjustAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.FolioAdjust);
        g.MapPost("/folios/{id:guid}/transfers", async (Guid id, TransferRequest r, FrontOfficeService s, CancellationToken ct) => (await s.TransferAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.FolioTransfer);

        // Night audit and front-office cash
        g.MapGet("/night-audit/preview", async (NightAuditService s, CancellationToken ct) => Results.Ok(await s.PreviewAsync(ct))).RequireAuthorization(Permissions.NightAudit);
        g.MapPost("/night-audit/run", async (NightAuditService s, CancellationToken ct) => (await s.RunAsync(ct)).ToHttp()).RequireAuthorization(Permissions.NightAudit);
        g.MapGet("/night-audits", async (int? take, NightAuditService s, CancellationToken ct) => Results.Ok(await s.ListAsync(take ?? 60, ct))).RequireAuthorization(V);
        g.MapGet("/night-audits/{date}", async (DateOnly date, NightAuditService s, CancellationToken ct) => await s.GetAsync(date, ct) is { } r ? Results.Ok(r) : Results.NotFound()).RequireAuthorization(V);
        g.MapGet("/reports/cashier", async (DateOnly? from, DateOnly? to, NightAuditService s, IClock clock, CancellationToken ct) =>
        {
            var today = DateOnly.FromDateTime(clock.Now.DateTime);
            var f = from ?? today; var t = to ?? f;
            if (Math.Abs(t.DayNumber - f.DayNumber) > 400) return Results.BadRequest(new { error = "Choose at most 400 days." });
            return Results.Ok(await s.CashierAsync(f, t, ct));
        }).RequireAuthorization(Permissions.ReportsFinancial);

        // City ledger
        g.MapGet("/invoices", async (Guid? corporateAccountId, bool? open, InvoiceService s, CancellationToken ct) => Results.Ok(await s.ListAsync(corporateAccountId, open ?? false, ct))).RequireAuthorization(V);
        g.MapGet("/invoices/{id:guid}", async (Guid id, InvoiceService s, CancellationToken ct) => await s.GetAsync(id, ct) is { } r ? Results.Ok(r) : Results.NotFound()).RequireAuthorization(V);
        g.MapPost("/invoices/{id:guid}/payments", async (Guid id, InvoicePaymentRequest r, InvoiceService s, CancellationToken ct) => (await s.PayAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.FolioPost);
        g.MapPost("/invoices/{id:guid}/void", async (Guid id, VoidInvoiceRequest r, InvoiceService s, CancellationToken ct) => (await s.VoidAsync(id, r.Reason, ct)).ToHttp()).RequireAuthorization(Permissions.FolioAdjust);
        g.MapGet("/corporate-balances", async (InvoiceService s, CancellationToken ct) => Results.Ok(await s.BalancesAsync(ct))).RequireAuthorization(V);
    }
}
