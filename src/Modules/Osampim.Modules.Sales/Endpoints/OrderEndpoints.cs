using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Osampim.Modules.Sales.Domain;
using Osampim.Modules.Sales.Dtos;
using Osampim.Modules.Sales.Services;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Sales.Endpoints;

public static class OrderEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/orders").WithTags("Sales");
        app.MapGet("/api/pos/rooms", async (OrderService svc, CancellationToken ct) => Results.Ok(await svc.ChargeableRoomsAsync(ct))).WithTags("Sales").RequireAuthorization(Permissions.PosRoomCharge);

        g.MapGet("/", async (Guid? outletId, OrderStatus? status, DateTimeOffset? from, DateTimeOffset? to, string? search, int? page, int? pageSize, OrderService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListAsync(outletId, status, from, to, search, new PageRequest(page ?? 1, pageSize ?? 50), ct)))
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
    }
}
