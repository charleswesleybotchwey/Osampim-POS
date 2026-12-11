using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Inventory.Domain;
using Osampim.Modules.Inventory.Dtos;
using Osampim.Modules.Inventory.Persistence;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Inventory.Services;

public sealed class InventoryService
{
    private readonly InventoryDbContext _db;
    private readonly StockLedger _ledger;
    private readonly INumberSequences _numbers;
    private readonly ISettingsReader _settings;
    private readonly ICurrentUser _user;
    private readonly IClock _clock;

    public InventoryService(InventoryDbContext db, StockLedger ledger, INumberSequences numbers, ISettingsReader settings, ICurrentUser user, IClock clock, IOutletScope scope)
    {
        _db = db; _ledger = ledger; _numbers = numbers; _settings = settings; _user = user; _clock = clock; _scope = scope;
    }

    private readonly IOutletScope _scope;

    private Guid CompanyId => _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");

    private static Error ToError(InventoryException ex) => ex.Code switch
    {
        "not_found" => new Error("not_found", ex.Message),
        "conflict" or "insufficient_stock" => new Error("conflict", ex.Message),
        "forbidden" => Error.Forbidden(ex.Message),
        _ => new Error("validation", ex.Message)
    };

    private async Task<Result<T>> Run<T>(Func<Task<T>> action)
    {
        try { return await action(); }
        catch (InventoryException ex) { return ToError(ex); }
        catch (DbUpdateConcurrencyException) { return Error.Conflict("Stock changed on another device while saving. Please try again."); }
    }

    private async Task<bool> AllowNegativeAsync(Guid branchId, CancellationToken ct) =>
        string.Equals(await _settings.GetAsync(branchId, "inventory.allow_negative_stock", ct), "true", StringComparison.OrdinalIgnoreCase);

