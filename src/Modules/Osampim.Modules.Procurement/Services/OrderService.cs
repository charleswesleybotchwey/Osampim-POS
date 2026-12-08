using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Inventory.Contracts;
using Osampim.Modules.Procurement.Domain;
using Osampim.Modules.Procurement.Dtos;
using Osampim.Modules.Procurement.Persistence;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Procurement.Services;

/// <summary>Purchase orders (draft → submitted → approved within or above the limit), goods received notes and returns to the supplier.</summary>
public sealed class OrderService
{
    private readonly ProcurementDbContext _db;
    private readonly ProcurementContext _ctx;
    private readonly IPurchaseStock _stock;
    private readonly IPayablesGateway _payables;
    private readonly IJournalPoster _journals;

    public OrderService(ProcurementDbContext db, ProcurementContext ctx, IPurchaseStock stock, IPayablesGateway payables, IJournalPoster journals)
    {
        _db = db; _ctx = ctx; _stock = stock; _payables = payables; _journals = journals;
    }

    private static readonly PurchaseOrderStatus[] Receivable = { PurchaseOrderStatus.Approved, PurchaseOrderStatus.PartReceived };

    private bool Late(PurchaseOrder o) => o.ExpectedDate is { } d && d < _ctx.Today && Receivable.Contains(o.Status);

    // ================= orders =================

    public async Task<IReadOnlyList<OrderSummaryDto>> ListAsync(PurchaseOrderStatus? status, Guid? supplierId, string? search, CancellationToken ct)
    {
        var q = _db.Orders.AsNoTracking().Where(o => o.CompanyId == _ctx.CompanyId);
        if (status is not null) q = q.Where(o => o.Status == status);
        if (supplierId is not null) q = q.Where(o => o.SupplierId == supplierId);
        if (!string.IsNullOrWhiteSpace(search)) { var s = $"%{search.Trim()}%"; q = q.Where(o => EF.Functions.ILike(o.Number, s) || EF.Functions.ILike(o.SupplierName, s)); }
        var list = await q.OrderByDescending(o => o.CreatedAt).Take(300).ToListAsync(ct);
        return list.Select(o => new OrderSummaryDto(o.Id, o.Number, o.SupplierId, o.SupplierName, o.Department, o.OrderDate, o.ExpectedDate, o.Status, o.Total, Late(o), o.CreatedAt)).ToList();
    }

    public async Task<Result<OrderDto>> GetAsync(Guid id, CancellationToken ct)
    {
        var o = await _db.Orders.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        return o is null ? Error.NotFound("Purchase order") : await ToDtoAsync(o, ct);
    }

    internal async Task<OrderDto> ToDtoAsync(PurchaseOrder o, CancellationToken ct)
    {
        var reqNo = o.RequisitionId is { } rid ? await _db.Requisitions.AsNoTracking().Where(r => r.Id == rid).Select(r => r.Number).FirstOrDefaultAsync(ct) : null;
        var rfqNo = o.RfqId is { } qid ? await _db.Rfqs.AsNoTracking().Where(r => r.Id == qid).Select(r => r.Number).FirstOrDefaultAsync(ct) : null;
        var receipts = await _db.Receipts.AsNoTracking().Where(r => r.OrderId == o.Id).OrderBy(r => r.ReceivedAt).Select(r => new DocRef(r.Id, r.Number, "Received")).ToListAsync(ct);
        var returns = await _db.Returns.AsNoTracking().Where(r => r.OrderId == o.Id).OrderBy(r => r.ReturnedAt).Select(r => new DocRef(r.Id, r.Number, "Returned")).ToListAsync(ct);
        var invoices = await _db.Invoices.AsNoTracking().Where(i => i.OrderId == o.Id).OrderBy(i => i.CreatedAt).Select(i => new DocRef(i.Id, i.Number, i.Status.ToString())).ToListAsync(ct);
        var budget = o.Status is PurchaseOrderStatus.Draft or PurchaseOrderStatus.PendingApproval or PurchaseOrderStatus.Rejected
            ? await _ctx.BudgetCheckAsync(o.Department, o.OrderDate, o.Subtotal, o.RequisitionId, o.Id, ct) : null;
        return new OrderDto(o.Id, o.Number, o.SupplierId, o.SupplierName, o.Department, o.RequisitionId, reqNo, o.RfqId, rfqNo, o.OrderDate, o.ExpectedDate, o.DeliverToLocationId, o.Status,
            o.Subtotal, o.TaxTotal, o.Total, o.PaymentTermsDays, o.Terms, o.Notes, o.SingleSourceReason, o.ApprovedByName, o.ApprovedAt, o.DecisionNote, o.SubmittedBy, o.CreatedAt, Late(o),
            o.Lines.OrderBy(l => l.SortOrder).Select(l =>
            {
                var (net, tax) = ProcurementMath.Line(l.Qty, l.UnitPrice, l.TaxRate);
                return new OrderLineDto(l.Id, l.ItemId, l.RequisitionLineId, l.Description, l.Unit, l.Qty, l.UnitPrice, l.TaxRate, l.AccountId, net, tax, l.QtyReceived, l.QtyReturned, l.QtyInvoiced,
                    ProcurementMath.Outstanding(l), ProcurementMath.Invoiceable(l), l.ReceivedValue, l.InvoicedValue);
            }).ToList(), receipts, returns, invoices, budget);
    }

