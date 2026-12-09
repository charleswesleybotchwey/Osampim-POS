namespace Osampim.Modules.Inventory.Contracts;

/// <summary>A product quantity already promised on open bills (not yet deducted from stock).</summary>
public sealed record PendingSale(Guid ProductId, decimal Qty, IReadOnlyList<Guid> ModifierIds);

/// <summary>How many more of each stock-tracked product an outlet can sell from the stock at its location (Inventory implements it).</summary>
public interface IStockAvailability
{
    /// <summary>Portions left per product after the pending sales are taken out. Products without a recipe or linked stock item are absent (not limited).</summary>
    Task<IReadOnlyDictionary<Guid, decimal>> PortionsAsync(Guid companyId, Guid branchId, Guid outletId, IReadOnlyList<Guid> productIds,
        IReadOnlyList<PendingSale> pending, CancellationToken ct);
}

/// <summary>Losses recorded per user (wastage, breakage, spillage) for staff performance reports.</summary>
public sealed record WastageByUser(Guid? UserId, int Entries, decimal Value);

public interface IWastageLedger
{
    Task<IReadOnlyList<WastageByUser>> ByUserAsync(Guid companyId, DateTimeOffset from, DateTimeOffset to, Guid? outletId, CancellationToken ct);
}

/// <summary>Net stock value moved in a window by movement kind (Receipt, Sale, Wastage…; signed, + into stock).</summary>
public sealed record StockValueByKind(string Kind, decimal Value);

/// <summary>Accounting's read of stock movements for the inventory journal (Inventory implements it).</summary>
public interface IStockLedger
{
    Task<IReadOnlyList<StockValueByKind>> ValuesAsync(Guid companyId, Guid branchId, DateTimeOffset from, DateTimeOffset to, CancellationToken ct);
    /// <summary>The first movement of the branch, so journals start there.</summary>
    Task<DateTimeOffset?> FirstMovementAsync(Guid companyId, Guid branchId, CancellationToken ct);
}

/// <summary>A stock item as procurement sees it.</summary>
public sealed record PurchaseItemInfo(Guid Id, string Sku, string Name, string BaseUnit, decimal LastCost, string? Group, bool TrackBatches, bool TrackExpiry, bool IsActive);
public sealed record PurchaseLocationInfo(Guid Id, Guid BranchId, string Code, string Name, string Kind, bool IsDefault);
/// <summary>Quantities are in the item's base unit; cost is per base unit.</summary>
public sealed record PurchaseStockLine(Guid ItemId, decimal Qty, decimal UnitCost, string? Lot = null, DateOnly? Expiry = null);
public sealed record PurchaseStockResult(Guid DocumentId, string Number, decimal Value);

/// <summary>Goods received from and returned to suppliers (procurement GRNs and returns). Inventory implements it; both calls are idempotent by document id.</summary>
public interface IPurchaseStock
{
    Task<IReadOnlyDictionary<Guid, PurchaseItemInfo>> ItemsAsync(IEnumerable<Guid> ids, CancellationToken ct);
    Task<IReadOnlyList<PurchaseItemInfo>> SearchAsync(string? search, int take, CancellationToken ct);
    Task<PurchaseLocationInfo?> LocationAsync(Guid id, CancellationToken ct);
    Task<Osampim.Shared.Results.Result<PurchaseStockResult>> ReceiveAsync(Guid documentId, Guid locationId, string supplier, string reference, IReadOnlyList<PurchaseStockLine> lines, CancellationToken ct);
    Task<Osampim.Shared.Results.Result<PurchaseStockResult>> ReturnAsync(Guid documentId, Guid locationId, string reason, IReadOnlyList<PurchaseStockLine> lines, CancellationToken ct);
    /// <summary>Issues stores to a department (maintenance parts, event supplies): an Issue movement at average cost; Value is the (positive) cost issued. Idempotent by document id.</summary>
    Task<Osampim.Shared.Results.Result<PurchaseStockResult>> IssueAsync(Guid documentId, Guid locationId, string reason, IReadOnlyList<PurchaseStockLine> lines, CancellationToken ct);
    Task<IReadOnlyList<PurchaseLocationInfo>> LocationsAsync(Guid branchId, CancellationToken ct);
}

/// <summary>Sprint 5.2 — one stock item at a branch: on hand, what went out over the window (sales, issues and losses; not transfers), reorder points, and what is on order.</summary>
public sealed record StockOutlookItem(Guid ItemId, string Sku, string Name, string? Group, string BaseUnit, decimal OnHand, decimal UsedInWindow, int WindowDays,
    decimal ReorderLevel, decimal MaxLevel, decimal OnOrder, decimal LastCost);

/// <summary>Inventory implements it; no signed-in user needed.</summary>
public interface IStockOutlook
{
    Task<IReadOnlyList<StockOutlookItem>> OutlookAsync(Guid companyId, Guid branchId, DateTimeOffset nowUtc, int windowDays, CancellationToken ct);
}

/// <summary>A purchase-order line still to arrive, in the order's unit.</summary>
public sealed record OpenOrderLine(Guid ItemId, string Unit, decimal QtyOutstanding);

/// <summary>Procurement implements it (purchase orders approved and not fully received).</summary>
public interface IOpenOrders
{
    Task<IReadOnlyList<OpenOrderLine>> OpenLinesAsync(Guid companyId, Guid branchId, CancellationToken ct);
}
