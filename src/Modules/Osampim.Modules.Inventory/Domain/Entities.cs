using Osampim.Shared.Domain;

namespace Osampim.Modules.Inventory.Domain;

public enum CostingMethod { Average = 1, Fifo = 2 }
public enum LocationKind { MainStore = 1, OutletStore = 2, Kitchen = 3, Bar = 4, Housekeeping = 5, Vendor = 6, Other = 9 }
public enum MovementKind { Opening = 1, Receipt = 2, Issue = 3, TransferOut = 4, TransferIn = 5, Sale = 6, SaleReturn = 7, Adjustment = 8, Wastage = 9, Damage = 10, Expiry = 11, Breakage = 12, CountVariance = 13, PurchaseReturn = 14,
    /// <summary>Sprint 5.1: stock leaving for, or arriving from, another branch (valued through goods in transit).</summary>
    BranchOut = 15, BranchIn = 16 }
public enum DocumentType { Receipt = 1, Adjustment = 2 }
public enum TransferStatus { Requested = 1, Approved = 2, Issued = 3, Received = 4, Rejected = 5, Cancelled = 6 }
public enum CountStatus { Open = 1, Submitted = 2, Posted = 3, Cancelled = 4 }

/// <summary>A place stock lives: the main store, a bar store, the kitchen, housekeeping…</summary>
public sealed class Location : AuditableEntity, IBranchScoped
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public LocationKind Kind { get; set; }
    /// <summary>Sales in this outlet deduct from this location.</summary>
    public Guid? OutletId { get; set; }
    /// <summary>Fallback location of the branch (receipts default here; sales from outlets without a location deduct here).</summary>
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>A stockable thing. Quantities are always stored in the base unit (bottle, ml, kg, piece…).</summary>
public sealed class Item : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Group { get; set; }            // Beverages, Spirits, Dry goods, Toiletries, Cleaning…
    public string BaseUnit { get; set; } = "piece";
    public CostingMethod Costing { get; set; } = CostingMethod.Average;
    public bool TrackBatches { get; set; }
    public bool TrackExpiry { get; set; }
    /// <summary>Retail products sold 1:1 (a bottle of beer). Menu items use recipes instead.</summary>
    public Guid? ProductId { get; set; }
    public string? Barcode { get; set; }
    public decimal LastCost { get; set; }
    public bool IsActive { get; set; } = true;
    public List<ItemUnit> Units { get; set; } = new();
    public List<ReorderLevel> ReorderLevels { get; set; } = new();
}

/// <summary>Alternative unit: 1 Name = Factor base units (crate = 24 bottle; bottle = 750 ml).</summary>
public sealed class ItemUnit
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ItemId { get; set; }
    public Item Item { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public decimal Factor { get; set; }
}

public sealed class ReorderLevel
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ItemId { get; set; }
    public Item Item { get; set; } = null!;
    public Guid LocationId { get; set; }
    public decimal Min { get; set; }
    public decimal Reorder { get; set; }
    public decimal Max { get; set; }
}

/// <summary>Current quantity and average cost per item and location. A cache of the movement ledger, updated in the same transaction (xmin-guarded).</summary>
public sealed class StockLevel : Entity
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid ItemId { get; set; }
    public Guid LocationId { get; set; }
    public decimal Qty { get; set; }
    public decimal AvgCost { get; set; }
    public decimal Value { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>A receipt lot: cost layer for FIFO and the batch/expiry carrier for FEFO picking.</summary>
public sealed class StockLayer : Entity
{
    public Guid CompanyId { get; set; }
    public Guid ItemId { get; set; }
    public Guid LocationId { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public string? Lot { get; set; }
    public DateOnly? Expiry { get; set; }
    public decimal QtyIn { get; set; }
    public decimal QtyRemaining { get; set; }
    public decimal UnitCost { get; set; }
    public Guid? MovementId { get; set; }
}

/// <summary>Append-only ledger. Never updated or deleted; corrections are new movements.</summary>
public sealed class StockMovement : Entity, IBranchScoped
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid ItemId { get; set; }
    public Guid LocationId { get; set; }
    public MovementKind Kind { get; set; }
    public decimal Qty { get; set; }            // signed, base unit
    public decimal UnitCost { get; set; }
    public decimal Value { get; set; }          // signed
    public decimal BalanceAfter { get; set; }
    public Guid? LayerId { get; set; }
    public string? Lot { get; set; }
    public DateOnly? Expiry { get; set; }
    public string RefType { get; set; } = string.Empty;  // doc | transfer | count | sale | refund
    public Guid RefId { get; set; }
    public string? RefNumber { get; set; }
    public string? Reason { get; set; }
    public DateTimeOffset At { get; set; }
    public Guid? By { get; set; }
}

/// <summary>Goods received note or adjustment voucher; its movements carry RefType "doc".</summary>
/// <summary>
/// Cost of goods sold per product on a bill (or returned by a restocking refund, negative), written with the stock issue
/// so menu margins use the cost actually taken out of stock. Shared ingredients are split by each product's requirement.
/// </summary>
public sealed class SaleCost : Entity, IBranchScoped
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid OutletId { get; set; }
    public string RefType { get; set; } = string.Empty;   // sale | refund
    public Guid RefId { get; set; }
    public string? RefNumber { get; set; }
    public Guid ProductId { get; set; }
    public decimal Qty { get; set; }      // product units, negative for returns
    public decimal Cost { get; set; }     // negative for returns
    public DateTimeOffset At { get; set; }
}

