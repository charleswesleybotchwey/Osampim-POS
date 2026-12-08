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
