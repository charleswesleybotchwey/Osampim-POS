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
    }
}
