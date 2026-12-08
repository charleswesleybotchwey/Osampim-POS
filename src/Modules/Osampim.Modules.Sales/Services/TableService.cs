using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Sales.Domain;
using Osampim.Modules.Sales.Dtos;
using Osampim.Modules.Sales.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Sales.Services;

/// <summary>
/// Restaurant service: floor plans (areas and tables), the live table board, waiter sections, and bill operations —
/// move to another table, hand to another waiter, split lines into a new bill or move them to another bill, merge bills,
/// pre-bill printing and delivery status.
/// </summary>
public sealed class TableService
{
    private readonly SalesDbContext _db;
    private readonly OrderService _orders;
    private readonly ICurrentUser _user;
    private readonly IClock _clock;
    private readonly IBranchDirectory _branches;
    private readonly IUserDirectory _users;
    private readonly INumberSequences _numbers;

    public TableService(SalesDbContext db, OrderService orders, ICurrentUser user, IClock clock, IBranchDirectory branches, IUserDirectory users, INumberSequences numbers)
    {
        _db = db; _orders = orders; _user = user; _clock = clock; _branches = branches; _users = users; _numbers = numbers;
    }

    private Guid CompanyId => _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");
    private static readonly OrderStatus[] Live = { OrderStatus.Open, OrderStatus.Held };

    private async Task<OutletInfo?> OutletAsync(Guid outletId, CancellationToken ct) =>
        (await _branches.ListOutletsAsync(null, ct)).FirstOrDefault(o => o.OutletId == outletId);

    // ================= floor plan =================

    public async Task<FloorPlanDto> FloorPlanAsync(Guid outletId, CancellationToken ct)
    {
        var areas = await _db.DiningAreas.AsNoTracking().Where(a => a.CompanyId == CompanyId && a.OutletId == outletId && a.IsActive).OrderBy(a => a.SortOrder).ThenBy(a => a.Name).ToListAsync(ct);
        var tables = await _db.DiningTables.AsNoTracking().Where(t => t.CompanyId == CompanyId && t.OutletId == outletId && t.IsActive).ToListAsync(ct);
        var names = await _users.GetNamesAsync(tables.Where(t => t.WaiterId != null).Select(t => t.WaiterId!.Value), ct);
        return new FloorPlanDto(outletId, areas.Select(a => new AreaDto(a.Id, a.OutletId, a.Name, a.SortOrder, a.IsActive)).ToList(),
            tables.OrderBy(t => t.Name.Length).ThenBy(t => t.Name).Select(t => ToDto(t, names)).ToList());
    }

    private static TableDto ToDto(DiningTable t, IReadOnlyDictionary<Guid, string> names) =>
        new(t.Id, t.OutletId, t.AreaId, t.Name, t.Seats, t.Shape, t.X, t.Y, t.Width, t.Height, t.WaiterId, t.WaiterId is { } w ? names.GetValueOrDefault(w) : null, t.NeedsClearing, t.IsActive);