public sealed class StockDocument : Entity, IBranchScoped
{
    public StockDocument() { }
    public StockDocument(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public DocumentType Type { get; set; }
    public MovementKind Kind { get; set; }
    public string Number { get; set; } = string.Empty;
    public Guid LocationId { get; set; }
    public string? Supplier { get; set; }
    public string? Reference { get; set; }
    public string? Reason { get; set; }
    public string? Notes { get; set; }
    public decimal TotalValue { get; set; }
    public DateTimeOffset PostedAt { get; set; }
    public Guid? PostedBy { get; set; }
}

public sealed class Transfer : AuditableEntity, IBranchScoped
{
    public Transfer() { }
    public Transfer(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    public Guid FromLocationId { get; set; }
    public Guid ToLocationId { get; set; }
    /// <summary>The receiving branch (the same as BranchId for a transfer inside one branch).</summary>
    public Guid? ToBranchId { get; set; }
    public TransferStatus Status { get; set; } = TransferStatus.Requested;
    public string? Notes { get; set; }
    public Guid? RequestedBy { get; set; }
    public DateTimeOffset RequestedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public Guid? IssuedBy { get; set; }
    public DateTimeOffset? IssuedAt { get; set; }
    public Guid? ReceivedBy { get; set; }
    public DateTimeOffset? ReceivedAt { get; set; }
    public string? RejectReason { get; set; }
    public List<TransferLine> Lines { get; set; } = new();
}

public sealed class TransferLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TransferId { get; set; }
    public Transfer Transfer { get; set; } = null!;
    public Guid ItemId { get; set; }
    public decimal QtyRequested { get; set; }
    public decimal QtyIssued { get; set; }
    public decimal QtyReceived { get; set; }
    public decimal UnitCost { get; set; }
    public string? Note { get; set; }
}

public sealed class StockCount : AuditableEntity, IBranchScoped
{
    public StockCount() { }
    public StockCount(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    public Guid LocationId { get; set; }
    public string? Group { get; set; }
    public CountStatus Status { get; set; } = CountStatus.Open;
    public string? Notes { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public Guid? SubmittedBy { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public Guid? PostedBy { get; set; }
    public DateTimeOffset? PostedAt { get; set; }
    public decimal VarianceValue { get; set; }
    public List<StockCountLine> Lines { get; set; } = new();
}

public sealed class StockCountLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid StockCountId { get; set; }
    public StockCount StockCount { get; set; } = null!;
    public Guid ItemId { get; set; }
    /// <summary>System quantity when the count started (the "freeze"). Variance = counted − snapshot.</summary>
    public decimal SystemQty { get; set; }
    public decimal? CountedQty { get; set; }
    public decimal UnitCost { get; set; }
}

/// <summary>Bill of materials: what one unit of a product (or one modifier) consumes. Qty in the item's base unit.</summary>
public sealed class RecipeLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid? ProductId { get; set; }
    public Guid? ModifierId { get; set; }
    public Guid ItemId { get; set; }
    public decimal Qty { get; set; }
    /// <summary>Usable yield %, e.g. 85 for meat trimmed; consumption = Qty / (Yield/100).</summary>
    public decimal YieldPct { get; set; } = 100m;
}

// ---- Sprint 5.6: returnable bottles and crates ----

/// <summary>A returnable the breweries and bottlers lend against a deposit: a crate of 24, a keg, a gas cylinder.</summary>
public sealed class ReturnableContainer : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    /// <summary>What the supplier charges for one that never comes back.</summary>
    public decimal DepositValue { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
}

/// <summary>
/// Returnables coming in full from a supplier (Received), going back empty (Returned), or broken and lost here (Lost).
/// DepositAmount is the money that moved with it: paid to the supplier on a receipt, given back by the supplier on a return.
/// </summary>
public sealed class ContainerMovement : Entity
{
    public ContainerMovement() { }
    public ContainerMovement(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid? BranchId { get; set; }
    public Guid ContainerId { get; set; }
    public string Supplier { get; set; } = string.Empty;
    public string Kind { get; set; } = ContainerKinds.Received;
    public int Quantity { get; set; }
    public decimal DepositAmount { get; set; }
    public DateOnly Date { get; set; }
    public string? Reference { get; set; }
    public string? Note { get; set; }
    public string ByName { get; set; } = string.Empty;
    public DateTimeOffset At { get; set; }
    public DateTimeOffset? VoidedAt { get; set; }
}

public static class ContainerKinds
{
    public const string Received = "Received", Returned = "Returned", Lost = "Lost";
    public static readonly string[] All = { Received, Returned, Lost };
}
