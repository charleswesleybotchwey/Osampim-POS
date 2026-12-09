using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Osampim.Modules.Inventory.Domain;
using Osampim.Modules.Inventory.Dtos;
using Osampim.Modules.Inventory.Services;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Inventory.Endpoints;

public static class InventoryEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var reports = app.MapGroup("/api/reports/stock").WithTags("Reports");
        reports.MapGet("/movements", async (DateOnly? from, DateOnly? to, Guid? locationId, StockReportService s, Osampim.Shared.Abstractions.IClock clock, CancellationToken ct) =>
        {
            var (p, error) = Osampim.Shared.Reporting.ReportPeriod.Resolve(from, to, clock.UtcNow, clock.TimeZone);
            return p is null ? Results.Problem(error, statusCode: 400) : Results.Ok(await s.MovementSummaryAsync(p, locationId, ct));
        }).RequireAuthorization(Permissions.InventoryValuation);
        reports.MapGet("/cost-of-sales", async (DateOnly? from, DateOnly? to, Guid? outletId, StockReportService s, Osampim.Shared.Abstractions.IClock clock, CancellationToken ct) =>
        {
            var (p, error) = Osampim.Shared.Reporting.ReportPeriod.Resolve(from, to, clock.UtcNow, clock.TimeZone);
            return p is null ? Results.Problem(error, statusCode: 400) : Results.Ok(await s.CostOfSalesAsync(p, outletId, ct));
        }).RequireAuthorization(Permissions.ReportsFinancial);

        var g = app.MapGroup("/api/inventory").WithTags("Inventory");
        PageRequest P(int? page, int? size, int def = 100) => new(page ?? 1, size ?? def);

        // Locations
        g.MapGet("/locations", async (bool? includeInactive, InventoryService s, CancellationToken ct) => Results.Ok(await s.LocationsAsync(includeInactive == true, ct))).RequireAuthorization(Permissions.InventoryView);
        g.MapGet("/locations/other-branches", async (InventoryService s, CancellationToken ct) => Results.Ok(await s.OtherBranchLocationsAsync(ct))).RequireAuthorization(Permissions.InventoryView);
        g.MapPost("/locations", async (SaveLocationRequest r, InventoryService s, CancellationToken ct) => (await s.SaveLocationAsync(null, r, ct)).ToHttp()).RequireAuthorization(Permissions.InventoryManage);
        g.MapPut("/locations/{id:guid}", async (Guid id, SaveLocationRequest r, InventoryService s, CancellationToken ct) => (await s.SaveLocationAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.InventoryManage);

        // Items
        g.MapGet("/items", async (string? search, string? group, bool? includeInactive, int? page, int? pageSize, InventoryService s, CancellationToken ct) =>
            Results.Ok(await s.ItemsAsync(search, group, includeInactive == true, P(page, pageSize, 200), ct))).RequireAuthorization(Permissions.InventoryView);
        g.MapGet("/items/groups", async (InventoryService s, CancellationToken ct) => Results.Ok(await s.GroupsAsync(ct))).RequireAuthorization(Permissions.InventoryView);
        g.MapPost("/items", async (SaveItemRequest r, InventoryService s, CancellationToken ct) => (await s.SaveItemAsync(null, r, ct)).ToHttp()).RequireAuthorization(Permissions.InventoryManage);
        g.MapPut("/items/{id:guid}", async (Guid id, SaveItemRequest r, InventoryService s, CancellationToken ct) => (await s.SaveItemAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.InventoryManage);

        // Stock, alerts, valuation, ledger
        g.MapGet("/stock", async (Guid? locationId, string? search, string? group, bool? lowOnly, bool? includeZero, InventoryService s, CancellationToken ct) =>
            Results.Ok(await s.StockAsync(locationId, search, group, lowOnly == true, includeZero == true, ct))).RequireAuthorization(Permissions.InventoryView);
        g.MapGet("/alerts", async (int? expiryDays, InventoryService s, CancellationToken ct) => Results.Ok(await s.AlertsAsync(expiryDays ?? 30, ct))).RequireAuthorization(Permissions.InventoryView);
        g.MapGet("/valuation", async (Guid? locationId, InventoryService s, CancellationToken ct) => Results.Ok(await s.ValuationAsync(locationId, ct))).RequireAuthorization(Permissions.InventoryValuation);
        g.MapGet("/movements", async (Guid? itemId, Guid? locationId, MovementKind? kind, DateTimeOffset? from, DateTimeOffset? to, int? page, int? pageSize, InventoryService s, CancellationToken ct) =>
            Results.Ok(await s.MovementsAsync(itemId, locationId, kind, from, to, P(page, pageSize), ct))).RequireAuthorization(Permissions.InventoryView);

        // Documents
        g.MapGet("/documents", async (DocumentType? type, DateTimeOffset? from, DateTimeOffset? to, int? page, int? pageSize, InventoryService s, CancellationToken ct) =>
            Results.Ok(await s.DocumentsAsync(type, from, to, P(page, pageSize, 50), ct))).RequireAuthorization(Permissions.InventoryView);
        g.MapGet("/documents/{id:guid}", async (Guid id, InventoryService s, CancellationToken ct) => (await s.DocumentAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.InventoryView);
        g.MapPost("/receipts", async (ReceiptRequest r, InventoryService s, CancellationToken ct) => (await s.ReceiveAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.InventoryReceive);
        g.MapPost("/adjustments", async (AdjustmentRequest r, InventoryService s, CancellationToken ct) => (await s.AdjustAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.InventoryAdjust);
        // Bar and kitchen write-offs by product (recipe taken out of the outlet's stock).
        // Sprint 5.6: returnable bottles and crates
        g.MapGet("/returnables", async (CrateService s, CancellationToken ct) => Results.Ok(await s.BoardAsync(ct))).RequireAuthorization(Permissions.InventoryView);
        g.MapPost("/returnables", async (SaveContainerRequest r, CrateService s, CancellationToken ct) => (await s.SaveContainerAsync(null, r, ct)).ToHttp()).RequireAuthorization(Permissions.InventoryManage);
        g.MapPut("/returnables/{id:guid}", async (Guid id, SaveContainerRequest r, CrateService s, CancellationToken ct) => (await s.SaveContainerAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.InventoryManage);
        g.MapPost("/returnables/movements", async (RecordContainerMoveRequest r, CrateService s, CancellationToken ct) => (await s.RecordAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.InventoryReceive);
        g.MapPost("/returnables/movements/{id:guid}/void", async (Guid id, CrateService s, CancellationToken ct) => (await s.VoidAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.InventoryManage);
        g.MapPost("/wastage", async (ProductWastageRequest r, ProductWastageService s, CancellationToken ct) => (await s.RecordAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.BarWastage);

        // Transfers
        g.MapGet("/transfers", async (TransferStatus? status, Guid? locationId, int? page, int? pageSize, InventoryService s, CancellationToken ct) =>
            Results.Ok(await s.TransfersAsync(status, locationId, P(page, pageSize, 50), ct))).RequireAuthorization(Permissions.InventoryView);
        g.MapGet("/transfers/{id:guid}", async (Guid id, InventoryService s, CancellationToken ct) => (await s.TransferAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.InventoryView);
        g.MapPost("/transfers", async (CreateTransferRequest r, InventoryService s, CancellationToken ct) => (await s.CreateTransferAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.InventoryTransferRequest);
        g.MapPost("/transfers/{id:guid}/approve", async (Guid id, InventoryService s, CancellationToken ct) => (await s.ApproveTransferAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.InventoryTransferApprove);
        g.MapPost("/transfers/{id:guid}/reject", async (Guid id, RejectRequest r, InventoryService s, CancellationToken ct) => (await s.RejectTransferAsync(id, r.Reason, ct)).ToHttp()).RequireAuthorization(Permissions.InventoryTransferApprove);
        g.MapPost("/transfers/{id:guid}/issue", async (Guid id, IssueTransferRequest r, InventoryService s, CancellationToken ct) => (await s.IssueTransferAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.InventoryTransfer);
        g.MapPost("/transfers/{id:guid}/receive", async (Guid id, ReceiveTransferRequest r, InventoryService s, CancellationToken ct) => (await s.ReceiveTransferAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.InventoryTransferRequest);

        // Counts
        g.MapGet("/counts", async (CountStatus? status, int? page, int? pageSize, InventoryService s, CancellationToken ct) => Results.Ok(await s.CountsAsync(status, P(page, pageSize, 50), ct))).RequireAuthorization(Permissions.InventoryView);
        g.MapGet("/counts/{id:guid}", async (Guid id, InventoryService s, CancellationToken ct) => (await s.CountAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.InventoryView);
        g.MapPost("/counts", async (CreateCountRequest r, InventoryService s, CancellationToken ct) => (await s.CreateCountAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.InventoryCount);
        g.MapPut("/counts/{id:guid}", async (Guid id, SaveCountRequest r, InventoryService s, CancellationToken ct) => (await s.SaveCountAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.InventoryCount);
        g.MapPost("/counts/{id:guid}/submit", async (Guid id, InventoryService s, CancellationToken ct) => (await s.SubmitCountAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.InventoryCount);
        g.MapPost("/counts/{id:guid}/reopen", async (Guid id, InventoryService s, CancellationToken ct) => (await s.ReopenCountAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.InventoryCountApprove);
        g.MapPost("/counts/{id:guid}/post", async (Guid id, InventoryService s, CancellationToken ct) => (await s.PostCountAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.InventoryCountApprove);
        g.MapPost("/counts/{id:guid}/cancel", async (Guid id, InventoryService s, CancellationToken ct) => (await s.CancelCountAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.InventoryCountApprove);

        // Recipes
        g.MapGet("/recipes", async (Guid? productId, Guid? modifierId, InventoryService s, CancellationToken ct) => Results.Ok(await s.RecipeAsync(productId, modifierId, ct))).RequireAuthorization(Permissions.InventoryView);
        g.MapGet("/recipes/products", async (InventoryService s, CancellationToken ct) => Results.Ok(await s.ProductsWithRecipesAsync(ct))).RequireAuthorization(Permissions.InventoryView);
        g.MapPut("/recipes", async (SaveRecipeRequest r, InventoryService s, CancellationToken ct) => (await s.SaveRecipeAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.InventoryManage);
    }
}