    private async Task<Error?> CheckSupplierAsync(Guid supplierId, CancellationToken ct)
    {
        var supplier = await _payables.SupplierAsync(supplierId, ct);
        if (supplier is null) return Error.NotFound("Supplier");
        if (!supplier.IsActive) return Error.Validation($"{supplier.Name} is inactive.");
        var profile = await _db.Profiles.AsNoTracking().FirstOrDefaultAsync(p => p.CompanyId == _ctx.CompanyId && p.SupplierId == supplierId, ct);
        if (profile is { IsBlocked: true }) return Error.Conflict($"{supplier.Name} is blocked{(string.IsNullOrWhiteSpace(profile.BlockReason) ? "" : $": {profile.BlockReason}")}.");
        return null;
    }

    /// <summary>Creates or updates a draft order. Used directly and by awarding a quotation.</summary>
    public async Task<Result<OrderDto>> SaveAsync(SaveOrderRequest req, CancellationToken ct, Guid? rfqId = null)
    {
        var settings = await _ctx.SettingsAsync(ct);
        if (await CheckSupplierAsync(req.SupplierId, ct) is { } err) return err;
        var supplier = (await _payables.SupplierAsync(req.SupplierId, ct))!;
        if (string.IsNullOrWhiteSpace(req.Department) || !settings.Departments.Contains(req.Department.Trim(), StringComparer.OrdinalIgnoreCase))
            return Error.Validation("Choose the department the order is for.");
        if (req.Lines is null || req.Lines.Count == 0) return Error.Validation("Add at least one line.");
        if (req.Lines.Any(l => l.Qty <= 0 || l.UnitPrice < 0 || l.TaxRate is < 0 or > 100)) return Error.Validation("Each line needs a quantity and a price (tax 0–100%).");
        var items = await _stock.ItemsAsync(req.Lines.Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value), ct);
        foreach (var l in req.Lines)
        {
            if (l.ItemId is { } iid) { if (!items.ContainsKey(iid)) return Error.Validation("A stock item on the order was not found."); continue; }
            if (string.IsNullOrWhiteSpace(l.Description)) return Error.Validation("Describe each line that is not a stock item.");
            if (l.AccountId is not { } acc || !await _payables.IsPostingAccountAsync(acc, ct)) return Error.Validation($"Choose the expense account for \"{l.Description.Trim()}\".");
        }
        if (req.DeliverToLocationId is { } loc && await _stock.LocationAsync(loc, ct) is null) return Error.Validation("The delivery store was not found.");
        Requisition? requisition = null;
        if (req.RequisitionId is { } reqId)
        {
            requisition = await _db.Requisitions.FirstOrDefaultAsync(r => r.Id == reqId && r.CompanyId == _ctx.CompanyId, ct);
            if (requisition is null) return Error.NotFound("Requisition");
            if (requisition.Status is not (RequisitionStatus.Approved or RequisitionStatus.Ordered)) return Error.Conflict($"{requisition.Number} is not approved.");
        }

