using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Osampim.Modules.Sales.Domain;
using Osampim.Modules.Sales.Dtos;
using Osampim.Modules.Sales.Services;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Sales.Endpoints;

public static class CashSessionEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/cash-sessions").WithTags("Cash sessions");

        g.MapGet("/current", async (CashSessionService svc, CancellationToken ct) =>
        {
            var s = await svc.FindOpenAsync(false, ct);
            return s is null ? Results.NoContent() : Results.Ok(CashSessionService.ToDto(s));
        }).RequireAuthorization(Permissions.PosSell);

        g.MapGet("/", async (Guid? outletId, CashSessionStatus? status, DateTimeOffset? from, DateTimeOffset? to, int? page, int? pageSize, CashSessionService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListAsync(outletId, status, from, to, new PageRequest(page ?? 1, pageSize ?? 50), ct)))
            .RequireAuthorization(Permissions.PosSell);

        g.MapPost("/", async (OpenCashSessionRequest req, CashSessionService svc, CancellationToken ct) => (await svc.OpenAsync(req, ct)).ToHttp())
            .RequireAuthorization(Permissions.CashSessionOpen);

        g.MapPost("/{id:guid}/movements", async (Guid id, CashMovementRequest req, CashSessionService svc, CancellationToken ct) => (await svc.AddMovementAsync(id, req, ct)).ToHttp())
            .RequireAuthorization(Permissions.PosSell);

        g.MapPost("/{id:guid}/close", async (Guid id, CloseCashSessionRequest req, CashSessionService svc, CancellationToken ct) => (await svc.CloseAsync(id, req, ct)).ToHttp())
            .RequireAuthorization(Permissions.CashSessionClose);

        g.MapGet("/{id:guid}/report", async (Guid id, CashSessionService svc, CancellationToken ct) => (await svc.ReportAsync(id, ct)).ToHttp())
            .RequireAuthorization(Permissions.PosSell);
    }
}
