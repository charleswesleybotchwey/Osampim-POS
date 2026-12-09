using Osampim.Modules.Inventory.Domain;

namespace Osampim.Modules.Inventory.Dtos;

public sealed record LocationDto(Guid Id, Guid BranchId, string Code, string Name, LocationKind Kind, Guid? OutletId, bool IsDefault, bool IsActive);
public sealed record SaveLocationRequest(string Code, string Name, LocationKind Kind, Guid? OutletId, bool IsDefault = false, bool IsActive = true, Guid? BranchId = null);

public sealed record ItemUnitDto(string Name, decimal Factor);
public sealed record ReorderLevelDto(Guid LocationId, decimal Min, decimal Reorder, decimal Max);
public sealed record ItemDto(Guid Id, string Sku, string Name, string? Group, string BaseUnit, CostingMethod Costing, bool TrackBatches, bool TrackExpiry, Guid? ProductId,
    string? Barcode, decimal LastCost, bool IsActive, IReadOnlyList<ItemUnitDto> Units, IReadOnlyList<ReorderLevelDto> ReorderLevels, decimal TotalQty);
public sealed record SaveItemRequest(string Sku, string Name, string? Group, string BaseUnit, CostingMethod Costing, bool TrackBatches, bool TrackExpiry, Guid? ProductId,
    string? Barcode, decimal? LastCost, bool IsActive, List<ItemUnitDto>? Units, List<ReorderLevelDto>? ReorderLevels);

public sealed record StockLineRequest(Guid ItemId, decimal Qty, string? Unit, decimal? UnitCost, string? Lot, DateOnly? Expiry);
public sealed record ReceiptRequest(Guid Id, Guid LocationId, string? Supplier, string? Reference, string? Notes, List<StockLineRequest> Lines);
/// <summary>Adjustment: Qty signed (+ found, − missing). Wastage/Damage/Expiry/Breakage: Qty positive = quantity lost. Opening: positive with cost.</summary>
public sealed record AdjustmentRequest(Guid Id, Guid LocationId, MovementKind Kind, string Reason, string? Notes, List<StockLineRequest> Lines);

public sealed record MovementDto(Guid Id, Guid ItemId, string Sku, string ItemName, string BaseUnit, Guid LocationId, string LocationName, MovementKind Kind, decimal Qty, decimal UnitCost,
    decimal Value, decimal BalanceAfter, string? Lot, DateOnly? Expiry, string RefType, Guid RefId, string? RefNumber, string? Reason, DateTimeOffset At, Guid? By);
public sealed record StockDocumentDto(Guid Id, string Number, DocumentType Type, MovementKind Kind, Guid LocationId, string LocationName, string? Supplier, string? Reference, string? Reason,
    string? Notes, decimal TotalValue, DateTimeOffset PostedAt, Guid? PostedBy, IReadOnlyList<MovementDto> Lines);

public sealed record StockRowDto(Guid ItemId, string Sku, string Name, string? Group, string BaseUnit, Guid LocationId, string LocationName, decimal Qty, decimal AvgCost, decimal Value,
    decimal? Min, decimal? Reorder, decimal? Max, string Status, DateOnly? NearestExpiry, IReadOnlyList<ItemUnitDto> Units);
public sealed record ExpiringDto(Guid ItemId, string Sku, string Name, Guid LocationId, string LocationName, string? Lot, DateOnly Expiry, decimal Qty, string BaseUnit);
public sealed record AlertsDto(IReadOnlyList<StockRowDto> LowStock, IReadOnlyList<ExpiringDto> Expiring, int NegativeCount);
public sealed record ValuationRowDto(Guid LocationId, string LocationName, int Items, decimal Value);
public sealed record ValuationDto(decimal Total, IReadOnlyList<ValuationRowDto> ByLocation, IReadOnlyList<StockRowDto> Items);

public sealed record TransferLineRequest(Guid ItemId, decimal Qty, string? Unit, string? Note);
public sealed record CreateTransferRequest(Guid Id, Guid FromLocationId, Guid ToLocationId, string? Notes, List<TransferLineRequest> Lines);
public sealed record TransferQtyRequest(Guid LineId, decimal Qty, string? Note);
public sealed record IssueTransferRequest(List<TransferQtyRequest>? Lines);
public sealed record ReceiveTransferRequest(List<TransferQtyRequest>? Lines, string? Notes);
public sealed record RejectRequest(string Reason);
public sealed record TransferLineDto(Guid Id, Guid ItemId, string Sku, string ItemName, string BaseUnit, decimal QtyRequested, decimal QtyIssued, decimal QtyReceived, decimal UnitCost, string? Note);
public sealed record TransferDto(Guid Id, string Number, Guid FromLocationId, string FromLocationName, Guid ToLocationId, string ToLocationName, TransferStatus Status, string? Notes,
    Guid? RequestedBy, DateTimeOffset RequestedAt, Guid? ApprovedBy, DateTimeOffset? ApprovedAt, Guid? IssuedBy, DateTimeOffset? IssuedAt, Guid? ReceivedBy, DateTimeOffset? ReceivedAt,
    string? RejectReason, IReadOnlyList<TransferLineDto> Lines, Guid FromBranchId = default, Guid ToBranchId = default, bool InterBranch = false);

