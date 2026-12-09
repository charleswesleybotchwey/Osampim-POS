using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Catalogue.Contracts;
using Osampim.Modules.Sales.Domain;
using Osampim.Modules.Sales.Dtos;
using Osampim.Modules.Sales.Events;
using Osampim.Modules.Sales.Persistence;
using Osampim.Shared.Results;

namespace Osampim.Modules.Sales.Services;

/// <summary>
/// Puts an accepted QR order on a bill through the normal till rules (OrderService): server prices, stock checks, outlet and permission checks,
/// then optionally sends it to the kitchen and bar. The staff member who accepts is the one acting.
/// </summary>
public sealed class OrderIntake : IOrderIntake
{
    private readonly SalesDbContext _db;
    private readonly OrderService _orders;
    public OrderIntake(SalesDbContext db, OrderService orders) { _db = db; _orders = orders; }

    public async Task<IReadOnlyList<TableRef>> TablesAsync(Guid companyId, Guid outletId, CancellationToken ct)
    {
        var areas = await _db.DiningAreas.AsNoTracking().Where(a => a.CompanyId == companyId && a.OutletId == outletId).ToDictionaryAsync(a => a.Id, a => (a.Name, a.SortOrder), ct);
        var tables = await _db.DiningTables.AsNoTracking().Where(t => t.CompanyId == companyId && t.OutletId == outletId && t.IsActive).ToListAsync(ct);
        return tables.OrderBy(t => areas.TryGetValue(t.AreaId, out var a) ? a.SortOrder : 0).ThenBy(t => t.Name.Length).ThenBy(t => t.Name)
            .Select(t => new TableRef(t.Id, t.OutletId, t.Name, areas.TryGetValue(t.AreaId, out var a) ? a.Name : "", t.Seats)).ToList();
    }

    public async Task<TableRef?> TableAsync(Guid companyId, Guid tableId, CancellationToken ct)
    {
        var t = await _db.DiningTables.AsNoTracking().FirstOrDefaultAsync(x => x.Id == tableId && x.CompanyId == companyId && x.IsActive, ct);
        if (t is null) return null;
        var area = await _db.DiningAreas.AsNoTracking().Where(a => a.Id == t.AreaId).Select(a => a.Name).FirstOrDefaultAsync(ct);
        return new TableRef(t.Id, t.OutletId, t.Name, area ?? "", t.Seats);
    }

    public async Task<IReadOnlyList<OpenBillRef>> OpenBillsAsync(Guid companyId, Guid tableId, CancellationToken ct) =>
        await _db.Orders.AsNoTracking()
            .Where(o => o.CompanyId == companyId && o.TableId == tableId && (o.Status == OrderStatus.Open || o.Status == OrderStatus.Held))
            .OrderByDescending(o => o.OpenedAt)
            .Select(o => new OpenBillRef(o.Id, o.Number, o.Total, o.WaiterId)).ToListAsync(ct);

    public async Task<Result<IntakeResult>> PlaceAsync(IntakeRequest r, CancellationToken ct)
    {
        if (r.Lines is null || r.Lines.Count == 0) return Error.Validation("The order has no items.");
        var added = r.Lines.Select(l => new UpsertLineRequest(Guid.NewGuid(), l.ProductId, l.Qty, l.ModifierIds?.ToList() ?? new(), l.Notes)).ToList();

        Order? bill = null;
        if (r.TargetOrderId is { } target)
        {
            bill = await _orders.LoadAsync(target, ct, tracking: false);
            if (bill is null || bill.OutletId != r.OutletId) return Error.NotFound("Bill");
            if (bill.Status is not (OrderStatus.Open or OrderStatus.Held)) return Error.Conflict($"Bill {bill.Number} is no longer open.");
        }
        else if (r.TableId is { } table)
        {
            var newest = await _db.Orders.AsNoTracking()
                .Where(o => o.TableId == table && o.OutletId == r.OutletId && (o.Status == OrderStatus.Open || o.Status == OrderStatus.Held))
                .OrderByDescending(o => o.OpenedAt).Select(o => o.Id).FirstOrDefaultAsync(ct);
            if (newest != Guid.Empty) bill = await _orders.LoadAsync(newest, ct, tracking: false);
        }

        Result<OrderDto> saved;
        if (bill is null)
        {
            var note = string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim();
            saved = await _orders.UpsertAsync(r.NewOrderId, new UpsertOrderRequest(r.OutletId, null, r.TableId is null ? OrderType.Takeaway : OrderType.DineIn, PriceLevel.Regular,
                Clean(r.CustomerName), null, r.TableId, null, r.TableId is null ? 0 : 1, note, DiscountType.None, 0, null, added, CustomerPhone: Clean(r.CustomerPhone)), ct);
        }
        else
        {
            // The bill as it stands, plus the new items. Lines already voided stay on the bill on their own.
            var lines = bill.Lines.Where(l => !l.IsVoided).OrderBy(l => l.SortOrder)
                .Select(l => new UpsertLineRequest(l.Id, l.ProductId, l.Qty, l.Modifiers.Select(m => m.ModifierId).ToList(), l.Notes, l.DiscountType, l.DiscountValue, l.SortOrder))
                .Concat(added).ToList();
            var notes = string.IsNullOrWhiteSpace(r.Note) ? bill.Notes : string.IsNullOrWhiteSpace(bill.Notes) ? r.Note.Trim() : $"{bill.Notes}\n{r.Note.Trim()}";
            if (notes?.Length > 512) notes = notes[..512];
            saved = await _orders.UpsertAsync(bill.Id, new UpsertOrderRequest(bill.OutletId, bill.LocalNumber, bill.Type, bill.PriceLevel, bill.CustomerName, bill.CustomerId,
                bill.TableId, bill.TableName, bill.Covers, notes, bill.DiscountType, bill.DiscountValue, bill.DiscountReason, lines, bill.OpenedAt, bill.Version,
                WaiterId: bill.WaiterId, CustomerPhone: bill.CustomerPhone, DeliveryAddress: bill.DeliveryAddress, RoomNumber: bill.RoomNumber, TabLimit: bill.TabLimit,
                CouponCode: bill.CouponCode), ct);
        }
        if (saved.IsFailure) return saved.Error;

        var sent = false;
        if (r.SendToKitchen)
        {
            var send = await _orders.SendAsync(saved.Value.Id, false, ct);
            sent = send.IsSuccess;
        }
        return new IntakeResult(saved.Value.Id, saved.Value.Number, bill is null, sent);
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