    private async Task<Location> LocationAsync(Guid id, CancellationToken ct)
    {
        var l = await _db.Locations.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct) ?? throw InventoryException.NotFound("Location");
        if (!l.IsActive) throw InventoryException.Validation($"{l.Name} is inactive.");
        if (_user.BranchId is not null && l.BranchId != _user.BranchId) throw InventoryException.NotFound("Location");
        if (await _scope.RestrictedToAsync(ct) is { } only && (l.OutletId is not { } o || !only.Contains(o))) throw InventoryException.NotFound("Location");
        return l;
    }

    private async Task<Dictionary<Guid, Item>> ItemsAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        var items = await _db.Items.Include(i => i.Units).Where(i => i.CompanyId == CompanyId && list.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var missing = list.FirstOrDefault(id => !items.ContainsKey(id));
        if (missing != Guid.Empty) throw InventoryException.NotFound($"Item {missing}");
        return items;
    }

    // ================= Locations =================

    public async Task<IReadOnlyList<LocationDto>> LocationsAsync(bool includeInactive, CancellationToken ct)
    {
        var q = _db.Locations.AsNoTracking().Where(l => l.CompanyId == CompanyId);
        if (_user.BranchId is not null) q = q.Where(l => l.BranchId == _user.BranchId);
        if (!includeInactive) q = q.Where(l => l.IsActive);
        if (await _scope.RestrictedToAsync(ct) is { } only) { var ids = only.ToList(); q = q.Where(l => l.OutletId != null && ids.Contains(l.OutletId.Value)); }
        return (await q.OrderByDescending(l => l.IsDefault).ThenBy(l => l.Name).ToListAsync(ct)).Select(l => ToDto(l)).ToList();
    }

    public Task<Result<LocationDto>> SaveLocationAsync(Guid? id, SaveLocationRequest req, CancellationToken ct) => Run(async () =>
    {
        var branchId = req.BranchId ?? _user.BranchId ?? throw InventoryException.Validation("Choose a branch.");
        if (string.IsNullOrWhiteSpace(req.Name)) throw InventoryException.Validation("Name the store.");
        var code = await Osampim.Shared.Codes.PickAsync(req.Code, req.Name, c => _db.Locations.IgnoreQueryFilters().AnyAsync(l => l.BranchId == branchId && l.Code == c && l.Id != id, ct));
        if (await _scope.RestrictedToAsync(ct) is not null) throw InventoryException.Forbidden("Vendors cannot change store locations.");
        Location loc;
        if (id is null)
        {
            if (await _db.Locations.AnyAsync(l => l.BranchId == branchId && l.Code == code, ct)) throw InventoryException.Conflict("Location code already exists.");
            loc = new Location { CompanyId = CompanyId, BranchId = branchId, Code = code };
            _db.Locations.Add(loc);
        }
        else loc = await _db.Locations.FirstOrDefaultAsync(l => l.Id == id && l.CompanyId == CompanyId, ct) ?? throw InventoryException.NotFound("Location");
        loc.Name = req.Name.Trim(); loc.Kind = req.Kind; loc.OutletId = req.OutletId; loc.IsActive = req.IsActive;
        if (req.OutletId is not null && await _db.Locations.AnyAsync(l => l.OutletId == req.OutletId && l.Id != loc.Id, ct))
            throw InventoryException.Conflict("Another location already serves that outlet.");
        if (req.IsDefault && !loc.IsDefault)
            await _db.Locations.Where(l => l.BranchId == loc.BranchId && l.IsDefault && l.Id != loc.Id).ExecuteUpdateAsync(s => s.SetProperty(l => l.IsDefault, false), ct);
        loc.IsDefault = req.IsDefault;
        await _db.SaveChangesAsync(ct);
        return ToDto(loc);
    });

    // ================= Items =================

    public async Task<PagedResult<ItemDto>> ItemsAsync(string? search, string? group, bool includeInactive, PageRequest pr, CancellationToken ct)
    {
        var q = _db.Items.AsNoTracking().Include(i => i.Units).Include(i => i.ReorderLevels).Where(i => i.CompanyId == CompanyId);
        if (!includeInactive) q = q.Where(i => i.IsActive);
        if (!string.IsNullOrWhiteSpace(group)) q = q.Where(i => i.Group == group);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var like = $"%{search.Trim()}%";
            q = q.Where(i => EF.Functions.ILike(i.Name, like) || EF.Functions.ILike(i.Sku, like) || i.Barcode == search.Trim());
        }
        var total = await q.LongCountAsync(ct);
        var items = await q.OrderBy(i => i.Group).ThenBy(i => i.Name).Skip(pr.Skip).Take(pr.Take).ToListAsync(ct);
        var ids = items.Select(i => i.Id).ToList();
        var qtys = await _db.StockLevels.AsNoTracking().Where(l => ids.Contains(l.ItemId)).GroupBy(l => l.ItemId).Select(g => new { g.Key, Qty = g.Sum(x => x.Qty) }).ToDictionaryAsync(x => x.Key, x => x.Qty, ct);
        return new PagedResult<ItemDto>(items.Select(i => ToDto(i, qtys.GetValueOrDefault(i.Id))).ToList(), pr.Page, pr.Take, total);
    }

    public async Task<IReadOnlyList<string>> GroupsAsync(CancellationToken ct) =>
        await _db.Items.AsNoTracking().Where(i => i.CompanyId == CompanyId && i.Group != null).Select(i => i.Group!).Distinct().OrderBy(g => g).ToListAsync(ct);

    public Task<Result<ItemDto>> SaveItemAsync(Guid? id, SaveItemRequest req, CancellationToken ct) => Run(async () =>
    {
        if (string.IsNullOrWhiteSpace(req.Name) || string.IsNullOrWhiteSpace(req.BaseUnit)) throw InventoryException.Validation("Name and base unit are required.");
        var sku = await Osampim.Shared.Codes.PickAsync(req.Sku, req.Name, c => _db.Items.IgnoreQueryFilters().AnyAsync(i => i.CompanyId == CompanyId && i.Sku == c && i.Id != id, ct), 12);
        var units = (req.Units ?? new()).Where(u => !string.IsNullOrWhiteSpace(u.Name)).ToList();
        if (units.Any(u => u.Factor <= 0)) throw InventoryException.Validation("Unit factors must be positive.");
        if (units.Any(u => string.Equals(u.Name.Trim(), req.BaseUnit.Trim(), StringComparison.OrdinalIgnoreCase))) throw InventoryException.Validation("An alternative unit cannot have the base unit's name.");
        if (units.GroupBy(u => u.Name.Trim().ToLowerInvariant()).Any(g => g.Count() > 1)) throw InventoryException.Validation("Unit names must be unique.");

        Item item;
        if (id is null)
        {
            if (await _db.Items.AnyAsync(i => i.CompanyId == CompanyId && i.Sku == sku, ct)) throw InventoryException.Conflict("SKU already exists.");
            item = new Item { CompanyId = CompanyId, Sku = sku };
            _db.Items.Add(item);
        }
        else
        {
            item = await _db.Items.Include(i => i.Units).Include(i => i.ReorderLevels).FirstOrDefaultAsync(i => i.Id == id && i.CompanyId == CompanyId, ct) ?? throw InventoryException.NotFound("Item");
            if (!string.Equals(item.BaseUnit, req.BaseUnit.Trim(), StringComparison.OrdinalIgnoreCase) && await _db.StockMovements.AnyAsync(m => m.ItemId == item.Id, ct))
                throw InventoryException.Conflict("The base unit cannot change once the item has movements.");
        }
        if (req.ProductId is not null && await _db.Items.AnyAsync(i => i.ProductId == req.ProductId && i.Id != item.Id, ct))
            throw InventoryException.Conflict("Another item is already linked to that product.");

        item.Name = req.Name.Trim(); item.Group = string.IsNullOrWhiteSpace(req.Group) ? null : req.Group.Trim(); item.BaseUnit = req.BaseUnit.Trim().ToLowerInvariant();
        item.Costing = req.Costing; item.TrackBatches = req.TrackBatches; item.TrackExpiry = req.TrackExpiry; item.ProductId = req.ProductId;
        item.Barcode = string.IsNullOrWhiteSpace(req.Barcode) ? null : req.Barcode.Trim(); item.IsActive = req.IsActive;
        if (req.LastCost is not null && id is null) item.LastCost = req.LastCost.Value;

        item.Units.RemoveAll(u => units.All(n => !string.Equals(n.Name.Trim(), u.Name, StringComparison.OrdinalIgnoreCase)));
        foreach (var n in units)
        {
            var name = n.Name.Trim().ToLowerInvariant();
            var u = item.Units.FirstOrDefault(x => x.Name == name);
            if (u is null) item.Units.Add(new ItemUnit { Item = item, ItemId = item.Id, Name = name, Factor = n.Factor });
            else u.Factor = n.Factor;
        }
        var levels = (req.ReorderLevels ?? new()).Where(r => r.Min > 0 || r.Reorder > 0 || r.Max > 0).ToList();
        item.ReorderLevels.RemoveAll(r => levels.All(n => n.LocationId != r.LocationId));
        foreach (var n in levels)
        {
            var r = item.ReorderLevels.FirstOrDefault(x => x.LocationId == n.LocationId);
            if (r is null) item.ReorderLevels.Add(new ReorderLevel { Item = item, ItemId = item.Id, LocationId = n.LocationId, Min = n.Min, Reorder = n.Reorder, Max = n.Max });
            else { r.Min = n.Min; r.Reorder = n.Reorder; r.Max = n.Max; }
        }
        await _db.SaveChangesAsync(ct);
        var qty = await _db.StockLevels.Where(l => l.ItemId == item.Id).SumAsync(l => (decimal?)l.Qty, ct) ?? 0m;
        return ToDto(item, qty);
    });

    // ================= Stock =================

    public async Task<IReadOnlyList<StockRowDto>> StockAsync(Guid? locationId, string? search, string? group, bool belowReorderOnly, bool includeZero, CancellationToken ct)
    {
        var locations = await _db.Locations.AsNoTracking().Where(l => l.CompanyId == CompanyId && (_user.BranchId == null || l.BranchId == _user.BranchId)).ToDictionaryAsync(l => l.Id, ct);
        var locIds = locationId is null ? locations.Keys.ToList() : new List<Guid> { locationId.Value };
        var items = _db.Items.AsNoTracking().Include(i => i.Units).Include(i => i.ReorderLevels).Where(i => i.CompanyId == CompanyId && i.IsActive);
        if (!string.IsNullOrWhiteSpace(group)) items = items.Where(i => i.Group == group);
        if (!string.IsNullOrWhiteSpace(search)) { var like = $"%{search.Trim()}%"; items = items.Where(i => EF.Functions.ILike(i.Name, like) || EF.Functions.ILike(i.Sku, like) || i.Barcode == search.Trim()); }
        var itemList = await items.ToListAsync(ct);
        var itemIds = itemList.Select(i => i.Id).ToList();
        var levels = await _db.StockLevels.AsNoTracking().Where(l => itemIds.Contains(l.ItemId) && locIds.Contains(l.LocationId)).ToListAsync(ct);
        var today = DateOnly.FromDateTime(_clock.UtcNow.DateTime);
        var expiries = await _db.StockLayers.AsNoTracking().Where(l => itemIds.Contains(l.ItemId) && locIds.Contains(l.LocationId) && l.QtyRemaining > 0 && l.Expiry != null)
            .GroupBy(l => new { l.ItemId, l.LocationId }).Select(g => new { g.Key.ItemId, g.Key.LocationId, Expiry = g.Min(x => x.Expiry) }).ToListAsync(ct);

        var rows = new List<StockRowDto>();
        foreach (var item in itemList)
        {
            foreach (var locId in locIds)
            {
                if (!locations.TryGetValue(locId, out var loc)) continue;
                var level = levels.FirstOrDefault(l => l.ItemId == item.Id && l.LocationId == locId);
                var reorder = item.ReorderLevels.FirstOrDefault(r => r.LocationId == locId);
                if (level is null && reorder is null && !(includeZero && locationId is not null)) continue;
                var qty = level?.Qty ?? 0m;
                var status = qty < 0 ? "negative" : qty == 0 ? "out" : reorder is not null && qty <= reorder.Reorder ? "low" : reorder is not null && reorder.Max > 0 && qty > reorder.Max ? "over" : "ok";
                if (belowReorderOnly && status is not ("low" or "out" or "negative")) continue;
                if (belowReorderOnly && status == "out" && reorder is null) continue;
                rows.Add(new StockRowDto(item.Id, item.Sku, item.Name, item.Group, item.BaseUnit, locId, loc.Name, qty, level?.AvgCost ?? item.LastCost, level?.Value ?? 0m,
                    reorder?.Min, reorder?.Reorder, reorder?.Max, status, expiries.FirstOrDefault(e => e.ItemId == item.Id && e.LocationId == locId)?.Expiry,
                    item.Units.OrderBy(u => u.Factor).Select(u => new ItemUnitDto(u.Name, u.Factor)).ToList()));
            }
        }
        return rows.OrderBy(r => r.LocationName).ThenBy(r => r.Group).ThenBy(r => r.Name).ToList();
    }

    public async Task<AlertsDto> AlertsAsync(int expiryDays, CancellationToken ct)
    {
        var low = await StockAsync(null, null, null, belowReorderOnly: true, includeZero: false, ct);
        var horizon = DateOnly.FromDateTime(_clock.UtcNow.AddDays(expiryDays).DateTime);
        var locations = await _db.Locations.AsNoTracking().Where(l => l.CompanyId == CompanyId && (_user.BranchId == null || l.BranchId == _user.BranchId)).ToDictionaryAsync(l => l.Id, l => l.Name, ct);
        var locIds = locations.Keys.ToList();
        var layers = await _db.StockLayers.AsNoTracking().Where(l => l.CompanyId == CompanyId && locIds.Contains(l.LocationId) && l.QtyRemaining > 0 && l.Expiry != null && l.Expiry <= horizon)
            .OrderBy(l => l.Expiry).Take(200).ToListAsync(ct);
        var itemIds = layers.Select(l => l.ItemId).Distinct().ToList();
        var items = await _db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var expiring = layers.Where(l => items.ContainsKey(l.ItemId)).Select(l => new ExpiringDto(l.ItemId, items[l.ItemId].Sku, items[l.ItemId].Name, l.LocationId, locations[l.LocationId], l.Lot, l.Expiry!.Value, l.QtyRemaining, items[l.ItemId].BaseUnit)).ToList();
        var negative = await _db.StockLevels.AsNoTracking().CountAsync(l => l.CompanyId == CompanyId && locIds.Contains(l.LocationId) && l.Qty < 0, ct);
        return new AlertsDto(low.Where(r => r.Status != "negative").ToList(), expiring, negative);
    }

    public async Task<ValuationDto> ValuationAsync(Guid? locationId, CancellationToken ct)
    {
        var rows = (await StockAsync(locationId, null, null, false, false, ct)).Where(r => r.Qty != 0).ToList();
        // FIFO items are valued from their remaining cost layers.
        var fifoIds = await _db.Items.AsNoTracking().Where(i => i.CompanyId == CompanyId && i.Costing == CostingMethod.Fifo).Select(i => i.Id).ToListAsync(ct);
        if (fifoIds.Count > 0)
        {
            var layerValues = await _db.StockLayers.AsNoTracking().Where(l => fifoIds.Contains(l.ItemId) && l.QtyRemaining > 0)
                .GroupBy(l => new { l.ItemId, l.LocationId }).Select(g => new { g.Key.ItemId, g.Key.LocationId, Value = g.Sum(x => x.QtyRemaining * x.UnitCost) }).ToListAsync(ct);
            rows = rows.Select(r => fifoIds.Contains(r.ItemId) && r.Qty > 0
                ? r with { Value = CostingEngine.R4(layerValues.FirstOrDefault(v => v.ItemId == r.ItemId && v.LocationId == r.LocationId)?.Value ?? r.Value) } : r).ToList();
        }
        var byLocation = rows.GroupBy(r => new { r.LocationId, r.LocationName }).Select(g => new ValuationRowDto(g.Key.LocationId, g.Key.LocationName, g.Count(), Math.Round(g.Sum(r => r.Value), 2))).OrderBy(x => x.LocationName).ToList();
        return new ValuationDto(Math.Round(rows.Sum(r => r.Value), 2), byLocation, rows);
    }

    public async Task<PagedResult<MovementDto>> MovementsAsync(Guid? itemId, Guid? locationId, MovementKind? kind, DateTimeOffset? from, DateTimeOffset? to, PageRequest pr, CancellationToken ct)
    {
        var q = _db.StockMovements.AsNoTracking().Where(m => m.CompanyId == CompanyId);
        if (_user.BranchId is not null) q = q.Where(m => m.BranchId == _user.BranchId);
        if (itemId is not null) q = q.Where(m => m.ItemId == itemId);
        if (locationId is not null) q = q.Where(m => m.LocationId == locationId);
        if (kind is not null) q = q.Where(m => m.Kind == kind);
        if (from is not null) q = q.Where(m => m.At >= from);
        if (to is not null) q = q.Where(m => m.At <= to);
        var total = await q.LongCountAsync(ct);
        var rows = await q.OrderByDescending(m => m.At).Skip(pr.Skip).Take(pr.Take).ToListAsync(ct);
        return new PagedResult<MovementDto>(await MapMovementsAsync(rows, ct), pr.Page, pr.Take, total);
    }

    private async Task<List<MovementDto>> MapMovementsAsync(List<StockMovement> rows, CancellationToken ct)
    {
        var itemIds = rows.Select(r => r.ItemId).Distinct().ToList();
        var locIds = rows.Select(r => r.LocationId).Distinct().ToList();
        var items = await _db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var locs = await _db.Locations.AsNoTracking().Where(l => locIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Name, ct);
        return rows.Select(m => new MovementDto(m.Id, m.ItemId, items.GetValueOrDefault(m.ItemId)?.Sku ?? "", items.GetValueOrDefault(m.ItemId)?.Name ?? "?", items.GetValueOrDefault(m.ItemId)?.BaseUnit ?? "",
            m.LocationId, locs.GetValueOrDefault(m.LocationId) ?? "?", m.Kind, m.Qty, m.UnitCost, m.Value, m.BalanceAfter, m.Lot, m.Expiry, m.RefType, m.RefId, m.RefNumber, m.Reason, m.At, m.By)).ToList();
    }

    // ================= Receipts & adjustments =================

    public async Task<Result<StockDocumentDto>> ReceiveAsync(ReceiptRequest req, CancellationToken ct)
    {
        if (await _db.Documents.AnyAsync(d => d.Id == req.Id, ct)) return await DocumentAsync(req.Id, ct);
        return await Run(async () =>
        {
            if (req.Lines is null || req.Lines.Count == 0) throw InventoryException.Validation("Add at least one line.");
            var location = await LocationAsync(req.LocationId, ct);
            var items = await ItemsAsync(req.Lines.Select(l => l.ItemId), ct);
            var doc = new StockDocument(req.Id)
            {
                CompanyId = CompanyId, BranchId = location.BranchId, Type = DocumentType.Receipt, Kind = MovementKind.Receipt, LocationId = location.Id,
                Number = await _numbers.NextAsync(location.BranchId, "GRN", "GRN", ct), Supplier = req.Supplier?.Trim(), Reference = req.Reference?.Trim(), Notes = req.Notes,
                PostedAt = _clock.UtcNow, PostedBy = _user.UserId
            };
            _db.Documents.Add(doc);
            var r = new PostRef(CompanyId, location.BranchId, "doc", doc.Id, doc.Number, doc.Supplier is null ? "Goods received" : $"From {doc.Supplier}");
            foreach (var line in req.Lines)
            {
                var item = items[line.ItemId];
                var (qty, factor) = StockLedger.ToBase(item, line.Qty, line.Unit);
                if (item.TrackBatches && string.IsNullOrWhiteSpace(line.Lot)) throw InventoryException.Validation($"{item.Name} needs a batch/lot number.");
                if (item.TrackExpiry && line.Expiry is null) throw InventoryException.Validation($"{item.Name} needs an expiry date.");
                var unitCost = line.UnitCost is null ? item.LastCost : line.UnitCost.Value / factor;
                var m = await _ledger.ReceiveAsync(r, item, location.Id, qty, unitCost, line.Lot?.Trim(), line.Expiry, MovementKind.Receipt, ct);
                doc.TotalValue += m.Value;
            }
            doc.TotalValue = Math.Round(doc.TotalValue, 2);
            await _db.SaveChangesAsync(ct);
            return (await DocumentAsync(doc.Id, ct)).Value;
        });
    }

    private static readonly MovementKind[] LossKinds = { MovementKind.Wastage, MovementKind.Damage, MovementKind.Expiry, MovementKind.Breakage };

    public async Task<Result<StockDocumentDto>> AdjustAsync(AdjustmentRequest req, CancellationToken ct)
    {
        if (await _db.Documents.AnyAsync(d => d.Id == req.Id, ct)) return await DocumentAsync(req.Id, ct);
        return await Run(async () =>
        {
            if (req.Lines is null || req.Lines.Count == 0) throw InventoryException.Validation("Add at least one line.");
            if (string.IsNullOrWhiteSpace(req.Reason)) throw InventoryException.Validation("A reason is required.");
            if (req.Kind != MovementKind.Adjustment && req.Kind != MovementKind.Opening && req.Kind != MovementKind.PurchaseReturn && req.Kind != MovementKind.Issue && !LossKinds.Contains(req.Kind))
                throw InventoryException.Validation("Use Adjustment, Opening, Issue, Wastage, Damage, Expiry or Breakage.");
            var location = await LocationAsync(req.LocationId, ct);
            var items = await ItemsAsync(req.Lines.Select(l => l.ItemId), ct);
            var allowNegative = await AllowNegativeAsync(location.BranchId, ct);
            var doc = new StockDocument(req.Id)
            {
                CompanyId = CompanyId, BranchId = location.BranchId, Type = DocumentType.Adjustment, Kind = req.Kind, LocationId = location.Id,
                Number = req.Kind == MovementKind.PurchaseReturn ? await _numbers.NextAsync(location.BranchId, "RTN", "RTN", ct)
                    : req.Kind == MovementKind.Issue ? await _numbers.NextAsync(location.BranchId, "ISS", "ISS", ct) : await _numbers.NextAsync(location.BranchId, "ADJ", "ADJ", ct), Reason = req.Reason.Trim(), Notes = req.Notes, PostedAt = _clock.UtcNow, PostedBy = _user.UserId
            };
            _db.Documents.Add(doc);
            var r = new PostRef(CompanyId, location.BranchId, "doc", doc.Id, doc.Number, doc.Reason);
            foreach (var line in req.Lines)
            {
                var item = items[line.ItemId];
                var (qty, factor) = StockLedger.ToBase(item, line.Qty, line.Unit);
                if (qty == 0) continue;
                if ((LossKinds.Contains(req.Kind) || req.Kind == MovementKind.PurchaseReturn || req.Kind == MovementKind.Issue) && qty < 0) throw InventoryException.Validation("Enter losses and issues as positive quantities.");
                StockMovement m;
                if (req.Kind == MovementKind.Opening || (req.Kind == MovementKind.Adjustment && qty > 0))
                {
                    var level = await _ledger.LevelAsync(CompanyId, location.BranchId, item.Id, location.Id, ct);
                    var cost = line.UnitCost is not null ? line.UnitCost.Value / factor : level.AvgCost > 0 ? level.AvgCost : item.LastCost;
                    m = await _ledger.ReceiveAsync(r, item, location.Id, qty, cost, line.Lot, line.Expiry, req.Kind, ct);
                }
                else m = await _ledger.IssueAsync(r, item, location.Id, Math.Abs(qty), req.Kind, allowNegative, ct);
                doc.TotalValue += m.Value;
            }
            doc.TotalValue = Math.Round(doc.TotalValue, 2);
            await _db.SaveChangesAsync(ct);
            return (await DocumentAsync(doc.Id, ct)).Value;
        });
    }

    public async Task<Result<StockDocumentDto>> DocumentAsync(Guid id, CancellationToken ct)
    {
        var doc = await _db.Documents.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id && d.CompanyId == CompanyId, ct);
        if (doc is null) return Error.NotFound("Document");
        var moves = await _db.StockMovements.AsNoTracking().Where(m => m.RefType == "doc" && m.RefId == id).OrderBy(m => m.At).ToListAsync(ct);
        var loc = await _db.Locations.AsNoTracking().Where(l => l.Id == doc.LocationId).Select(l => l.Name).FirstOrDefaultAsync(ct) ?? "?";
        return new StockDocumentDto(doc.Id, doc.Number, doc.Type, doc.Kind, doc.LocationId, loc, doc.Supplier, doc.Reference, doc.Reason, doc.Notes, doc.TotalValue, doc.PostedAt, doc.PostedBy,
            await MapMovementsAsync(moves, ct));
    }

    public async Task<PagedResult<StockDocumentDto>> DocumentsAsync(DocumentType? type, DateTimeOffset? from, DateTimeOffset? to, PageRequest pr, CancellationToken ct)
    {
        var q = _db.Documents.AsNoTracking().Where(d => d.CompanyId == CompanyId);
        if (_user.BranchId is not null) q = q.Where(d => d.BranchId == _user.BranchId);
        if (type is not null) q = q.Where(d => d.Type == type);
        if (from is not null) q = q.Where(d => d.PostedAt >= from);
        if (to is not null) q = q.Where(d => d.PostedAt <= to);
        var total = await q.LongCountAsync(ct);
        var docs = await q.OrderByDescending(d => d.PostedAt).Skip(pr.Skip).Take(pr.Take).ToListAsync(ct);
        var locs = await _db.Locations.AsNoTracking().Where(l => l.CompanyId == CompanyId).ToDictionaryAsync(l => l.Id, l => l.Name, ct);
        return new PagedResult<StockDocumentDto>(docs.Select(d => new StockDocumentDto(d.Id, d.Number, d.Type, d.Kind, d.LocationId, locs.GetValueOrDefault(d.LocationId) ?? "?", d.Supplier, d.Reference,
            d.Reason, d.Notes, d.TotalValue, d.PostedAt, d.PostedBy, Array.Empty<MovementDto>())).ToList(), pr.Page, pr.Take, total);
    }

    // ================= Transfers =================

    public async Task<Result<TransferDto>> CreateTransferAsync(CreateTransferRequest req, CancellationToken ct)
    {
        if (await _db.Transfers.AnyAsync(t => t.Id == req.Id, ct)) return await TransferAsync(req.Id, ct);
        return await Run(async () =>
        {
            if (req.FromLocationId == req.ToLocationId) throw InventoryException.Validation("Choose two different locations.");
            if (req.Lines is null || req.Lines.Count == 0) throw InventoryException.Validation("Add at least one item.");
            // Sprint 5.1: one side may be another branch's store (a branch asks another for stock, or sends it).
            var from = await AnyLocationAsync(req.FromLocationId, ct);
            var to = await AnyLocationAsync(req.ToLocationId, ct);
            if (_user.BranchId is { } mine && from.BranchId != mine && to.BranchId != mine) throw InventoryException.Validation("One of the two stores must be in your branch.");
            if (!from.IsActive || !to.IsActive) throw InventoryException.Validation("Both stores must be in use.");
            var items = await ItemsAsync(req.Lines.Select(l => l.ItemId), ct);
            var t = new Transfer(req.Id)
            {
                CompanyId = CompanyId, BranchId = from.BranchId, ToBranchId = to.BranchId, FromLocationId = from.Id, ToLocationId = to.Id, Notes = req.Notes, RequestedBy = _user.UserId, RequestedAt = _clock.UtcNow,
                Number = await _numbers.NextAsync(from.BranchId, "TRF", "TRF", ct)
            };
            foreach (var l in req.Lines)
            {
                var (qty, _) = StockLedger.ToBase(items[l.ItemId], l.Qty, l.Unit);
                if (qty <= 0) throw InventoryException.Validation("Quantities must be positive.");
                t.Lines.Add(new TransferLine { Transfer = t, TransferId = t.Id, ItemId = l.ItemId, QtyRequested = qty, Note = l.Note });
            }
            _db.Transfers.Add(t);
            await _db.SaveChangesAsync(ct);
            return (await TransferAsync(t.Id, ct)).Value;
        });
    }

    public Task<Result<TransferDto>> ApproveTransferAsync(Guid id, CancellationToken ct) => Run(async () =>
    {
        var t = await LoadTransferAsync(id, ct);
        SupplyingBranch(t);
        if (t.Status != TransferStatus.Requested) throw InventoryException.Conflict($"Transfer is {t.Status}.");
        t.Status = TransferStatus.Approved; t.ApprovedBy = _user.UserId; t.ApprovedAt = _clock.UtcNow;
        await _db.SaveChangesAsync(ct);
        return (await TransferAsync(id, ct)).Value;
    });

    public Task<Result<TransferDto>> RejectTransferAsync(Guid id, string reason, CancellationToken ct) => Run(async () =>
    {
        if (string.IsNullOrWhiteSpace(reason)) throw InventoryException.Validation("A reason is required.");
        var t = await LoadTransferAsync(id, ct);
        SupplyingBranch(t);
        if (t.Status is not (TransferStatus.Requested or TransferStatus.Approved)) throw InventoryException.Conflict($"Transfer is {t.Status}.");
        t.Status = TransferStatus.Rejected; t.RejectReason = reason.Trim();
        await _db.SaveChangesAsync(ct);
        return (await TransferAsync(id, ct)).Value;
    });

    public Task<Result<TransferDto>> IssueTransferAsync(Guid id, IssueTransferRequest req, CancellationToken ct) => Run(async () =>
    {
        var t = await LoadTransferAsync(id, ct);
        if (t.Status == TransferStatus.Issued || t.Status == TransferStatus.Received) return (await TransferAsync(id, ct)).Value; // replay
        if (t.Status != TransferStatus.Approved) throw InventoryException.Conflict("The transfer must be approved before issuing.");
        SupplyingBranch(t);
        var outKind = IsInterBranch(t) ? MovementKind.BranchOut : MovementKind.TransferOut;
        var items = await ItemsAsync(t.Lines.Select(l => l.ItemId), ct);
        var allowNegative = await AllowNegativeAsync(t.BranchId, ct);
        var r = new PostRef(CompanyId, t.BranchId, "transfer", t.Id, t.Number, "Transfer out");
        foreach (var line in t.Lines)
        {
            var qty = req.Lines?.FirstOrDefault(x => x.LineId == line.Id)?.Qty ?? line.QtyRequested;
            if (qty < 0) throw InventoryException.Validation("Quantities cannot be negative.");
            line.QtyIssued = qty;
            if (qty == 0) continue;
            var m = await _ledger.IssueAsync(r, items[line.ItemId], t.FromLocationId, qty, outKind, allowNegative, ct);
            line.UnitCost = m.UnitCost;
        }
        t.Status = TransferStatus.Issued; t.IssuedBy = _user.UserId; t.IssuedAt = _clock.UtcNow;
        await _db.SaveChangesAsync(ct);
        return (await TransferAsync(id, ct)).Value;
    });

    public Task<Result<TransferDto>> ReceiveTransferAsync(Guid id, ReceiveTransferRequest req, CancellationToken ct) => Run(async () =>
    {
        var t = await LoadTransferAsync(id, ct);
        if (t.Status == TransferStatus.Received) return (await TransferAsync(id, ct)).Value; // replay
        if (t.Status != TransferStatus.Issued) throw InventoryException.Conflict("Only issued transfers can be received.");
        if (_user.BranchId is { } mine && mine != (t.ToBranchId ?? t.BranchId)) throw InventoryException.Forbidden("The receiving branch books this transfer in.");
        var inKind = IsInterBranch(t) ? MovementKind.BranchIn : MovementKind.TransferIn;
        var items = await ItemsAsync(t.Lines.Select(l => l.ItemId), ct);
        var toLoc = await LocationAsync(t.ToLocationId, ct);
        var r = new PostRef(CompanyId, toLoc.BranchId, "transfer", t.Id, t.Number, "Transfer in");
        foreach (var line in t.Lines.Where(l => l.QtyIssued > 0))
        {
            var entry = req.Lines?.FirstOrDefault(x => x.LineId == line.Id);
            var received = entry?.Qty ?? line.QtyIssued;
            if (received < 0 || received > line.QtyIssued) throw InventoryException.Validation("Received quantity must be between 0 and the issued quantity.");
            line.QtyReceived = received;
            if (entry?.Note is not null) line.Note = entry.Note;
            // Book the full issued quantity in, then write off any shortfall, so the loss is visible in the ledger.
            await _ledger.ReceiveAsync(r, items[line.ItemId], t.ToLocationId, line.QtyIssued, line.UnitCost, null, null, inKind, ct);
            if (received < line.QtyIssued)
                await _ledger.IssueAsync(r with { Reason = $"Transfer shortfall{(entry?.Note is null ? "" : ": " + entry.Note)}" }, items[line.ItemId], t.ToLocationId, line.QtyIssued - received, MovementKind.Wastage, true, ct);
        }
        t.Status = TransferStatus.Received; t.ReceivedBy = _user.UserId; t.ReceivedAt = _clock.UtcNow;
        if (!string.IsNullOrWhiteSpace(req.Notes)) t.Notes = string.IsNullOrWhiteSpace(t.Notes) ? req.Notes : $"{t.Notes}\n{req.Notes}";
        await _db.SaveChangesAsync(ct);
        return (await TransferAsync(id, ct)).Value;
    });

    public static bool IsInterBranch(Transfer t) => t.ToBranchId is { } to && to != t.BranchId;

    /// <summary>Approving, refusing and sending are for the branch the stock leaves (or head office).</summary>
    private void SupplyingBranch(Transfer t)
    {
        if (_user.BranchId is { } mine && mine != t.BranchId) throw InventoryException.Forbidden("The branch sending the stock approves and issues this transfer.");
    }

    /// <summary>A store anywhere in the company (for transfers between branches).</summary>
    private async Task<Location> AnyLocationAsync(Guid id, CancellationToken ct) =>
        await _db.Locations.FirstOrDefaultAsync(l => l.Id == id && l.CompanyId == CompanyId, ct) ?? throw InventoryException.NotFound("Location");

    /// <summary>Other branches' stores, to ask them for stock or send it to them.</summary>
    public async Task<IReadOnlyList<LocationDto>> OtherBranchLocationsAsync(CancellationToken ct)
    {
        var q = _db.Locations.AsNoTracking().Where(l => l.CompanyId == CompanyId && l.IsActive);
        if (_user.BranchId is { } mine) q = q.Where(l => l.BranchId != mine);
        return (await q.OrderBy(l => l.BranchId).ThenBy(l => l.Name).ToListAsync(ct)).Select(l => ToDto(l)).ToList();
    }

    private async Task<Transfer> LoadTransferAsync(Guid id, CancellationToken ct) =>
        await _db.Transfers.Include(t => t.Lines).FirstOrDefaultAsync(t => t.Id == id && t.CompanyId == CompanyId, ct) ?? throw InventoryException.NotFound("Transfer");

    public async Task<Result<TransferDto>> TransferAsync(Guid id, CancellationToken ct)
    {
        var t = await _db.Transfers.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (t is null) return Error.NotFound("Transfer");
        return (await MapTransfersAsync(new List<Transfer> { t }, ct))[0];
    }

    public async Task<PagedResult<TransferDto>> TransfersAsync(TransferStatus? status, Guid? locationId, PageRequest pr, CancellationToken ct)
    {
        var q = _db.Transfers.AsNoTracking().Include(t => t.Lines).Where(t => t.CompanyId == CompanyId);
        if (_user.BranchId is { } mine) q = q.Where(t => t.BranchId == mine || t.ToBranchId == mine);
        if (status is not null) q = q.Where(t => t.Status == status);
        if (locationId is not null) q = q.Where(t => t.FromLocationId == locationId || t.ToLocationId == locationId);
        var total = await q.LongCountAsync(ct);
        var rows = await q.OrderByDescending(t => t.RequestedAt).Skip(pr.Skip).Take(pr.Take).ToListAsync(ct);
        return new PagedResult<TransferDto>(await MapTransfersAsync(rows, ct), pr.Page, pr.Take, total);
    }

    private async Task<List<TransferDto>> MapTransfersAsync(List<Transfer> list, CancellationToken ct)
    {
        var itemIds = list.SelectMany(t => t.Lines).Select(l => l.ItemId).Distinct().ToList();
        var items = await _db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var locs = await _db.Locations.AsNoTracking().Where(l => l.CompanyId == CompanyId).ToDictionaryAsync(l => l.Id, l => l.Name, ct);
        return list.Select(t => new TransferDto(t.Id, t.Number, t.FromLocationId, locs.GetValueOrDefault(t.FromLocationId) ?? "?", t.ToLocationId, locs.GetValueOrDefault(t.ToLocationId) ?? "?",
            t.Status, t.Notes, t.RequestedBy, t.RequestedAt, t.ApprovedBy, t.ApprovedAt, t.IssuedBy, t.IssuedAt, t.ReceivedBy, t.ReceivedAt, t.RejectReason,
            t.Lines.Select(l => new TransferLineDto(l.Id, l.ItemId, items.GetValueOrDefault(l.ItemId)?.Sku ?? "", items.GetValueOrDefault(l.ItemId)?.Name ?? "?", items.GetValueOrDefault(l.ItemId)?.BaseUnit ?? "",
                l.QtyRequested, l.QtyIssued, l.QtyReceived, l.UnitCost, l.Note)).ToList(), t.BranchId, t.ToBranchId ?? t.BranchId, IsInterBranch(t))).ToList();
    }

    // ================= Counts =================

    public async Task<Result<CountDto>> CreateCountAsync(CreateCountRequest req, CancellationToken ct)
    {
        if (await _db.Counts.AnyAsync(c => c.Id == req.Id, ct)) return await CountAsync(req.Id, ct);
        return await Run(async () =>
        {
            var location = await LocationAsync(req.LocationId, ct);
            if (await _db.Counts.AnyAsync(c => c.LocationId == location.Id && (c.Status == CountStatus.Open || c.Status == CountStatus.Submitted), ct))
                throw InventoryException.Conflict($"A count is already in progress for {location.Name}.");
            var items = _db.Items.AsNoTracking().Where(i => i.CompanyId == CompanyId && i.IsActive);
            if (!string.IsNullOrWhiteSpace(req.Group)) items = items.Where(i => i.Group == req.Group);
            var list = await items.OrderBy(i => i.Group).ThenBy(i => i.Name).ToListAsync(ct);
            if (list.Count == 0) throw InventoryException.Validation("No items to count.");
            var ids = list.Select(i => i.Id).ToList();
            var levels = await _db.StockLevels.AsNoTracking().Where(l => l.LocationId == location.Id && ids.Contains(l.ItemId)).ToDictionaryAsync(l => l.ItemId, ct);
            var count = new StockCount(req.Id)
            {
                CompanyId = CompanyId, BranchId = location.BranchId, LocationId = location.Id, Group = req.Group, Notes = req.Notes, StartedAt = _clock.UtcNow,
                Number = await _numbers.NextAsync(location.BranchId, "CNT", "CNT", ct)
            };
            foreach (var i in list)
            {
                var lv = levels.GetValueOrDefault(i.Id);
                count.Lines.Add(new StockCountLine { StockCount = count, StockCountId = count.Id, ItemId = i.Id, SystemQty = lv?.Qty ?? 0m, UnitCost = lv?.AvgCost > 0 ? lv.AvgCost : i.LastCost });
            }
            _db.Counts.Add(count);
            await _db.SaveChangesAsync(ct);
            return (await CountAsync(count.Id, ct)).Value;
        });
    }

    public Task<Result<CountDto>> SaveCountAsync(Guid id, SaveCountRequest req, CancellationToken ct) => Run(async () =>
    {
        var c = await LoadCountAsync(id, ct);
        if (c.Status != CountStatus.Open) throw InventoryException.Conflict("Only open counts can be edited.");
        foreach (var e in req.Lines)
        {
            var line = c.Lines.FirstOrDefault(l => l.Id == e.LineId) ?? throw InventoryException.NotFound("Count line");
            if (e.CountedQty is < 0) throw InventoryException.Validation("Counted quantities cannot be negative.");
            line.CountedQty = e.CountedQty;
        }
        await _db.SaveChangesAsync(ct);
        return (await CountAsync(id, ct)).Value;
    });

    public Task<Result<CountDto>> SubmitCountAsync(Guid id, CancellationToken ct) => Run(async () =>
    {
        var c = await LoadCountAsync(id, ct);
        if (c.Status != CountStatus.Open) throw InventoryException.Conflict("Only open counts can be submitted.");
        if (c.Lines.All(l => l.CountedQty is null)) throw InventoryException.Validation("Enter at least one counted quantity.");
        c.Status = CountStatus.Submitted; c.SubmittedBy = _user.UserId; c.SubmittedAt = _clock.UtcNow;
        await _db.SaveChangesAsync(ct);
        return (await CountAsync(id, ct)).Value;
    });

    public Task<Result<CountDto>> ReopenCountAsync(Guid id, CancellationToken ct) => Run(async () =>
    {
        var c = await LoadCountAsync(id, ct);
        if (c.Status != CountStatus.Submitted) throw InventoryException.Conflict("Only submitted counts can be sent back.");
        c.Status = CountStatus.Open;
        await _db.SaveChangesAsync(ct);
        return (await CountAsync(id, ct)).Value;
    });

    public Task<Result<CountDto>> CancelCountAsync(Guid id, CancellationToken ct) => Run(async () =>
    {
        var c = await LoadCountAsync(id, ct);
        if (c.Status is CountStatus.Posted or CountStatus.Cancelled) throw InventoryException.Conflict($"Count is {c.Status}.");
        c.Status = CountStatus.Cancelled;
        await _db.SaveChangesAsync(ct);
        return (await CountAsync(id, ct)).Value;
    });

    /// <summary>Approves the count and posts one CountVariance movement per counted line: variance = counted − snapshot.</summary>
    public Task<Result<CountDto>> PostCountAsync(Guid id, CancellationToken ct) => Run(async () =>
    {
        var c = await LoadCountAsync(id, ct);
        if (c.Status == CountStatus.Posted) return (await CountAsync(id, ct)).Value;
        if (c.Status != CountStatus.Submitted) throw InventoryException.Conflict("Submit the count before posting.");
        var items = await ItemsAsync(c.Lines.Select(l => l.ItemId), ct);
        var r = new PostRef(CompanyId, c.BranchId, "count", c.Id, c.Number, "Stock count variance");
        decimal value = 0m;
        foreach (var line in c.Lines.Where(l => l.CountedQty is not null))
        {
            var delta = CostingEngine.R4(line.CountedQty!.Value - line.SystemQty);
            if (delta == 0) continue;
            var m = delta > 0
                ? await _ledger.ReceiveAsync(r, items[line.ItemId], c.LocationId, delta, line.UnitCost, null, null, MovementKind.CountVariance, ct)
                : await _ledger.IssueAsync(r, items[line.ItemId], c.LocationId, -delta, MovementKind.CountVariance, true, ct);
            value += m.Value;
        }
        c.VarianceValue = Math.Round(value, 2);
        c.Status = CountStatus.Posted; c.PostedBy = _user.UserId; c.PostedAt = _clock.UtcNow;
        await _db.SaveChangesAsync(ct);
        return (await CountAsync(id, ct)).Value;
    });

    private async Task<StockCount> LoadCountAsync(Guid id, CancellationToken ct) =>
        await _db.Counts.Include(c => c.Lines).FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == CompanyId, ct) ?? throw InventoryException.NotFound("Count");

    public async Task<Result<CountDto>> CountAsync(Guid id, CancellationToken ct)
    {
        var c = await _db.Counts.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (c is null) return Error.NotFound("Count");
        return (await MapCountsAsync(new List<StockCount> { c }, true, ct))[0];
    }

    public async Task<PagedResult<CountDto>> CountsAsync(CountStatus? status, PageRequest pr, CancellationToken ct)
    {
        var q = _db.Counts.AsNoTracking().Include(c => c.Lines).Where(c => c.CompanyId == CompanyId);
        if (_user.BranchId is not null) q = q.Where(c => c.BranchId == _user.BranchId);
        if (status is not null) q = q.Where(c => c.Status == status);
        var total = await q.LongCountAsync(ct);
        var rows = await q.OrderByDescending(c => c.StartedAt).Skip(pr.Skip).Take(pr.Take).ToListAsync(ct);
        return new PagedResult<CountDto>(await MapCountsAsync(rows, false, ct), pr.Page, pr.Take, total);
    }

    private async Task<List<CountDto>> MapCountsAsync(List<StockCount> list, bool withLines, CancellationToken ct)
    {
        var itemIds = withLines ? list.SelectMany(c => c.Lines).Select(l => l.ItemId).Distinct().ToList() : new List<Guid>();
        var items = await _db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var locs = await _db.Locations.AsNoTracking().Where(l => l.CompanyId == CompanyId).ToDictionaryAsync(l => l.Id, l => l.Name, ct);
        return list.Select(c => new CountDto(c.Id, c.Number, c.LocationId, locs.GetValueOrDefault(c.LocationId) ?? "?", c.Group, c.Status, c.Notes, c.StartedAt, c.SubmittedAt, c.PostedAt,
            c.Status == CountStatus.Posted ? c.VarianceValue : Math.Round(c.Lines.Where(l => l.CountedQty != null).Sum(l => (l.CountedQty!.Value - l.SystemQty) * l.UnitCost), 2),
            c.Lines.Count(l => l.CountedQty != null),
            withLines ? c.Lines.Select(l =>
            {
                var i = items.GetValueOrDefault(l.ItemId);
                decimal? variance = l.CountedQty is null ? null : l.CountedQty - l.SystemQty;
                return new CountLineDto(l.Id, l.ItemId, i?.Sku ?? "", i?.Name ?? "?", i?.Group, i?.BaseUnit ?? "", l.SystemQty, l.CountedQty, variance, l.UnitCost, variance is null ? null : Math.Round(variance.Value * l.UnitCost, 2));
            }).OrderBy(l => l.Group).ThenBy(l => l.ItemName).ToList() : Array.Empty<CountLineDto>())).ToList();
    }

    // ================= Recipes =================

    public async Task<RecipeDto> RecipeAsync(Guid? productId, Guid? modifierId, CancellationToken ct)
    {
        var lines = await _db.RecipeLines.AsNoTracking().Where(r => r.CompanyId == CompanyId && r.ProductId == productId && r.ModifierId == modifierId).ToListAsync(ct);
        var ids = lines.Select(l => l.ItemId).ToList();
        var items = await _db.Items.AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        return new RecipeDto(productId, modifierId, lines.Select(l => new RecipeLineDto(l.ItemId, items.GetValueOrDefault(l.ItemId)?.Sku, items.GetValueOrDefault(l.ItemId)?.Name, items.GetValueOrDefault(l.ItemId)?.BaseUnit, l.Qty, l.YieldPct)).ToList());
    }

    public async Task<IReadOnlyList<Guid>> ProductsWithRecipesAsync(CancellationToken ct) =>
        await _db.RecipeLines.AsNoTracking().Where(r => r.CompanyId == CompanyId && r.ProductId != null).Select(r => r.ProductId!.Value).Distinct().ToListAsync(ct);

    public Task<Result<RecipeDto>> SaveRecipeAsync(SaveRecipeRequest req, CancellationToken ct) => Run(async () =>
    {
        if ((req.ProductId is null) == (req.ModifierId is null)) throw InventoryException.Validation("Give either a product or a modifier.");
        var items = await ItemsAsync(req.Lines.Select(l => l.ItemId), ct);
        if (req.Lines.Any(l => l.Qty <= 0 || l.YieldPct <= 0 || l.YieldPct > 100)) throw InventoryException.Validation("Quantities must be positive and yield between 1 and 100%.");
        var existing = await _db.RecipeLines.Where(r => r.CompanyId == CompanyId && r.ProductId == req.ProductId && r.ModifierId == req.ModifierId).ToListAsync(ct);
        _db.RecipeLines.RemoveRange(existing);
        foreach (var l in req.Lines)
        {
            var (qty, _) = StockLedger.ToBase(items[l.ItemId], l.Qty, l.Unit);
            _db.RecipeLines.Add(new RecipeLine { CompanyId = CompanyId, ProductId = req.ProductId, ModifierId = req.ModifierId, ItemId = l.ItemId, Qty = qty, YieldPct = l.YieldPct });
        }
        await _db.SaveChangesAsync(ct);
        return await RecipeAsync(req.ProductId, req.ModifierId, ct);
    });

    // ================= mapping =================

    public static LocationDto ToDto(Location l) => new(l.Id, l.BranchId, l.Code, l.Name, l.Kind, l.OutletId, l.IsDefault, l.IsActive);
    public static ItemDto ToDto(Item i, decimal totalQty) => new(i.Id, i.Sku, i.Name, i.Group, i.BaseUnit, i.Costing, i.TrackBatches, i.TrackExpiry, i.ProductId, i.Barcode, i.LastCost, i.IsActive,
        i.Units.OrderBy(u => u.Factor).Select(u => new ItemUnitDto(u.Name, u.Factor)).ToList(), i.ReorderLevels.Select(r => new ReorderLevelDto(r.LocationId, r.Min, r.Reorder, r.Max)).ToList(), totalQty);
}