public sealed record CreateCountRequest(Guid Id, Guid LocationId, string? Group, string? Notes);
public sealed record CountEntry(Guid LineId, decimal? CountedQty);
public sealed record SaveCountRequest(List<CountEntry> Lines);
public sealed record CountLineDto(Guid Id, Guid ItemId, string Sku, string ItemName, string? Group, string BaseUnit, decimal SystemQty, decimal? CountedQty, decimal? Variance, decimal UnitCost, decimal? VarianceValue);
public sealed record CountDto(Guid Id, string Number, Guid LocationId, string LocationName, string? Group, CountStatus Status, string? Notes, DateTimeOffset StartedAt,
    DateTimeOffset? SubmittedAt, DateTimeOffset? PostedAt, decimal VarianceValue, int LinesCounted, IReadOnlyList<CountLineDto> Lines);

public sealed record RecipeLineDto(Guid ItemId, string? Sku, string? ItemName, string? BaseUnit, decimal Qty, decimal YieldPct);
public sealed record RecipeDto(Guid? ProductId, Guid? ModifierId, IReadOnlyList<RecipeLineDto> Lines);
public sealed record SaveRecipeLine(Guid ItemId, decimal Qty, string? Unit, decimal YieldPct = 100m);
public sealed record SaveRecipeRequest(Guid? ProductId, Guid? ModifierId, List<SaveRecipeLine> Lines);

// ---- Sprint 1.5 reports ----
public sealed record QtyValue(decimal Qty, decimal Value);
/// <summary>Stock movement summary for one item over a period: opening + every bucket = closing.</summary>
public sealed record StockMovementSummaryRow(Guid ItemId, string Sku, string Name, string? Group, string BaseUnit,
    QtyValue Opening, QtyValue Received, QtyValue TransferIn, QtyValue TransferOut, QtyValue Sold, QtyValue Returned, QtyValue Adjusted, QtyValue Wasted, QtyValue Closing);
public sealed record StockMovementSummaryDto(DateOnly From, DateOnly To, Guid? LocationId, IReadOnlyList<StockMovementSummaryRow> Rows);
public sealed record ProductCostRow(Guid ProductId, decimal Qty, decimal Cost);
/// <summary>Cost of goods sold. TotalCost sums the per-product costs; StockIssued is the value the sale movements took out of stock (they match unless sales were posted before 1.5).</summary>
public sealed record CostOfSalesDto(DateOnly From, DateOnly To, Guid? OutletId, decimal TotalCost, decimal StockIssued, IReadOnlyList<ProductCostRow> Products);

// ---- Sprint 5.6: returnable bottles and crates ----
public sealed record ContainerDto(Guid Id, string Code, string Name, decimal DepositValue, bool IsActive, int SortOrder, int Holding);
public sealed record SaveContainerRequest(string Code, string Name, decimal DepositValue, bool IsActive, int SortOrder);
public sealed record ContainerMoveDto(Guid Id, Guid ContainerId, string ContainerName, string Supplier, string Kind, int Quantity, decimal DepositAmount, DateOnly Date, string? Reference,
    string? Note, string ByName, DateTimeOffset At, bool Voided);
public sealed record RecordContainerMoveRequest(Guid Id, Guid ContainerId, string Supplier, string Kind, int Quantity, decimal DepositAmount, DateOnly? Date, string? Reference, string? Note);
/// <summary>
/// Where one supplier stands on one returnable. Holding = received − returned − lost. DepositWithSupplier = paid − refunded.
/// DepositForHolding = what the supplier should be holding for what is still here; Difference (+) = the supplier holds more than that
/// (deposits to claim back, or lost ones already paid for), (−) = returnables here with no deposit paid.
/// </summary>
public sealed record ContainerBalanceDto(string Supplier, Guid ContainerId, string ContainerName, decimal DepositValue, int Received, int Returned, int Lost, int Holding,
    decimal DepositPaid, decimal DepositRefunded, decimal DepositWithSupplier, decimal DepositForHolding, decimal LostValue, decimal Difference);
public sealed record ContainerBoardDto(IReadOnlyList<ContainerDto> Containers, IReadOnlyList<ContainerBalanceDto> Balances, IReadOnlyList<ContainerMoveDto> Recent, IReadOnlyList<string> Suppliers,
    int Holding, decimal DepositWithSuppliers, decimal LostValue);
