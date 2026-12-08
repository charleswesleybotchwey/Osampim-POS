using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Inventory.Domain;
using Osampim.Modules.Inventory.Persistence;
using Osampim.Shared.Abstractions;

namespace Osampim.Modules.Inventory.Services;

public sealed class InventoryException : Exception
{
    public string Code { get; }
    public InventoryException(string code, string message) : base(message) => Code = code;
    public static InventoryException Validation(string m) => new("validation", m);
    public static InventoryException NotFound(string what) => new("not_found", $"{what} was not found.");
    public static InventoryException Conflict(string m) => new("conflict", m);
    public static InventoryException Forbidden(string m) => new("forbidden", m);
}

/// <summary>Where a movement comes from: a document, transfer, count, sale or refund. At dates the movement (e.g. when an offline sale really closed); default now.</summary>
public sealed record PostRef(Guid CompanyId, Guid BranchId, string RefType, Guid RefId, string? RefNumber, string? Reason, DateTimeOffset? At = null);

/// <summary>
/// The only code that writes stock. Every change is a StockMovement plus an update of the StockLevel cache and cost layers,
/// all inside the caller's SaveChanges (one transaction). StockLevel rows are xmin-guarded, so two terminals changing the same
/// item at once cannot both win; the loser gets a concurrency error and retries.
/// </summary>
public sealed class StockLedger
{
    private readonly InventoryDbContext _db;
    private readonly IClock _clock;
    private readonly ICurrentUser _user;

    public StockLedger(InventoryDbContext db, IClock clock, ICurrentUser user) { _db = db; _clock = clock; _user = user; }

    public async Task<StockLevel> LevelAsync(Guid companyId, Guid branchId, Guid itemId, Guid locationId, CancellationToken ct)
    {
        var level = _db.StockLevels.Local.FirstOrDefault(l => l.ItemId == itemId && l.LocationId == locationId)
                    ?? await _db.StockLevels.FirstOrDefaultAsync(l => l.ItemId == itemId && l.LocationId == locationId, ct);
        if (level is null)
        {
            level = new StockLevel { CompanyId = companyId, BranchId = branchId, ItemId = itemId, LocationId = locationId, UpdatedAt = _clock.UtcNow };
            _db.StockLevels.Add(level);
        }
        return level;
    }

    public async Task<StockMovement> ReceiveAsync(PostRef r, Item item, Guid locationId, decimal qty, decimal unitCost, string? lot, DateOnly? expiry, MovementKind kind, CancellationToken ct)
    {
        if (qty <= 0) throw InventoryException.Validation($"Quantity for {item.Name} must be positive.");
        if (unitCost < 0) throw InventoryException.Validation($"Cost for {item.Name} cannot be negative.");
        var level = await LevelAsync(r.CompanyId, r.BranchId, item.Id, locationId, ct);
        var now = _clock.UtcNow;
        var at = r.At ?? now;

        level.AvgCost = CostingEngine.NewAverage(level.Qty, level.AvgCost, qty, unitCost);
        level.Qty = CostingEngine.R4(level.Qty + qty);
        level.Value = CostingEngine.R4(level.Qty * level.AvgCost);
        level.UpdatedAt = now;
        if (kind is MovementKind.Receipt or MovementKind.Opening) item.LastCost = CostingEngine.R4(unitCost);

        var movement = new StockMovement
        {
            CompanyId = r.CompanyId, BranchId = r.BranchId, ItemId = item.Id, LocationId = locationId, Kind = kind, Qty = qty, UnitCost = CostingEngine.R4(unitCost),
            Value = CostingEngine.R4(qty * unitCost), BalanceAfter = level.Qty, Lot = lot, Expiry = expiry, RefType = r.RefType, RefId = r.RefId, RefNumber = r.RefNumber,
            Reason = r.Reason, At = at, By = _user.UserId
        };
        var layer = new StockLayer
        {
            CompanyId = r.CompanyId, ItemId = item.Id, LocationId = locationId, ReceivedAt = at, Lot = lot, Expiry = expiry, QtyIn = qty, QtyRemaining = qty,
            UnitCost = CostingEngine.R4(unitCost), MovementId = movement.Id
        };
        movement.LayerId = layer.Id;
        _db.StockLayers.Add(layer);
        _db.StockMovements.Add(movement);
        return movement;
    }

