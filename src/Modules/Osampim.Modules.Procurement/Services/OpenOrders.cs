using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Inventory.Contracts;
using Osampim.Modules.Procurement.Domain;
using Osampim.Modules.Procurement.Persistence;

namespace Osampim.Modules.Procurement.Services;

/// <summary>Sprint 5.2 — stock already ordered (approved orders not fully received), so purchasing suggestions do not order it twice.</summary>
public sealed class OpenOrders : IOpenOrders
{
    private static readonly PurchaseOrderStatus[] Open = { PurchaseOrderStatus.Approved, PurchaseOrderStatus.PartReceived };
    private readonly ProcurementDbContext _db;
    public OpenOrders(ProcurementDbContext db) { _db = db; }

    public async Task<IReadOnlyList<OpenOrderLine>> OpenLinesAsync(Guid companyId, Guid branchId, CancellationToken ct) =>
        (await _db.OrderLines.AsNoTracking()
            .Where(l => l.ItemId != null && l.Order.CompanyId == companyId && l.Order.BranchId == branchId && Open.Contains(l.Order.Status) && l.Qty > l.QtyReceived)
            .Select(l => new { ItemId = l.ItemId!.Value, l.Unit, Left = l.Qty - l.QtyReceived }).ToListAsync(ct))
        .Select(l => new OpenOrderLine(l.ItemId, l.Unit, l.Left)).ToList();
}
