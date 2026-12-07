using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Osampim.Modules.Catalogue.Contracts;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Sales.Domain;
using Osampim.Modules.Sales.Dtos;
using Osampim.Modules.Sales.Services;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Sales.Endpoints;

public static class OrderEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/orders").WithTags("Sales");
        app.MapGet("/api/pos/rooms", async (OrderService svc, CancellationToken ct) => Results.Ok(await svc.ChargeableRoomsAsync(ct))).WithTags("Sales").RequireAuthorization(Permissions.PosRoomCharge);

        g.MapGet("/", async (Guid? outletId, OrderStatus? status, DateTimeOffset? from, DateTimeOffset? to, string? search, int? page, int? pageSize, OrderType? type, bool? activeDelivery,
            OrderService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListAsync(outletId, status, from, to, search, new PageRequest(page ?? 1, pageSize ?? 50), ct, type, activeDelivery)))
            .RequireAuthorization(Permissions.PosSell);

        g.MapGet("/{id:guid}", async (Guid id, OrderService svc, CancellationToken ct) =>
        {
            var dto = await svc.GetAsync(id, ct);
            return dto is null ? Results.NotFound() : Results.Ok(dto);
        }).RequireAuthorization(Permissions.PosSell);

        g.MapPut("/{id:guid}", async (Guid id, UpsertOrderRequest req, OrderService svc, CancellationToken ct) =>
            (await svc.UpsertAsync(id, req, ct)).ToHttp()).RequireAuthorization(Permissions.PosSell);

        g.MapPost("/{id:guid}/hold", async (Guid id, OrderService svc, CancellationToken ct) => (await svc.HoldAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.PosSell);
        g.MapPost("/{id:guid}/resume", async (Guid id, OrderService svc, CancellationToken ct) => (await svc.ResumeAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.PosSell);

        g.MapPost("/{id:guid}/void", async (Guid id, VoidOrderRequest req, OrderService svc, CancellationToken ct) =>
            (await svc.VoidAsync(id, req.Reason, ct)).ToHttp()).RequireAuthorization(Permissions.PosVoid);

        g.MapPost("/{id:guid}/pay", async (Guid id, PayOrderRequest req, OrderService svc, CancellationToken ct) =>
            (await svc.PayAsync(id, req, ct)).ToHttp()).RequireAuthorization(Permissions.PosSell);

        g.MapPost("/{id:guid}/convert", async (Guid id, OrderService svc, CancellationToken ct) =>
            (await svc.ConvertQuotationAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.PosSell);

        g.MapPost("/{id:guid}/refunds", async (Guid id, RefundRequest req, OrderService svc, CancellationToken ct) =>
            (await svc.RefundAsync(id, req, ct)).ToHttp()).RequireAuthorization(Permissions.PosRefund);

        app.MapPost("/api/payments/{id:guid}/reverse", async (Guid id, ReversePaymentRequest req, OrderService svc, CancellationToken ct) =>
            (await svc.ReversePaymentAsync(id, req.Reason, ct)).ToHttp()).RequireAuthorization(Permissions.PosRefund).WithTags("Sales");

        g.MapGet("/{id:guid}/receipt", async (Guid id, OrderService svc, CancellationToken ct) =>
        {
            var r = await svc.ReceiptAsync(id, ct);
            return r is null ? Results.NotFound() : Results.Ok(r);
        }).RequireAuthorization(Permissions.PosSell);

        // Sprint 2.3: restaurant service
        g.MapPost("/{id:guid}/table", async (Guid id, MoveTableRequest r, TableService t, CancellationToken ct) => (await t.MoveAsync(id, r.TableId, ct)).ToHttp()).RequireAuthorization(Permissions.PosSell);
        g.MapPost("/{id:guid}/waiter", async (Guid id, ChangeWaiterRequest r, TableService t, CancellationToken ct) => (await t.ChangeWaiterAsync(id, r.WaiterId, ct)).ToHttp()).RequireAuthorization(Permissions.PosSell);
        g.MapPost("/{id:guid}/transfer-lines", async (Guid id, TransferLinesRequest r, TableService t, CancellationToken ct) => (await t.TransferLinesAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.PosSell);
        g.MapPost("/{id:guid}/merge", async (Guid id, MergeRequest r, TableService t, CancellationToken ct) => (await t.MergeAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.PosSell);
        g.MapPost("/{id:guid}/bill-printed", async (Guid id, TableService t, CancellationToken ct) => (await t.BillPrintedAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.PosSell);
        g.MapPost("/{id:guid}/delivery", async (Guid id, DeliveryUpdateRequest r, TableService t, CancellationToken ct) => (await t.DeliveryAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.PosSell);

        var tables = app.MapGroup("/api/tables").WithTags("Tables");
        tables.MapGet("/plan", async (Guid outletId, TableService t, CancellationToken ct) => Results.Ok(await t.FloorPlanAsync(outletId, ct))).RequireAuthorization(Permissions.PosSell);
        tables.MapPut("/plan", async (Guid outletId, SaveFloorPlanRequest r, TableService t, CancellationToken ct) => (await t.SaveFloorPlanAsync(outletId, r, ct)).ToHttp()).RequireAuthorization(Permissions.TablesLayout);
        tables.MapGet("/board", async (Guid outletId, TableService t, CancellationToken ct) => Results.Ok(await t.BoardAsync(outletId, ct))).RequireAuthorization(Permissions.PosSell);
        tables.MapPost("/{id:guid}/clear", async (Guid id, TableService t, CancellationToken ct) => (await t.ClearAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.PosSell);
        tables.MapPut("/waiters", async (AssignWaiterRequest r, TableService t, CancellationToken ct) => (await t.AssignWaiterAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.TablesManage);
        app.MapGet("/api/pos/waiters", async (Guid? outletId, TableService t, CancellationToken ct) => Results.Ok(await t.WaitersAsync(outletId, ct))).WithTags("Tables").RequireAuthorization(Permissions.PosSell);
        app.MapGet("/api/pos/availability", async (Guid outletId, OrderService svc, IBranchDirectory branches, ICatalogueReader catalogue, ICurrentUser user, CancellationToken ct) =>
        {
            var outlet = (await branches.ListOutletsAsync(null, ct)).FirstOrDefault(o => o.OutletId == outletId);
            if (outlet is null) return Results.NotFound();
            var ids = (await catalogue.ListProductsAsync(user.CompanyId!.Value, ct)).Where(p => p.IsActive).Select(p => p.ProductId).ToList();
            var portions = await svc.AvailabilityAsync(outletId, outlet.BranchId, ids, null, ct);
            return Results.Ok(portions.Select(p => new ProductAvailabilityDto(p.Key, p.Value)));
        }).WithTags("Sales").RequireAuthorization(Permissions.PosSell);
        app.MapGet("/api/reports/sales/tips", async (DateOnly? from, DateOnly? to, Guid? outletId, TableService t, IClock clock, CancellationToken ct) =>
        {
            var today = DateOnly.FromDateTime(clock.Now.DateTime);
            var f = from ?? today; var e = to ?? f;
            if (Math.Abs(e.DayNumber - f.DayNumber) > 400) return Results.BadRequest(new { error = "Choose at most 400 days." });
            return Results.Ok(await t.TipsAsync(f, e, outletId, ct));
        }).WithTags("Reports").RequireAuthorization(Permissions.ReportsView);
    }
}