    /// <summary>Saves the whole plan of an outlet: areas and tables upserted by id; those left out are retired (refused while a table has an open bill).</summary>
    public async Task<Result<FloorPlanDto>> SaveFloorPlanAsync(Guid outletId, SaveFloorPlanRequest req, CancellationToken ct)
    {
        var outlet = await OutletAsync(outletId, ct);
        if (outlet is null) return Error.NotFound("Outlet");
        if (req.Areas is null || req.Areas.Count == 0) return Error.Validation("Add at least one area (e.g. Main hall).");
        if (req.Areas.Any(a => string.IsNullOrWhiteSpace(a.Name))) return Error.Validation("Every area needs a name.");
        if (req.Tables.Any(t => string.IsNullOrWhiteSpace(t.Name))) return Error.Validation("Every table needs a name.");
        var dup = req.Tables.GroupBy(t => t.Name.Trim(), StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null) return Error.Validation($"Two tables are called {dup.Key}.");
        if (req.Tables.Any(t => req.Areas.All(a => a.Id != t.AreaId))) return Error.Validation("A table is placed in an area that is not on the plan.");
        if (req.Tables.Any(t => t.Seats is < 1 or > 50)) return Error.Validation("Seats must be between 1 and 50.");

        var areas = await _db.DiningAreas.Where(a => a.CompanyId == CompanyId && a.OutletId == outletId).ToListAsync(ct);
        var tables = await _db.DiningTables.Where(t => t.CompanyId == CompanyId && t.OutletId == outletId).ToListAsync(ct);
        var retiring = tables.Where(t => t.IsActive && req.Tables.All(r => r.Id != t.Id)).Select(t => t.Id).ToList();
        if (retiring.Count > 0)
        {
            var busy = await _db.Orders.Where(o => o.TableId != null && retiring.Contains(o.TableId.Value) && Live.Contains(o.Status)).Select(o => o.TableName).FirstOrDefaultAsync(ct);
            if (busy is not null) return Error.Conflict($"Table {busy} has an open bill; settle or move it before removing the table.");
        }
        if (await _db.DiningTables.AnyAsync(t => t.CompanyId == CompanyId && t.OutletId != outletId && req.Tables.Select(r => r.Id).Contains(t.Id), ct)
            || await _db.DiningAreas.AnyAsync(a => a.CompanyId == CompanyId && a.OutletId != outletId && req.Areas.Select(r => r.Id).Contains(a.Id), ct))
            return Error.Conflict("Those ids belong to another outlet's plan.");

        foreach (var a in areas.Where(a => req.Areas.All(r => r.Id != a.Id))) a.IsActive = false;
        foreach (var r in req.Areas)
        {
            var a = areas.FirstOrDefault(x => x.Id == r.Id);
            if (a is null) { a = new DiningArea(r.Id) { CompanyId = CompanyId, BranchId = outlet.BranchId, OutletId = outletId }; _db.DiningAreas.Add(a); }
            a.Name = r.Name.Trim(); a.SortOrder = r.SortOrder; a.IsActive = true;
        }
        foreach (var t in tables.Where(t => retiring.Contains(t.Id))) t.IsActive = false;
        foreach (var r in req.Tables)
        {
            var t = tables.FirstOrDefault(x => x.Id == r.Id);
            if (t is null) { t = new DiningTable(r.Id) { CompanyId = CompanyId, BranchId = outlet.BranchId, OutletId = outletId }; _db.DiningTables.Add(t); }
            t.AreaId = r.AreaId; t.Name = r.Name.Trim(); t.Seats = r.Seats; t.Shape = r.Shape; t.IsActive = true;
            t.X = Math.Clamp(r.X, 0, 1000); t.Y = Math.Clamp(r.Y, 0, 600); t.Width = Math.Clamp(r.Width, 40, 300); t.Height = Math.Clamp(r.Height, 40, 300);
        }
        await _db.SaveChangesAsync(ct);
        // Open bills follow a renamed table.
        foreach (var r in req.Tables)
            await _db.Orders.Where(o => o.TableId == r.Id && Live.Contains(o.Status) && o.TableName != r.Name.Trim())
                .ExecuteUpdateAsync(u => u.SetProperty(o => o.TableName, r.Name.Trim()), ct);
        return await FloorPlanAsync(outletId, ct);
    }

    // ================= live board =================