        var o = await _db.Orders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == req.Id, ct);
        if (o is not null && o.CompanyId != _ctx.CompanyId) return Error.NotFound("Purchase order");
        if (o is null)
        {
            var branch = await _ctx.BranchAsync(ct);
            o = new PurchaseOrder(req.Id) { CompanyId = _ctx.CompanyId, BranchId = branch, Number = await _ctx.Numbers.NextAsync(branch, "PO", "PO", ct), RfqId = rfqId };
            _db.Orders.Add(o);
        }
        else
        {
            if (o.Status is not (PurchaseOrderStatus.Draft or PurchaseOrderStatus.Rejected)) return Error.Conflict($"{o.Number} is {o.Status}; only drafts can be changed.");
            _db.OrderLines.RemoveRange(o.Lines); o.Lines.Clear();
            o.Status = PurchaseOrderStatus.Draft; o.ApprovedBy = null; o.ApprovedByName = null; o.ApprovedAt = null;
        }
        o.SupplierId = supplier.Id; o.SupplierName = supplier.Name; o.PaymentTermsDays = supplier.PaymentTermsDays;
        o.Department = settings.Departments.First(d => string.Equals(d, req.Department.Trim(), StringComparison.OrdinalIgnoreCase));
        o.RequisitionId = requisition?.Id; o.OrderDate = req.OrderDate ?? _ctx.Today; o.ExpectedDate = req.ExpectedDate; o.DeliverToLocationId = req.DeliverToLocationId ?? requisition?.DeliverToLocationId;
        o.Terms = req.Terms?.Trim(); o.Notes = req.Notes?.Trim();
        if (o.ExpectedDate is { } exp && exp < o.OrderDate) return Error.Validation("Delivery is expected before the order date.");
        var i = 0;
        foreach (var l in req.Lines)
        {
            var item = l.ItemId is { } id ? items[id] : null;
            var line = new PurchaseOrderLine { Order = o, OrderId = o.Id, ItemId = l.ItemId, RequisitionLineId = l.RequisitionLineId, Description = item?.Name ?? l.Description.Trim(),
                Unit = item?.BaseUnit ?? (string.IsNullOrWhiteSpace(l.Unit) ? "each" : l.Unit.Trim()), Qty = l.Qty, UnitPrice = l.UnitPrice, TaxRate = l.TaxRate ?? settings.DefaultTaxRate,
                AccountId = item is null ? l.AccountId : null, SortOrder = i++ };
            o.Lines.Add(line); _db.OrderLines.Add(line);
        }
        ProcurementMath.Totals(o);
        await _db.SaveChangesAsync(ct);
        return await ToDtoAsync(o, ct);
    }

    /// <summary>
    /// Sends a draft for approval. Above the quotation threshold it needs an awarded quotation with enough quotes, or a reason for buying from one supplier.
    /// Within the approval limit it is approved at once; above it someone with approval rights (not the submitter) decides.
    /// </summary>
    public async Task<Result<OrderDto>> SubmitAsync(Guid id, SubmitOrderRequest req, CancellationToken ct)
    {
        var o = await _db.Orders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (o is null) return Error.NotFound("Purchase order");
        if (o.Status != PurchaseOrderStatus.Draft) return Error.Conflict($"{o.Number} is {o.Status}.");
        if (await CheckSupplierAsync(o.SupplierId, ct) is { } err) return err;
        var settings = await _ctx.SettingsAsync(ct);
        var reason = req.SingleSourceReason?.Trim();
        if (o.Total > settings.QuotesRequiredAbove && string.IsNullOrEmpty(reason))
        {
            var quotes = o.RfqId is { } rfq ? await _db.Quotes.CountAsync(q => q.RfqId == rfq, ct) : 0;
            if (quotes < settings.MinQuotes)
                return Error.Validation($"Orders above {settings.QuotesRequiredAbove:N2} need {settings.MinQuotes} quotations{(quotes > 0 ? $" (this one has {quotes})" : "")}, or a reason for buying from one supplier.");
        }
        var budget = await _ctx.BudgetCheckAsync(o.Department, o.OrderDate, o.Subtotal, o.RequisitionId, o.Id, ct);
        if (budget is { Over: true } && settings.BudgetControl == "block")
            return Error.Conflict($"{o.Department}'s budget has {budget.Remaining + budget.ThisDocument:N2} left; this order is {o.Subtotal:N2} before tax.");
        o.SingleSourceReason = string.IsNullOrEmpty(reason) ? o.SingleSourceReason : reason;
        o.SubmittedBy = _ctx.UserId; o.SubmittedAt = _ctx.Now;
        if (o.Total <= settings.ApprovalLimit) await ApproveCoreAsync(o, "Within the approval limit", ct);
        else o.Status = PurchaseOrderStatus.PendingApproval;
        await _db.SaveChangesAsync(ct);
        return await ToDtoAsync(o, ct);
    }

    private async Task ApproveCoreAsync(PurchaseOrder o, string? note, CancellationToken ct)
    {
        o.Status = PurchaseOrderStatus.Approved; o.ApprovedAt = _ctx.Now; o.ApprovedBy = _ctx.UserId; o.ApprovedByName = await _ctx.UserNameAsync(ct); o.DecisionNote = note;
        if (o.RequisitionId is { } rid && await _db.Requisitions.FirstOrDefaultAsync(r => r.Id == rid, ct) is { Status: RequisitionStatus.Approved } r) r.Status = RequisitionStatus.Ordered;
    }

    public async Task<Result<OrderDto>> DecideAsync(Guid id, DecisionRequest d, CancellationToken ct)
    {
        var o = await _db.Orders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (o is null) return Error.NotFound("Purchase order");
        if (o.Status != PurchaseOrderStatus.PendingApproval) return Error.Conflict($"{o.Number} is not waiting for approval.");
        if (o.SubmittedBy == _ctx.UserId || o.CreatedBy == _ctx.UserId) return Error.Forbidden("Someone other than the buyer must approve the order.");
        if (!d.Approve && string.IsNullOrWhiteSpace(d.Note)) return Error.Validation("Say why the order is rejected.");
        if (d.Approve)
        {
            var settings = await _ctx.SettingsAsync(ct);
            var budget = await _ctx.BudgetCheckAsync(o.Department, o.OrderDate, o.Subtotal, o.RequisitionId, o.Id, ct);
            if (budget is { Over: true } && settings.BudgetControl == "block") return Error.Conflict($"Approving would take {o.Department} over its budget ({budget.Budget:N2}).");
            await ApproveCoreAsync(o, d.Note?.Trim(), ct);
        }
        else
        {
            o.Status = PurchaseOrderStatus.Rejected; o.ApprovedBy = _ctx.UserId; o.ApprovedByName = await _ctx.UserNameAsync(ct); o.ApprovedAt = _ctx.Now; o.DecisionNote = d.Note!.Trim();
        }
        await _db.SaveChangesAsync(ct);
        return await ToDtoAsync(o, ct);
    }

    public async Task<Result<OrderDto>> CancelAsync(Guid id, ReasonRequest req, CancellationToken ct)
    {
        var o = await _db.Orders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (o is null) return Error.NotFound("Purchase order");
        if (string.IsNullOrWhiteSpace(req.Reason)) return Error.Validation("Say why the order is cancelled.");
        if (o.Status is PurchaseOrderStatus.Cancelled) return await ToDtoAsync(o, ct);
        if (o.Lines.Any(l => l.QtyReceived > 0)) return Error.Conflict("Goods have been received on this order; close it instead.");
        if (o.Status is PurchaseOrderStatus.Closed) return Error.Conflict($"{o.Number} is closed.");
        o.Status = PurchaseOrderStatus.Cancelled; o.DecisionNote = req.Reason.Trim();
        await ReopenRequisitionAsync(o, ct);
        await _db.SaveChangesAsync(ct);
        return await ToDtoAsync(o, ct);
    }

    private async Task ReopenRequisitionAsync(PurchaseOrder o, CancellationToken ct)
    {
        if (o.RequisitionId is not { } rid) return;
        var others = await _db.Orders.AnyAsync(x => x.RequisitionId == rid && x.Id != o.Id && x.Status != PurchaseOrderStatus.Cancelled && x.Status != PurchaseOrderStatus.Rejected, ct);
        if (!others && await _db.Requisitions.FirstOrDefaultAsync(r => r.Id == rid, ct) is { Status: RequisitionStatus.Ordered } r) r.Status = RequisitionStatus.Approved;
    }

    /// <summary>Short-closes a part-received order: nothing more is expected.</summary>
    public async Task<Result<OrderDto>> CloseAsync(Guid id, ReasonRequest req, CancellationToken ct)
    {
        var o = await _db.Orders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (o is null) return Error.NotFound("Purchase order");
        if (o.Status is not (PurchaseOrderStatus.PartReceived or PurchaseOrderStatus.Received)) return Error.Conflict($"Only received or part-received orders can be closed; {o.Number} is {o.Status}.");
        if (string.IsNullOrWhiteSpace(req.Reason)) return Error.Validation("Say why the order is closed.");
        o.Status = PurchaseOrderStatus.Closed; o.DecisionNote = req.Reason.Trim();
        await _db.SaveChangesAsync(ct);
        return await ToDtoAsync(o, ct);
    }

    // ================= goods received =================

    public async Task<IReadOnlyList<ReceiptDto>> ReceiptsAsync(Guid? orderId, CancellationToken ct)
    {
        var q = _db.Receipts.AsNoTracking().Include(r => r.Lines).Where(r => r.CompanyId == _ctx.CompanyId);
        if (orderId is not null) q = q.Where(r => r.OrderId == orderId);
        var list = await q.OrderByDescending(r => r.ReceivedAt).Take(300).ToListAsync(ct);
        return await ReceiptDtosAsync(list, ct);
    }

    public async Task<Result<ReceiptDto>> ReceiptAsync(Guid id, CancellationToken ct)
    {
        var r = await _db.Receipts.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        return r is null ? Error.NotFound("Goods received note") : (await ReceiptDtosAsync(new[] { r }, ct))[0];
    }

    private async Task<IReadOnlyList<ReceiptDto>> ReceiptDtosAsync(IReadOnlyList<GoodsReceipt> list, CancellationToken ct)
    {
        var lineIds = list.SelectMany(r => r.Lines.Select(l => l.OrderLineId)).Distinct().ToList();
        var lines = await _db.OrderLines.AsNoTracking().Where(l => lineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);
        var ids = list.Select(r => r.Id).ToList();
        var returned = (await _db.Returns.AsNoTracking().Where(x => ids.Contains(x.ReceiptId)).SelectMany(x => x.Lines.Select(l => new { x.ReceiptId, l.OrderLineId, l.Qty })).ToListAsync(ct))
            .GroupBy(x => (x.ReceiptId, x.OrderLineId)).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty));
        return list.Select(r => new ReceiptDto(r.Id, r.Number, r.OrderId, r.OrderNumber, r.SupplierId, r.SupplierName, r.LocationId, r.DeliveryNote, r.Notes, r.Value, r.ReceivedAt, r.ReceivedByName,
            r.Lines.Select(l => new ReceiptLineDto(l.Id, l.OrderLineId, lines.GetValueOrDefault(l.OrderLineId)?.ItemId, lines.GetValueOrDefault(l.OrderLineId)?.Description ?? "?",
                lines.GetValueOrDefault(l.OrderLineId)?.Unit ?? "", l.QtyAccepted, l.QtyRejected, l.RejectReason, l.UnitCost, l.Lot, l.Expiry,
                returned.GetValueOrDefault((r.Id, l.OrderLineId)))).ToList())).ToList();
    }

    /// <summary>
    /// Records a delivery against an approved order. Accepted stock goes into the store at order price (Dr inventory / Cr GRNI through the stock journal);
    /// accepted services and non-stock lines post Dr expense / Cr GRNI straight away. Rejected quantities are noted and stay outstanding.
    /// </summary>
    public async Task<Result<ReceiptDto>> ReceiveAsync(ReceiveRequest req, CancellationToken ct)
    {
        if (await _db.Receipts.AsNoTracking().AnyAsync(r => r.Id == req.Id, ct)) return await ReceiptAsync(req.Id, ct);
        var o = await _db.Orders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == req.OrderId && x.CompanyId == _ctx.CompanyId, ct);
        if (o is null) return Error.NotFound("Purchase order");
        if (!Receivable.Contains(o.Status)) return Error.Conflict($"{o.Number} is {o.Status}; goods can only be received on approved orders.");
        if (req.Lines is null || req.Lines.All(l => l.QtyAccepted <= 0 && l.QtyRejected <= 0)) return Error.Validation("Enter what arrived.");
        var settings = await _ctx.SettingsAsync(ct);
        var byId = o.Lines.ToDictionary(l => l.Id);
        var accepted = new List<(PurchaseOrderLine Line, ReceiveLineRequest Req)>();
        foreach (var l in req.Lines.Where(l => l.QtyAccepted != 0 || l.QtyRejected != 0))
        {
            if (!byId.TryGetValue(l.OrderLineId, out var line)) return Error.Validation("A line is not on this order.");
            if (l.QtyAccepted < 0 || l.QtyRejected < 0) return Error.Validation("Quantities cannot be negative.");
            if (l.QtyRejected > 0 && string.IsNullOrWhiteSpace(l.RejectReason)) return Error.Validation($"Say why {line.Description} was rejected.");
            var max = ProcurementMath.MaxAcceptable(line, settings.OverReceiptPercent);
            if (l.QtyAccepted > max + 0.0001m) return Error.Validation($"Only {max:0.###} {line.Unit} of {line.Description} is still expected.");
            accepted.Add((line, l));
        }
        var stockLines = accepted.Where(a => a.Line.ItemId is not null && a.Req.QtyAccepted > 0).ToList();
        Guid? locationId = req.LocationId ?? o.DeliverToLocationId;
        PurchaseLocationInfo? location = null;
        if (stockLines.Count > 0)
        {
            if (locationId is null) return Error.Validation("Choose the store receiving the goods.");
            location = await _stock.LocationAsync(locationId.Value, ct);
            if (location is null) return Error.Validation("The receiving store was not found.");
        }

        var number = "";
        Guid? stockDoc = null;
        if (stockLines.Count > 0)
        {
            var res = await _stock.ReceiveAsync(req.Id, location!.Id, o.SupplierName, $"{o.Number}{(string.IsNullOrWhiteSpace(req.DeliveryNote) ? "" : $" / {req.DeliveryNote.Trim()}")}",
                stockLines.Select(a => new PurchaseStockLine(a.Line.ItemId!.Value, a.Req.QtyAccepted, a.Line.UnitPrice, a.Req.Lot, a.Req.Expiry)).ToList(), ct);
            if (!res.IsSuccess) return res.Error;
            number = res.Value.Number; stockDoc = res.Value.DocumentId;
        }
        else number = await _ctx.Numbers.NextAsync(o.BranchId, "GRN", "GRN", ct);

        var grn = new GoodsReceipt(req.Id)
        {
            CompanyId = o.CompanyId, BranchId = o.BranchId, Number = number, OrderId = o.Id, OrderNumber = o.Number, SupplierId = o.SupplierId, SupplierName = o.SupplierName,
            LocationId = location?.Id ?? locationId, DeliveryNote = req.DeliveryNote?.Trim(), Notes = req.Notes?.Trim(), StockDocumentId = stockDoc, ReceivedAt = _ctx.Now,
            ReceivedBy = _ctx.UserId, ReceivedByName = await _ctx.UserNameAsync(ct)
        };
        foreach (var (line, l) in accepted)
        {
            grn.Lines.Add(new GoodsReceiptLine { Receipt = grn, ReceiptId = grn.Id, OrderLineId = line.Id, QtyAccepted = l.QtyAccepted, QtyRejected = l.QtyRejected,
                RejectReason = l.RejectReason?.Trim(), UnitCost = line.UnitPrice, Lot = l.Lot?.Trim(), Expiry = l.Expiry });
            line.QtyReceived += l.QtyAccepted;
            line.ReceivedValue = ProcurementMath.R2(line.ReceivedValue + l.QtyAccepted * line.UnitPrice);
            grn.Value += ProcurementMath.R2(l.QtyAccepted * line.UnitPrice);
        }
        _db.Receipts.Add(grn);
        o.FirstReceivedAt ??= _ctx.Now;
        o.Status = ProcurementMath.ReceivingStatus(o.Lines);
        if (o.Status == PurchaseOrderStatus.Received) o.FullyReceivedAt ??= _ctx.Now;
        await _db.SaveChangesAsync(ct);

        var services = accepted.Where(a => a.Line.ItemId is null && a.Req.QtyAccepted > 0).ToList();
        if (services.Count > 0)
        {
            var lines = services.Select(a => new JournalPostLine(null, a.Line.AccountId, ProcurementMath.R2(a.Req.QtyAccepted * a.Line.UnitPrice), 0, a.Line.Description)).ToList();
            lines.Add(new JournalPostLine("grni", null, 0, lines.Sum(x => x.Debit), $"{o.SupplierName} {o.Number}"));
            grn.JournalId = await _journals.PostAsync(new JournalPostRequest(o.CompanyId, o.BranchId, _ctx.Today, "GRN", grn.Id.ToString(), $"Goods received {grn.Number} · {o.SupplierName}", lines, o.Number), ct);
            await _db.SaveChangesAsync(ct);
        }
        return await ReceiptAsync(grn.Id, ct);
    }

    // ================= returns =================

    public async Task<IReadOnlyList<ReturnDto>> ReturnsAsync(Guid? orderId, CancellationToken ct)
    {
        var q = _db.Returns.AsNoTracking().Include(r => r.Lines).Where(r => r.CompanyId == _ctx.CompanyId);
        if (orderId is not null) q = q.Where(r => r.OrderId == orderId);
        return await ReturnDtosAsync(await q.OrderByDescending(r => r.ReturnedAt).Take(300).ToListAsync(ct), ct);
    }

    private async Task<IReadOnlyList<ReturnDto>> ReturnDtosAsync(IReadOnlyList<SupplierReturn> list, CancellationToken ct)
    {
        var lineIds = list.SelectMany(r => r.Lines.Select(l => l.OrderLineId)).Distinct().ToList();
        var lines = await _db.OrderLines.AsNoTracking().Where(l => lineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);
        var receiptIds = list.Select(r => r.ReceiptId).Distinct().ToList();
        var receipts = await _db.Receipts.AsNoTracking().Where(r => receiptIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct);
        return list.Select(r => new ReturnDto(r.Id, r.Number, r.ReceiptId, receipts.GetValueOrDefault(r.ReceiptId)?.Number ?? "?", r.OrderId, receipts.GetValueOrDefault(r.ReceiptId)?.OrderNumber ?? "?",
            r.SupplierId, r.SupplierName, r.Reason, r.Value, r.DebitNoteAmount, r.DebitNoteBillId, r.ReturnedAt, r.ReturnedByName,
            r.Lines.Select(l => new ReturnLineDto(l.OrderLineId, lines.GetValueOrDefault(l.OrderLineId)?.Description ?? "?", lines.GetValueOrDefault(l.OrderLineId)?.Unit ?? "", l.Qty, l.UnitCost)).ToList())).ToList();
    }

    /// <summary>
    /// Sends stock from a GRN back to the supplier: out of the store as PurchaseReturn (Dr GRNI / Cr inventory). Whatever of it was already invoiced comes back
    /// as a debit note in payables (Dr AP / Cr GRNI and input tax), which can be set off against the supplier's next bill.
    /// </summary>
    public async Task<Result<ReturnDto>> ReturnAsync(ReturnRequest req, CancellationToken ct)
    {
        if (await _db.Returns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == req.Id, ct) is { } done)
            return (await ReturnDtosAsync(new[] { await _db.Returns.AsNoTracking().Include(r => r.Lines).FirstAsync(r => r.Id == done.Id, ct) }, ct))[0];
        if (string.IsNullOrWhiteSpace(req.Reason)) return Error.Validation("Say why the goods are going back.");
        var grn = await _db.Receipts.AsNoTracking().Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == req.ReceiptId && r.CompanyId == _ctx.CompanyId, ct);
        if (grn is null) return Error.NotFound("Goods received note");
        if (grn.LocationId is null) return Error.Conflict($"{grn.Number} brought nothing into a store; there is no stock to return.");
        var o = await _db.Orders.Include(x => x.Lines).FirstAsync(x => x.Id == grn.OrderId, ct);
        if (o.Status == PurchaseOrderStatus.Cancelled) return Error.Conflict($"{o.Number} is cancelled.");
        var already = (await _db.Returns.AsNoTracking().Where(x => x.ReceiptId == grn.Id).SelectMany(x => x.Lines).ToListAsync(ct))
            .GroupBy(l => l.OrderLineId).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty));
        var lines = (req.Lines ?? new()).Where(l => l.Qty != 0).ToList();
        if (lines.Count == 0) return Error.Validation("Enter what is going back.");
        var picked = new List<(PurchaseOrderLine Line, GoodsReceiptLine Received, decimal Qty)>();
        foreach (var l in lines)
        {
            var received = grn.Lines.FirstOrDefault(x => x.OrderLineId == l.OrderLineId);
            var line = o.Lines.FirstOrDefault(x => x.Id == l.OrderLineId);
            if (received is null || line is null) return Error.Validation("A line is not on this GRN.");
            if (line.ItemId is null) return Error.Validation($"{line.Description} is not a stock item; ask the supplier for a credit note instead.");
            if (l.Qty < 0) return Error.Validation("Quantities cannot be negative.");
            var left = received.QtyAccepted - already.GetValueOrDefault(line.Id);
            if (l.Qty > left + 0.0001m) return Error.Validation($"Only {left:0.###} {line.Unit} of {line.Description} from {grn.Number} can still go back.");
            picked.Add((line, received, l.Qty));
        }

        var stock = await _stock.ReturnAsync(req.Id, grn.LocationId.Value, $"Return to {o.SupplierName} ({grn.Number}): {req.Reason.Trim()}",
            picked.Select(p => new PurchaseStockLine(p.Line.ItemId!.Value, p.Qty, p.Received.UnitCost)).ToList(), ct);
        if (!stock.IsSuccess) return stock.Error;

        var rtn = new SupplierReturn(req.Id)
        {
            CompanyId = o.CompanyId, BranchId = o.BranchId, Number = stock.Value.Number, ReceiptId = grn.Id, OrderId = o.Id, SupplierId = o.SupplierId, SupplierName = o.SupplierName,
            LocationId = grn.LocationId.Value, Reason = req.Reason.Trim(), StockDocumentId = stock.Value.DocumentId, ReturnedAt = _ctx.Now, ReturnedBy = _ctx.UserId,
            ReturnedByName = await _ctx.UserNameAsync(ct)
        };
        decimal dnNet = 0, dnTax = 0;
        var dnText = new List<string>();
        foreach (var (line, received, qty) in picked)
        {
            var credit = ProcurementMath.DebitNoteQty(line, qty);
            if (credit > 0)
            {
                var (net, tax) = ProcurementMath.Line(credit, line.UnitPrice, line.TaxRate);
                dnNet += net; dnTax += tax; dnText.Add($"{credit:0.###} {line.Unit} {line.Description}");
                line.QtyInvoiced -= credit; line.InvoicedValue = ProcurementMath.R2(line.InvoicedValue - net);
            }
            rtn.Lines.Add(new SupplierReturnLine { Return = rtn, ReturnId = rtn.Id, OrderLineId = line.Id, Qty = qty, UnitCost = received.UnitCost });
            rtn.Value += ProcurementMath.R2(qty * received.UnitCost);
            line.QtyReturned += qty;
            line.ReceivedValue = ProcurementMath.R2(line.ReceivedValue - qty * received.UnitCost);
        }
        if (dnNet > 0)
        {
            var dn = await _payables.CreateBillAsync(new PayableBillRequest(rtn.Id, o.SupplierId, null, _ctx.Today, null,
                new[] { new PayableBillLine("grni", null, $"Returned on {rtn.Number}: {string.Join(", ", dnText)}", -dnNet, -dnTax) },
                $"Goods returned on {rtn.Number} against {o.Number}", IsDebitNote: true), ct);
            if (!dn.IsSuccess) return dn.Error;
            rtn.DebitNoteBillId = dn.Value.Id; rtn.DebitNoteAmount = dnNet + dnTax;
        }
        if (o.Status is PurchaseOrderStatus.PartReceived or PurchaseOrderStatus.Received) o.Status = ProcurementMath.ReceivingStatus(o.Lines);
        _db.Returns.Add(rtn);
        await _db.SaveChangesAsync(ct);
        return (await ReturnDtosAsync(new[] { rtn }, ct))[0];
    }
}