    /// <summary>Takes stock out. Returns the movement (Qty and Value negative). Throws when stock is insufficient and negatives are not allowed.</summary>
    public async Task<StockMovement> IssueAsync(PostRef r, Item item, Guid locationId, decimal qty, MovementKind kind, bool allowNegative, CancellationToken ct)
    {
        if (qty <= 0) throw InventoryException.Validation($"Quantity for {item.Name} must be positive.");
        var level = await LevelAsync(r.CompanyId, r.BranchId, item.Id, locationId, ct);
        if (!allowNegative && level.Qty + 0.00005m < qty)
            throw new InventoryException("insufficient_stock", $"Only {level.Qty:0.####} {item.BaseUnit} of {item.Name} in stock.");

        var stored = await _db.StockLayers.Where(l => l.ItemId == item.Id && l.LocationId == locationId && l.QtyRemaining > 0).ToListAsync(ct);
        var pending = _db.StockLayers.Local.Where(l => l.ItemId == item.Id && l.LocationId == locationId && l.QtyRemaining > 0 && stored.All(s => s.Id != l.Id));
        var layers = stored.Concat(pending)
            .OrderBy(l => item.TrackExpiry ? (l.Expiry ?? DateOnly.MaxValue) : DateOnly.MinValue)
            .ThenBy(l => l.ReceivedAt).ToList();

        var avg = level.AvgCost > 0 ? level.AvgCost : item.LastCost;
        var takes = CostingEngine.Consume(layers.Select(l => new LayerState(l.Id, l.QtyRemaining, l.UnitCost)).ToList(), qty, item.Costing, avg);
        foreach (var t in takes.Where(t => t.LayerId is not null))
        {
            var layer = layers.First(l => l.Id == t.LayerId);
            layer.QtyRemaining = CostingEngine.R4(layer.QtyRemaining - t.Qty);
        }
        var cost = CostingEngine.R4(takes.Sum(t => t.Qty * t.UnitCost));
        var now = _clock.UtcNow;
        level.Qty = CostingEngine.R4(level.Qty - qty);
        if (level.Qty > 0 && item.Costing == CostingMethod.Fifo)
        {
            var remaining = layers.Where(l => l.QtyRemaining > 0).ToList();
            var remQty = remaining.Sum(l => l.QtyRemaining);
            if (remQty > 0) level.AvgCost = CostingEngine.R4(remaining.Sum(l => l.QtyRemaining * l.UnitCost) / remQty);
        }
        level.Value = CostingEngine.R4(level.Qty * level.AvgCost);
        level.UpdatedAt = now;

        var single = takes.Count == 1 ? layers.FirstOrDefault(l => l.Id == takes[0].LayerId) : null;
        var movement = new StockMovement
        {
            CompanyId = r.CompanyId, BranchId = r.BranchId, ItemId = item.Id, LocationId = locationId, Kind = kind, Qty = -qty, UnitCost = qty == 0 ? 0 : CostingEngine.R4(cost / qty),
            Value = -cost, BalanceAfter = level.Qty, LayerId = single?.Id, Lot = single?.Lot, Expiry = single?.Expiry, RefType = r.RefType, RefId = r.RefId,
            RefNumber = r.RefNumber, Reason = r.Reason, At = r.At ?? now, By = _user.UserId
        };
        _db.StockMovements.Add(movement);
        return movement;
    }

    /// <summary>Converts a quantity in any of the item's units to its base unit. Returns (baseQty, factor).</summary>
    public static (decimal qty, decimal factor) ToBase(Item item, decimal qty, string? unit)
    {
        if (string.IsNullOrWhiteSpace(unit) || string.Equals(unit, item.BaseUnit, StringComparison.OrdinalIgnoreCase)) return (qty, 1m);
        var u = item.Units.FirstOrDefault(x => string.Equals(x.Name, unit, StringComparison.OrdinalIgnoreCase))
                ?? throw InventoryException.Validation($"{item.Name} has no unit '{unit}'.");
        return (CostingEngine.R4(qty * u.Factor), u.Factor);
    }
}