    public async Task<IReadOnlyList<TableStatusDto>> BoardAsync(Guid outletId, CancellationToken ct)
    {
        var tables = await _db.DiningTables.AsNoTracking().Where(t => t.CompanyId == CompanyId && t.OutletId == outletId && t.IsActive).ToListAsync(ct);
        var ids = tables.Select(t => t.Id).ToList();
        var bills = await _db.Orders.AsNoTracking().Where(o => o.TableId != null && ids.Contains(o.TableId.Value) && Live.Contains(o.Status))
            .Select(o => new { o.Id, TableId = o.TableId!.Value, o.Number, o.Total, o.AmountPaid, o.Covers, o.OpenedAt, o.WaiterId, o.BillPrintedAt, o.Version }).ToListAsync(ct);
        var names = await _users.GetNamesAsync(tables.Where(t => t.WaiterId != null).Select(t => t.WaiterId!.Value).Concat(bills.Where(b => b.WaiterId != null).Select(b => b.WaiterId!.Value)), ct);
        return tables.OrderBy(t => t.Name.Length).ThenBy(t => t.Name).Select(t =>
        {
            var mine = bills.Where(b => b.TableId == t.Id).OrderBy(b => b.OpenedAt).ToList();
            var dtos = mine.Select(b => new TableBillDto(b.Id, b.Number, b.Total, Math.Round(b.Total - b.AmountPaid, 2), b.Covers, b.OpenedAt, b.WaiterId,
                b.WaiterId is { } w ? names.GetValueOrDefault(w) : null, b.BillPrintedAt != null, b.Version)).ToList();
            var state = TableMath.State(mine.Count, mine.Count > 0 && mine.All(b => b.BillPrintedAt != null), t.NeedsClearing);
            var waiter = mine.FirstOrDefault()?.WaiterId ?? t.WaiterId;
            return new TableStatusDto(t.Id, t.Name, t.AreaId, t.Seats, state, waiter, waiter is { } x ? names.GetValueOrDefault(x) : null,
                mine.Sum(b => b.Covers), Math.Round(mine.Sum(b => b.Total), 2), mine.FirstOrDefault()?.OpenedAt, dtos);
        }).ToList();
    }

    public async Task<Result> ClearAsync(Guid tableId, CancellationToken ct)
    {
        var t = await _db.DiningTables.FirstOrDefaultAsync(x => x.Id == tableId && x.CompanyId == CompanyId, ct);
        if (t is null) return Result.Failure(Error.NotFound("Table"));
        t.NeedsClearing = false;
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> AssignWaiterAsync(AssignWaiterRequest req, CancellationToken ct)
    {
        if (req.TableIds is null || req.TableIds.Count == 0) return Result.Failure(Error.Validation("Choose tables."));
        var tables = await _db.DiningTables.Where(t => t.CompanyId == CompanyId && req.TableIds.Contains(t.Id)).ToListAsync(ct);
        foreach (var t in tables) t.WaiterId = req.WaiterId;
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<IReadOnlyList<WaiterDto>> WaitersAsync(Guid? outletId, CancellationToken ct)
    {
        Guid? branch = _user.BranchId;
        if (branch is null && outletId is { } o) branch = (await OutletAsync(o, ct))?.BranchId;
        return (await _users.WithPermissionAsync(Permissions.PosSell, branch, ct)).Select(u => new WaiterDto(u.Id, u.Name)).ToList();
    }

    // ================= bill operations =================

    private static bool HasPayments(Order o) => o.Payments.Any(p => p.Status == PaymentStatus.Confirmed && p.RefundId == null && p.ReversalOfId == null);

    private async Task<Result<Order>> LiveOrderAsync(Guid id, CancellationToken ct)
    {
        var o = await _orders.LoadAsync(id, ct);
        if (o is null) return Error.NotFound("Order");
        if (!Live.Contains(o.Status)) return Error.Conflict($"Bill {o.Number} is {o.Status.ToString().ToLowerInvariant()}.");
        return o;
    }

    private bool CanTouch(Order o) => o.WaiterId == _user.UserId || o.WaiterId is null || _user.Has(Permissions.TablesManage);

    public async Task<Result<OrderDto>> MoveAsync(Guid orderId, Guid tableId, CancellationToken ct)
    {
        var r = await LiveOrderAsync(orderId, ct);
        if (r.IsFailure) return r.Error;
        var o = r.Value;
        if (!CanTouch(o)) return Error.Forbidden("Only the bill's waiter or a supervisor can move it.");
        if (o.TableId == tableId) return OrderService.ToDto(o);
        var table = await _db.DiningTables.FirstOrDefaultAsync(t => t.Id == tableId && t.CompanyId == CompanyId && t.IsActive, ct);
        if (table is null || table.OutletId != o.OutletId) return Error.Validation("Choose a table in this outlet.");
        var from = o.TableId;
        o.TableId = table.Id; o.TableName = table.Name; o.Type = OrderType.DineIn; table.NeedsClearing = false; o.Version++;
        if (from is { } f && !await _db.Orders.AnyAsync(x => x.TableId == f && x.Id != o.Id && Live.Contains(x.Status), ct)
            && await _db.DiningTables.FirstOrDefaultAsync(t => t.Id == f, ct) is { } old) old.NeedsClearing = true;
        await _orders.RecalculateAsync(o, ct);
        await _db.SaveChangesAsync(ct);
        return OrderService.ToDto(o);
    }

    public async Task<Result<OrderDto>> ChangeWaiterAsync(Guid orderId, Guid waiterId, CancellationToken ct)
    {
        var r = await LiveOrderAsync(orderId, ct);
        if (r.IsFailure) return r.Error;
        var o = r.Value;
        if (o.WaiterId != _user.UserId && !_user.Has(Permissions.TablesManage)) return Error.Forbidden("Only the bill's waiter or a supervisor can hand it over.");
        o.WaiterId = waiterId; o.Version++;
        await _db.SaveChangesAsync(ct);
        return OrderService.ToDto(o);
    }

    public async Task<Result<OrderDto>> BillPrintedAsync(Guid orderId, CancellationToken ct)
    {
        var r = await LiveOrderAsync(orderId, ct);
        if (r.IsFailure) return r.Error;
        r.Value.BillPrintedAt ??= _clock.UtcNow; r.Value.Version++;
        await _db.SaveChangesAsync(ct);
        return OrderService.ToDto(r.Value);
    }

    public async Task<Result<OrderDto>> DeliveryAsync(Guid orderId, DeliveryUpdateRequest req, CancellationToken ct)
    {
        var o = await _orders.LoadAsync(orderId, ct);
        if (o is null) return Error.NotFound("Order");
        if (o.Type != OrderType.Delivery) return Error.Validation("This is not a delivery order.");
        if (o.Status is OrderStatus.Void or OrderStatus.Merged) return Error.Conflict("The order was cancelled.");
        if (req.Status == DeliveryStatus.Dispatched && string.IsNullOrWhiteSpace(req.RiderName ?? o.RiderName)) return Error.Validation("Who is delivering it?");
        if (!TableMath.CanAdvance(o.DeliveryStatus, req.Status)) return Error.Conflict($"A delivery that is {o.DeliveryStatus} cannot go to {req.Status}.");
        o.DeliveryStatus = req.Status;
        if (!string.IsNullOrWhiteSpace(req.RiderName)) o.RiderName = req.RiderName.Trim();
        if (req.Status == DeliveryStatus.Dispatched) o.DispatchedAt ??= _clock.UtcNow;
        if (req.Status == DeliveryStatus.Delivered) o.DeliveredAt ??= _clock.UtcNow;
        o.Version++;
        await _db.SaveChangesAsync(ct);
        return OrderService.ToDto(o);
    }

    /// <summary>Split: moves whole lines or part of a line's quantity to another open bill, or into a new bill (same table, type and waiter).</summary>
    public async Task<Result<TransferResultDto>> TransferLinesAsync(Guid orderId, TransferLinesRequest req, CancellationToken ct)
    {
        if (req.Lines is null || req.Lines.Count == 0) return Error.Validation("Choose the items to move.");
        if ((req.TargetOrderId is null) == (req.NewOrderId is null)) return Error.Validation("Move to an existing bill or to a new one.");
        // Replay: the new bill already exists with the moved lines.
        if (req.NewOrderId is { } replayId && await _db.Orders.AnyAsync(o => o.Id == replayId, ct))
        {
            var a = await _orders.LoadAsync(orderId, ct, tracking: false); var b = await _orders.LoadAsync(replayId, ct, tracking: false);
            if (a is not null && b is not null && req.Lines.All(l => b.Lines.Any(x => x.Id == l.NewLineId))) return new TransferResultDto(OrderService.ToDto(a), OrderService.ToDto(b));
            return Error.Conflict("That bill id is already in use.");
        }
        var r = await LiveOrderAsync(orderId, ct);
        if (r.IsFailure) return r.Error;
        var source = r.Value;
        if (!CanTouch(source)) return Error.Forbidden("Only the bill's waiter or a supervisor can split it.");
        if (HasPayments(source)) return Error.Conflict("Part of this bill is paid. Split before taking payment.");

        Order target;
        if (req.TargetOrderId is { } tid)
        {
            if (tid == orderId) return Error.Validation("Choose another bill.");
            var t = await LiveOrderAsync(tid, ct);
            if (t.IsFailure) return t.Error;
            target = t.Value;
            if (target.OutletId != source.OutletId) return Error.Validation("Both bills must be in the same outlet.");
            if (HasPayments(target)) return Error.Conflict($"Bill {target.Number} is part paid.");
            if (target.PriceLevel != source.PriceLevel) return Error.Conflict("The bills are on different price levels.");
        }
        else
        {
            Guid? tableId = req.TableId ?? source.TableId;
            string? tableName = source.TableName;
            if (req.TableId is { } newTable && newTable != source.TableId)
            {
                var table = await _db.DiningTables.FirstOrDefaultAsync(x => x.Id == newTable && x.CompanyId == CompanyId && x.IsActive, ct);
                if (table is null || table.OutletId != source.OutletId) return Error.Validation("Choose a table in this outlet.");
                tableName = table.Name; table.NeedsClearing = false;
            }
            target = new Order(req.NewOrderId!.Value)
            {
                CompanyId = source.CompanyId, BranchId = source.BranchId, OutletId = source.OutletId, TerminalId = _user.TerminalId,
                Number = await _numbers.NextAsync(source.BranchId, "ORD", "ORD", ct), OpenedAt = _clock.UtcNow, Type = source.Type, PriceLevel = source.PriceLevel,
                TableId = tableId, TableName = tableName, WaiterId = source.WaiterId, CustomerName = source.CustomerName, Notes = $"Split from {source.Number}",
                RoomNumber = source.RoomNumber, Status = OrderStatus.Open
            };
            _db.Orders.Add(target);
        }

        var moves = TableMath.PlanMoves(source.Lines.Where(l => !l.IsVoided).Select(l => (l.Id, l.Qty)).ToList(), req.Lines.Select(l => (l.LineId, l.Qty, l.NewLineId)).ToList());
        if (moves.IsFailure) return moves.Error;
        var sort = target.Lines.Count == 0 ? 0 : target.Lines.Max(l => l.SortOrder) + 1;
        foreach (var m in moves.Value)
        {
            var line = source.Lines.First(l => l.Id == m.LineId);
            var copy = new OrderLine(m.NewLineId)
            {
                Order = target, OrderId = target.Id, ProductId = line.ProductId, Sku = line.Sku, Name = line.Name, CategoryId = line.CategoryId, Station = line.Station,
                Qty = m.Qty, UnitPrice = line.UnitPrice, PriceLevel = line.PriceLevel, ModifiersTotal = line.ModifiersTotal, DiscountType = line.DiscountType,
                DiscountValue = line.DiscountType == DiscountType.Amount && line.Qty > 0 ? Math.Round(line.DiscountValue * m.Qty / line.Qty, 2) : line.DiscountValue,
                TaxExempt = line.TaxExempt, TrackStock = line.TrackStock, Notes = line.Notes, SortOrder = sort++,
                PromoName = line.PromoName, CompReason = line.CompReason, CompBy = line.CompBy,
                SentQty = Math.Min(m.Qty, line.SentQty)   // what the kitchen already has moves with the items
            };
            line.SentQty -= copy.SentQty;
            foreach (var mod in line.Modifiers) copy.Modifiers.Add(new OrderLineModifier { OrderLine = copy, OrderLineId = copy.Id, ModifierId = mod.ModifierId, Name = mod.Name, PriceDelta = mod.PriceDelta });
            target.Lines.Add(copy);
            if (m.Qty >= line.Qty) source.Lines.Remove(line);
            else
            {
                if (line.DiscountType == DiscountType.Amount) line.DiscountValue = Math.Round(line.DiscountValue - copy.DiscountValue, 2);
                line.Qty -= m.Qty;
            }
        }
        if (source.Lines.All(l => l.IsVoided))
        {
            // Everything moved: the old bill is folded into the target.
            source.Status = OrderStatus.Merged; source.MergedIntoId = target.Id; source.ClosedAt = _clock.UtcNow;
        }
        await _orders.RecalculateAsync(source, ct);
        await _orders.RecalculateAsync(target, ct);
        source.Version++; target.Version++;
        await _db.SaveChangesAsync(ct);
        return new TransferResultDto(OrderService.ToDto(source), OrderService.ToDto(target));
    }

    /// <summary>Merge: all lines of the other bills come onto this one; those bills end as Merged (not voided, not sales).</summary>
    public async Task<Result<OrderDto>> MergeAsync(Guid orderId, MergeRequest req, CancellationToken ct)
    {
        if (req.SourceOrderIds is null || req.SourceOrderIds.Count == 0) return Error.Validation("Choose the bills to merge.");
        var r = await LiveOrderAsync(orderId, ct);
        if (r.IsFailure) return r.Error;
        var target = r.Value;
        if (!CanTouch(target)) return Error.Forbidden("Only the bill's waiter or a supervisor can merge bills.");
        if (HasPayments(target)) return Error.Conflict($"Bill {target.Number} is part paid.");
        var sort = target.Lines.Count == 0 ? 0 : target.Lines.Max(l => l.SortOrder) + 1;
        foreach (var sid in req.SourceOrderIds.Distinct().Where(x => x != orderId))
        {
            var s = await _orders.LoadAsync(sid, ct);
            if (s is null) return Error.NotFound("Order");
            if (s.Status == OrderStatus.Merged && s.MergedIntoId == orderId) continue; // replay
            if (!Live.Contains(s.Status)) return Error.Conflict($"Bill {s.Number} is {s.Status.ToString().ToLowerInvariant()}.");
            if (s.OutletId != target.OutletId) return Error.Validation("Bills from another outlet cannot be merged.");
            if (HasPayments(s)) return Error.Conflict($"Bill {s.Number} is part paid.");
            if (s.PriceLevel != target.PriceLevel) return Error.Conflict($"Bill {s.Number} is on another price level.");
            foreach (var line in s.Lines.ToList())
            {
                // Lines change bill: same row, new parent (voided lines go too so the audit trail stays with the sale).
                line.Order = target; line.OrderId = target.Id; line.SortOrder = sort++;
                s.Lines.Remove(line); target.Lines.Add(line);
            }
            target.Covers += s.Covers;
            s.Status = OrderStatus.Merged; s.MergedIntoId = target.Id; s.ClosedAt = _clock.UtcNow; s.Version++;
            await _orders.RecalculateAsync(s, ct);
            if (s.TableId is { } st && st != target.TableId && !await _db.Orders.AnyAsync(x => x.TableId == st && x.Id != s.Id && Live.Contains(x.Status), ct)
                && await _db.DiningTables.FirstOrDefaultAsync(t => t.Id == st, ct) is { } freed) freed.NeedsClearing = true;
        }
        target.BillPrintedAt = null;
        await _orders.RecalculateAsync(target, ct);
        target.Version++;
        await _db.SaveChangesAsync(ct);
        return OrderService.ToDto(target);
    }

    // ================= tips =================

    public async Task<TipsReportDto> TipsAsync(DateOnly from, DateOnly to, Guid? outletId, CancellationToken ct)
    {
        if (to < from) (from, to) = (to, from);
        var tz = _clock.TimeZone;
        DateTimeOffset Start(DateOnly d) { var dt = d.ToDateTime(TimeOnly.MinValue); return new DateTimeOffset(dt, tz.GetUtcOffset(dt)).ToUniversalTime(); }
        var start = Start(from); var end = Start(to.AddDays(1));
        var q = _db.Payments.AsNoTracking().Where(p => p.CompanyId == CompanyId && p.Tip != 0 && p.ReceivedAt >= start && p.ReceivedAt < end && p.RefundId == null
            && (p.Status == PaymentStatus.Confirmed || p.ReversalOfId != null));
        if (outletId is not null) q = q.Where(p => p.Order.OutletId == outletId);
        else if (_user.BranchId is not null) q = q.Where(p => p.BranchId == _user.BranchId);
        var rows = await q.Select(p => new { p.Order.WaiterId, p.Method, p.Tip, Reversal = p.ReversalOfId != null }).ToListAsync(ct);
        var names = await _users.GetNamesAsync(rows.Where(r => r.WaiterId != null).Select(r => r.WaiterId!.Value), ct);
        var lines = rows.GroupBy(r => (r.WaiterId, r.Method)).Select(g => new TipLineDto(g.Key.WaiterId, g.Key.WaiterId is { } w ? names.GetValueOrDefault(w) ?? "Unknown" : "No waiter",
            g.Key.Method, g.Count(x => !x.Reversal), Math.Round(g.Sum(x => x.Tip), 2))).OrderBy(l => l.Waiter).ThenBy(l => l.Method).ToList();
        return new TipsReportDto(from, to, lines, Math.Round(lines.Sum(l => l.Amount), 2));
    }
}

/// <summary>Pure rules for table service (unit-tested).</summary>
public static class TableMath
{
    public static TableState State(int openBills, bool allBillsPrinted, bool needsClearing) =>
        openBills > 0 ? (allBillsPrinted ? TableState.Bill : TableState.Occupied) : needsClearing ? TableState.Dirty : TableState.Free;

    /// <summary>Deliveries only move forward: pending → dispatched → delivered (pending → delivered for walk-up collection).</summary>
    public static bool CanAdvance(DeliveryStatus from, DeliveryStatus to) => (from, to) switch
    {
        (DeliveryStatus.Pending, DeliveryStatus.Dispatched) => true,
        (DeliveryStatus.Pending, DeliveryStatus.Delivered) => true,
        (DeliveryStatus.Dispatched, DeliveryStatus.Delivered) => true,
        _ => from == to
    };

    /// <summary>Checks a split request against the bill: each line once, quantity above zero and not more than the line holds; new line ids distinct.</summary>
    public static Result<IReadOnlyList<(Guid LineId, decimal Qty, Guid NewLineId)>> PlanMoves(IReadOnlyList<(Guid Id, decimal Qty)> lines, IReadOnlyList<(Guid LineId, decimal Qty, Guid NewLineId)> moves)
    {
        if (moves.Select(m => m.LineId).Distinct().Count() != moves.Count) return Error.Validation("Each item can be moved once per split.");
        if (moves.Select(m => m.NewLineId).Distinct().Count() != moves.Count || moves.Any(m => m.NewLineId == Guid.Empty)) return Error.Validation("Moved items need new distinct line ids.");
        foreach (var m in moves)
        {
            var line = lines.FirstOrDefault(l => l.Id == m.LineId);
            if (line.Id == Guid.Empty) return Error.Validation("An item to move is not on this bill.");
            if (m.Qty <= 0) return Error.Validation("Move a quantity above zero.");
            if (m.Qty > line.Qty) return Error.Validation("You cannot move more than the bill holds.");
        }
        return Result.Success<IReadOnlyList<(Guid, decimal, Guid)>>(moves.ToList());
    }
}
